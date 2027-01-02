// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of one checkpoint of an engine with 1,000 subscriptions, to an in-memory store. The question is
// how much a differential checkpoint saves, by the percentage of subscriptions whose state changed since the
// last checkpoint. Compare with Full, the baseline, which writes every definition and every state.
//
// A successful checkpoint makes all state clean, and a differential checkpoint skips clean state. So each
// differential benchmark first publishes one event to each subscription that must change. That is part of the
// measurement, but it is one synchronous call through four operators, against writing the state of a whole
// subscription. In return, no iteration setup is necessary, and BenchmarkDotNet can choose the number of
// invocations. Differential_NoChanges is the fixed cost of a checkpoint, which includes looking at every
// subscription.
//
// The setup checks that each benchmark writes exactly the items that it should.
//
// The sources are synchronous, so the scheduler has no tasks and pausing it is almost free. With a source
// that uses the scheduler, a checkpoint must also wait for the running tasks to stop.
//

using BenchmarkDotNet.Attributes;

using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;

namespace Perf.Reaqtor.QueryEngine;

[BenchmarkCategory("Checkpoint")]
public class CheckpointBenchmarks
{
    private const int Subscriptions = 1_000;

    private readonly InMemoryStateStore _store = new("checkpoint");
    private EngineHost _host;
    private CheckpointingQueryEngine _engine;
    private Query[] _queries;

    [GlobalSetup]
    public async Task Setup()
    {
        _host = new EngineHost();

        try
        {
            _engine = await _host.CreateEngineAsync().ConfigureAwait(false);
            _queries = Queries.CreateMany("checkpoint", Subscriptions);

            foreach (var query in _queries)
            {
                await query.CreateAsync(_engine).ConfigureAwait(false);
            }

            //
            // Definitions and state count as changed until the first checkpoint.
            //
            await CheckAsync(CheckpointKind.Full, percentage: 0, definitions: Subscriptions, states: Subscriptions).ConfigureAwait(false);

            foreach (var percentage in new[] { 0, 1, 10, 100 })
            {
                await CheckAsync(CheckpointKind.Differential, percentage, definitions: 0, states: Subscriptions * percentage / 100).ConfigureAwait(false);
            }

            await CheckAsync(CheckpointKind.Full, percentage: 0, definitions: Subscriptions, states: Subscriptions).ConfigureAwait(false);

            //
            // The checks use stores of their own. Start with a complete checkpoint for the differential benchmarks to update.
            //
            await Full().ConfigureAwait(false);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _engine?.Dispose();
        _host.Dispose();
    }

    [Benchmark(Baseline = true)]
    public Task Full() => CheckpointAsync(CheckpointKind.Full, _store);

    [Benchmark]
    public Task Differential_NoChanges() => ChangeAndCheckpointAsync(percentage: 0);

    [Benchmark]
    public Task Differential_1Percent() => ChangeAndCheckpointAsync(percentage: 1);

    [Benchmark]
    public Task Differential_10Percent() => ChangeAndCheckpointAsync(percentage: 10);

    [Benchmark]
    public Task Differential_100Percent() => ChangeAndCheckpointAsync(percentage: 100);

    private Task ChangeAndCheckpointAsync(int percentage)
    {
        ChangeState(percentage);

        return CheckpointAsync(CheckpointKind.Differential, _store);
    }

    private void ChangeState(int percentage)
    {
        var count = Subscriptions * percentage / 100;

        for (var i = 0; i < count; i++)
        {
            _queries[i].Channel.Publish(1);
        }
    }

    private async Task CheckpointAsync(CheckpointKind kind, InMemoryStateStore store)
    {
        using var writer = new InMemoryStateWriter(store, kind);

        await _engine.CheckpointAsync(writer).ConfigureAwait(false);
    }

    private async Task CheckAsync(CheckpointKind kind, int percentage, int definitions, int states)
    {
        var store = new InMemoryStateStore("check");

        ChangeState(percentage);
        await CheckpointAsync(kind, store).ConfigureAwait(false);

        Check.Equal(definitions, CountItems("Subscriptions"), $"definitions in a {kind} checkpoint after {percentage}% changed");
        Check.Equal(states, CountItems("SubscriptionsRuntimeState"), $"states in a {kind} checkpoint after {percentage}% changed");

        int CountItems(string category) => store.TryGetItemKeys(category, out var keys) ? keys.Count() : 0;
    }
}
