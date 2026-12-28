// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// What does each extra operator in a chain cost per event, and how does that compare with Rx?
//
// Every event passes through the whole chain. See SelectivityBenchmarks for events that are filtered
// out. Times are per event, not per operator.
//
// Rx merges adjacent Where operators into one operator with a combined predicate. Reaqtive does not, as
// each operator saves its own state in a checkpoint. So the Where category compares a chain of Reaqtive
// operators with one Rx operator, and the Select category compares two chains of the same length.
//
// Everything is warm: the setup creates the subscription and pushes every event through it once. The
// cost of subscribing is not measured. Each benchmark has its own setup, so that the JIT compiler's
// profile of the shared code holds only the library being measured.
//

using BenchmarkDotNet.Attributes;

using Reaqtive;

using Rx = System.Reactive.Linq.Observable;

namespace Perf.Reaqtive.Linq;

public class OperatorChainBenchmarks
{
    private const int EventCount = 1_000;

    private readonly int[] _events = [.. Enumerable.Range(0, EventCount)];
    private Pipeline _pipeline;

    [Params(1, 4, 16)]
    public int Depth { get; set; }

    [GlobalSetup(Target = nameof(Rx_Select))]
    public void SetupRxSelect() => _pipeline = Pipeline.CreateRx(source => Repeat(source, query => Rx.Select(query, x => x + 1))).Verify(_events, _events.Select(x => x + Depth));

    [GlobalSetup(Target = nameof(Reaqtive_Select))]
    public void SetupReaqtiveSelect() => _pipeline = Pipeline.CreateReaqtive(source => Repeat(source, query => query.Select(x => x + 1))).Verify(_events, _events.Select(x => x + Depth));

    [GlobalSetup(Target = nameof(Rx_Where))]
    public void SetupRxWhere() => _pipeline = Pipeline.CreateRx(source => Repeat(source, query => Rx.Where(query, x => x >= 0))).Verify(_events, _events);

    [GlobalSetup(Target = nameof(Reaqtive_Where))]
    public void SetupReaqtiveWhere() => _pipeline = Pipeline.CreateReaqtive(source => Repeat(source, query => query.Where(x => x >= 0))).Verify(_events, _events);

    [GlobalCleanup]
    public void Cleanup() => _pipeline.Dispose();

    private T Repeat<T>(T source, Func<T, T> addOperator) => Enumerable.Range(0, Depth).Aggregate(source, (query, _) => addOperator(query));

    [BenchmarkCategory("SelectChain"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_Select() => _pipeline.Push(_events);

    [BenchmarkCategory("SelectChain"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_Select() => _pipeline.Push(_events);

    [BenchmarkCategory("WhereChain"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_Where() => _pipeline.Push(_events);

    [BenchmarkCategory("WhereChain"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_Where() => _pipeline.Push(_events);
}
