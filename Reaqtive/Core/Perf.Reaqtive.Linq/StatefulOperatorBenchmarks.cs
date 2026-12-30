// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// What does an operator with state cost per event, and how does that compare with Rx?
//
// Reaqtive operators keep their state in a form that a checkpoint can save, and record whether it has
// changed. Rx does neither. Each category compares the same query in both libraries:
//
//   - DistinctUntilChanged, Scan: one value of state. Every second event passes DistinctUntilChanged;
//   - CombineLatest: two inputs, which are the same subject, so each event gives two results;
//   - Buffer: collects ten events in a list;
//   - WindowSum: a new inner sequence and inner subscription for every ten events, with SelectMany and Sum;
//   - GroupByMerge: ten groups that stay open, so this is the cost of finding a group and passing an event
//     through its inner subscription. SelectMany merges the groups.
//
// Times are per event pushed in. Everything is warm: see OperatorChainBenchmarks. ThrottleBenchmarks has the
// operator that depends on time. The queries run without a query engine, so inner sequences are in-memory
// objects. In an engine they are entities that it registers and saves: see HigherOrderCheckpointBenchmarks in
// Perf.Reaqtor.QueryEngine.
//

using BenchmarkDotNet.Attributes;

using Reaqtive;

using Rx = System.Reactive.Linq.Observable;

namespace Perf.Reaqtive.Linq;

public class StatefulOperatorBenchmarks
{
    private const int EventCount = 1_000;
    private const int GroupSize = 10;

    private readonly int[] _events = [.. Enumerable.Range(0, EventCount)];
    private Pipeline _pipeline;

    [GlobalSetup(Target = nameof(Rx_DistinctUntilChanged))]
    public void SetupRxDistinctUntilChanged() => SetupRx(source => Rx.DistinctUntilChanged(source, x => x / 2), Distinct());

    [GlobalSetup(Target = nameof(Reaqtive_DistinctUntilChanged))]
    public void SetupReaqtiveDistinctUntilChanged() => SetupReaqtive(source => source.DistinctUntilChanged(x => x / 2), Distinct());

    [GlobalSetup(Target = nameof(Rx_Scan))]
    public void SetupRxScan() => SetupRx(source => Rx.Scan(source, 0, (last, x) => last ^ x), Scanned());

    [GlobalSetup(Target = nameof(Reaqtive_Scan))]
    public void SetupReaqtiveScan() => SetupReaqtive(source => source.Scan(0, (last, x) => last ^ x), Scanned());

    [GlobalSetup(Target = nameof(Rx_CombineLatest))]
    public void SetupRxCombineLatest() => SetupRx(source => Rx.CombineLatest(source, source, (left, right) => left + right), Combined());

    [GlobalSetup(Target = nameof(Reaqtive_CombineLatest))]
    public void SetupReaqtiveCombineLatest() => SetupReaqtive(source => source.CombineLatest(source, (left, right) => left + right), Combined());

    [GlobalSetup(Target = nameof(Rx_Buffer))]
    public void SetupRxBuffer() => SetupRx(source => Rx.Select(Rx.Buffer(source, GroupSize), buffer => buffer[^1]), _events.Chunk(GroupSize).Select(chunk => chunk[^1]));

    [GlobalSetup(Target = nameof(Reaqtive_Buffer))]
    public void SetupReaqtiveBuffer() => SetupReaqtive(source => source.Buffer(GroupSize).Select(buffer => buffer[^1]), _events.Chunk(GroupSize).Select(chunk => chunk[^1]));

    [GlobalSetup(Target = nameof(Rx_WindowSum))]
    public void SetupRxWindowSum() => SetupRx(source => Rx.SelectMany(Rx.Window(source, GroupSize), window => Rx.Sum(window)), _events.Chunk(GroupSize).Select(chunk => chunk.Sum()));

    [GlobalSetup(Target = nameof(Reaqtive_WindowSum))]
    public void SetupReaqtiveWindowSum() => SetupReaqtive(source => source.Window(GroupSize).SelectMany(window => window.Sum()), _events.Chunk(GroupSize).Select(chunk => chunk.Sum()));

    [GlobalSetup(Target = nameof(Rx_GroupByMerge))]
    public void SetupRxGroupByMerge() => SetupRx(source => Rx.SelectMany(Rx.GroupBy(source, x => x % GroupSize), group => group), _events);

    [GlobalSetup(Target = nameof(Reaqtive_GroupByMerge))]
    public void SetupReaqtiveGroupByMerge() => SetupReaqtive(source => source.GroupBy(x => x % GroupSize).SelectMany(group => group), _events);

    [GlobalCleanup]
    public void Cleanup() => _pipeline.Dispose();

    private void SetupRx(Func<IObservable<int>, IObservable<int>> query, IEnumerable<int> expected) => _pipeline = Pipeline.CreateRx(query).Verify(_events, expected);

    private void SetupReaqtive(Func<ISubscribable<int>, ISubscribable<int>> query, IEnumerable<int> expected) => _pipeline = Pipeline.CreateReaqtive(query).Verify(_events, expected);

    private IEnumerable<int> Distinct() => _events.Where(x => x % 2 == 0);

    private IEnumerable<int> Scanned()
    {
        var last = 0;

        return [.. _events.Select(x => last ^= x)];
    }

    /// <summary>The left input gets each event first, and is then combined with the previous event on the right.</summary>
    private IEnumerable<int> Combined() => _events.SelectMany(x => x == 0 ? new[] { 0 } : [x + (x - 1), x + x]);

    [BenchmarkCategory("DistinctUntilChanged"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_DistinctUntilChanged() => _pipeline.Push(_events);

    [BenchmarkCategory("DistinctUntilChanged"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_DistinctUntilChanged() => _pipeline.Push(_events);

    [BenchmarkCategory("Scan"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_Scan() => _pipeline.Push(_events);

    [BenchmarkCategory("Scan"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_Scan() => _pipeline.Push(_events);

    [BenchmarkCategory("CombineLatest"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_CombineLatest() => _pipeline.Push(_events);

    [BenchmarkCategory("CombineLatest"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_CombineLatest() => _pipeline.Push(_events);

    [BenchmarkCategory("Buffer"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_Buffer() => _pipeline.Push(_events);

    [BenchmarkCategory("Buffer"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_Buffer() => _pipeline.Push(_events);

    [BenchmarkCategory("WindowSum"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_WindowSum() => _pipeline.Push(_events);

    [BenchmarkCategory("WindowSum"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_WindowSum() => _pipeline.Push(_events);

    [BenchmarkCategory("GroupByMerge"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_GroupByMerge() => _pipeline.Push(_events);

    [BenchmarkCategory("GroupByMerge"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_GroupByMerge() => _pipeline.Push(_events);
}
