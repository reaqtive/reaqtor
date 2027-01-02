// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// How much of a chain's cost does an early filter save, as it lets fewer events through?
//
// The query is one Where followed by three Selects. Times are per event pushed in, including the events
// that the filter drops. The order of the events is random but fixed, so the processor cannot easily
// predict the filter's result.
//
// Everything is warm, and each benchmark has its own setup: see OperatorChainBenchmarks.
//

using BenchmarkDotNet.Attributes;

using Reaqtive;

using Rx = System.Reactive.Linq.Observable;

namespace Perf.Reaqtive.Linq;

public class SelectivityBenchmarks
{
    private const int EventCount = 10_000;

    private int[] _events;
    private Pipeline _pipeline;

    [Params(10, 50, 100)]
    public int PassPercent { get; set; }

    [GlobalSetup(Target = nameof(Rx_WhereSelect))]
    public void SetupRx()
    {
        CreateEvents();

        _pipeline = Pipeline.CreateRx(source => Rx.Select(Rx.Select(Rx.Select(Rx.Where(source, IsMatch), x => x + 1), x => x + 1), x => x + 1)).Verify(_events, Expected());
    }

    [GlobalSetup(Target = nameof(Reaqtive_WhereSelect))]
    public void SetupReaqtive()
    {
        CreateEvents();

        _pipeline = Pipeline.CreateReaqtive(source => source.Where(IsMatch).Select(x => x + 1).Select(x => x + 1).Select(x => x + 1)).Verify(_events, Expected());
    }

    [GlobalCleanup]
    public void Cleanup() => _pipeline.Dispose();

    private void CreateEvents()
    {
        //
        // Each value from 0 to 99 occurs equally often, so exactly PassPercent of the events match.
        //
        _events = [.. Enumerable.Range(0, EventCount).Select(i => i % 100)];
        new Random(42).Shuffle(_events);
    }

    private bool IsMatch(int value) => value < PassPercent;

    private IEnumerable<int> Expected()
    {
        var expected = _events.Where(IsMatch).Select(x => x + 3).ToArray();

        return expected.Length == EventCount / 100 * PassPercent
            ? expected
            : throw new InvalidOperationException($"{expected.Length} of {EventCount} events match, which is not {PassPercent}%.");
    }

    [BenchmarkCategory("Selectivity"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_WhereSelect() => _pipeline.Push(_events);

    [BenchmarkCategory("Selectivity"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_WhereSelect() => _pipeline.Push(_events);
}
