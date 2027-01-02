// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of a checkpoint and of recovery when the subscriptions have inner subscriptions. The engine keeps
// inner sequences and inner subscriptions as entities of their own, which each have a definition and state.
// The questions are:
//
//   - How much more do they cost than the plain subscriptions in CheckpointBenchmarks and RecoveryBenchmarks?
//     There are 100 subscriptions here and 1,000 there.
//   - How does the cost grow with the number of inner sequences? Compare Window, where each subscription has
//     one window open, with GroupBy, where each has ten groups.
//
// Differential publishes one event to each subscription first. With GroupBy, that changes the state of one
// group. With Window, it changes the event count of the outer subscription and the sum of the open window. Every
// 20th event also closes the window and opens another, so the result for Window is an average.
// CheckpointBenchmarks explains why publishing is part of the measurement.
//
// The recovery benchmark is in a separate class, because its iteration setup allows only one invocation in
// each iteration.
//

using BenchmarkDotNet.Attributes;

using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;

namespace Perf.Reaqtor.QueryEngine;

public abstract class HigherOrderBenchmarks
{
    private protected const int Subscriptions = 100;

    private protected readonly InMemoryStateStore _store = new("higher-order");
    private protected EngineHost _host;
    private protected CheckpointingQueryEngine _engine;
    private protected Query[] _queries;

    [Params(HigherOrderOperator.Window, HigherOrderOperator.GroupBy)]
    public HigherOrderOperator Operator { get; set; }

    /// <summary>
    /// Creates an engine with subscriptions that have received enough events to open their inner sequences.
    /// </summary>
    private protected async Task CreateSubscriptionsAsync()
    {
        _engine = await _host.CreateEngineAsync().ConfigureAwait(false);
        await EngineHost.DefineHigherOrderOperatorsAsync(_engine).ConfigureAwait(false);

        _queries = [.. Enumerable.Range(0, Subscriptions).Select(i => Queries.CreateHigherOrder("higher-order/" + i, Operator))];

        foreach (var query in _queries)
        {
            await query.CreateAsync(_engine).ConfigureAwait(false);
        }

        WaitForSubscriptions();

        for (var i = 0; i < Queries.Groups; i++)
        {
            Publish(i);
        }
    }

    /// <summary>
    /// Window uses a task to subscribe to its source, so the source can be without a subscription for a short time.
    /// </summary>
    private protected void WaitForSubscriptions() =>
        Check.Equal(true, SpinWait.SpinUntil(() => _queries.All(query => query.Channel.HasSubscription), TimeSpan.FromSeconds(30)), "subscription to every source");

    private protected void Publish(int value)
    {
        foreach (var query in _queries)
        {
            query.Channel.Publish(value);
        }
    }

    private protected Task CheckpointAsync(CheckpointKind kind) => CheckpointAsync(kind, _store);

    private protected async Task CheckpointAsync(CheckpointKind kind, InMemoryStateStore store)
    {
        using var writer = new InMemoryStateWriter(store, kind);

        await _engine.CheckpointAsync(writer).ConfigureAwait(false);
    }
}

[BenchmarkCategory("Checkpoint")]
public class HigherOrderCheckpointBenchmarks : HigherOrderBenchmarks
{
    [GlobalSetup]
    public async Task Setup()
    {
        _host = new EngineHost();

        try
        {
            await CreateSubscriptionsAsync().ConfigureAwait(false);
            await Full().ConfigureAwait(false);

            //
            // There must be at least one entity for each open inner sequence.
            //
            var inner = Operator == HigherOrderOperator.GroupBy ? Queries.Groups : 1;
            var count = _store.TryGetItemKeys("Subjects", out var keys) ? keys.Count() : 0;
            Check.Equal(true, count >= Subscriptions * inner, $"number of inner sequences in the checkpoint ({count})");

            await CheckDifferentialAsync().ConfigureAwait(false);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    /// <summary>
    /// Checks that a differential checkpoint writes the state that one event changes, and no other state.
    /// </summary>
    private async Task CheckDifferentialAsync()
    {
        var store = new InMemoryStateStore("check");

        ChangeState();
        await CheckpointAsync(CheckpointKind.Differential, store).ConfigureAwait(false);

        //
        // Window changes the outer subscription and the inner one, which has the sum. GroupBy changes one group.
        //
        var (subscriptions, subjects) = Operator == HigherOrderOperator.Window ? (2 * Subscriptions, 0) : (0, Subscriptions);

        Check.Equal(subscriptions, CountItems("SubscriptionsRuntimeState"), "states of subscriptions in a differential checkpoint");
        Check.Equal(subjects, CountItems("SubjectsRuntimeState"), "states of inner sequences in a differential checkpoint");

        int CountItems(string category) => store.TryGetItemKeys(category, out var keys) ? keys.Count() : 0;
    }

    /// <summary>
    /// The value must not be zero, because that does not change the sum of a window.
    /// </summary>
    private void ChangeState() => Publish(1);

    [GlobalCleanup]
    public void Cleanup()
    {
        _engine?.Dispose();
        _host.Dispose();
    }

    [Benchmark(Baseline = true)]
    public Task Full() => CheckpointAsync(CheckpointKind.Full);

    [Benchmark]
    public Task Differential()
    {
        ChangeState();

        return CheckpointAsync(CheckpointKind.Differential);
    }
}

[BenchmarkCategory("Recovery")]
public class HigherOrderRecoveryBenchmarks : HigherOrderBenchmarks
{
    [GlobalSetup]
    public async Task Setup()
    {
        _host = new EngineHost();

        try
        {
            await CreateSubscriptionsAsync().ConfigureAwait(false);
            await CheckpointAsync(CheckpointKind.Full).ConfigureAwait(false);
            DisposeEngine();

            CreateEngine();
            await Recover().ConfigureAwait(false);
            CheckRecovery();
            DisposeEngine();
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    /// <summary>
    /// Checks that the inner subscriptions are running again and continue from the state in the checkpoint.
    /// </summary>
    private void CheckRecovery()
    {
        WaitForSubscriptions();

        using var received = new CountdownEvent(Subscriptions);

        foreach (var query in _queries)
        {
            query.Sink.Reset();
            query.Sink.Expect(1, received);
        }

        //
        // This is the last event of the window, or the second event of the last group.
        //
        const int Last = Queries.WindowSize - 1;

        for (var i = Operator == HigherOrderOperator.Window ? Queries.Groups : Last; i <= Last; i++)
        {
            Publish(i);
        }

        Check.Equal(true, received.Wait(TimeSpan.FromSeconds(30)), "arrival of results after recovery");

        var expected = Operator == HigherOrderOperator.Window ? Enumerable.Range(0, Queries.WindowSize).Sum() : Last;

        foreach (var query in _queries)
        {
            Check.Equal(expected, query.Sink.Last, "result received by " + query.Uri);
        }
    }

    [IterationSetup]
    public void CreateEngine() => _engine = _host.CreateEmptyEngine();

    [IterationCleanup]
    public void DisposeEngine()
    {
        _engine?.Dispose();
        _engine = null;
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        DisposeEngine();
        _host.Dispose();
    }

    [Benchmark]
    public async Task<CheckpointingQueryEngine> Recover()
    {
        using var reader = new InMemoryStateReader(_store);

        await _engine.RecoverAsync(reader).ConfigureAwait(false);

        return _engine;
    }
}
