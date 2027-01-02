// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of recovering an engine with 1,000 subscriptions from a full checkpoint in an in-memory store, as
// after a failover. The questions are:
//
//   - How much of the time is compilation? Every recovery is into a new engine, so its compiled delegate
//     cache is always COLD at the start. Queries of the same shape differ in their constants only and share
//     a delegate, so the number of compilations is DistinctShapes. Compare 1 with 100.
//   - Does it help to store templates? Compare Templatize. With it, each definition in the checkpoint is a
//     reference to a template and its arguments, and there is one template for each shape.
//
// The process is warm: the engine and the expression compiler are already JIT-compiled. In a real failover to
// a new process, they are not.
//
// There is no benchmark with a warm cache. Engines can share a cache, but an engine clears its cache when it
// is unloaded, even if the cache is shared.
//
// The iteration setup creates the empty engine and the cleanup disposes it, so neither is measured. That
// allows one recovery in each iteration.
//

using BenchmarkDotNet.Attributes;

using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;

namespace Perf.Reaqtor.QueryEngine;

[BenchmarkCategory("Recovery")]
public class RecoveryBenchmarks
{
    private const int Subscriptions = 1_000;

    private readonly InMemoryStateStore _store = new("recovery");
    private EngineHost _host;
    private CheckpointingQueryEngine _engine;

    [Params(1, 100)]
    public int DistinctShapes { get; set; }

    [Params(false, true)]
    public bool Templatize { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        _host = new EngineHost();

        try
        {
            var queries = Queries.CreateMany("recovery", Subscriptions, DistinctShapes);

            _engine = await _host.CreateEngineAsync(Templatize).ConfigureAwait(false);

            foreach (var query in queries)
            {
                await query.CreateAsync(_engine).ConfigureAwait(false);
                query.Channel.Publish(1);
            }

            using (var writer = new InMemoryStateWriter(_store, CheckpointKind.Full))
            {
                await _engine.CheckpointAsync(writer).ConfigureAwait(false);
            }

            DisposeEngine();

            Check.Equal(Templatize ? DistinctShapes : 0, _store.TryGetItemKeys("Templates", out var templates) ? templates.Count() : 0, "templates in the checkpoint");

            await CheckRecoveryAsync(queries).ConfigureAwait(false);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    [IterationSetup]
    public void CreateEngine() => _engine = _host.CreateEmptyEngine(Templatize);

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

    /// <summary>
    /// Checks that every subscription is running again and continues from the state in the checkpoint.
    /// </summary>
    private async Task CheckRecoveryAsync(Query[] queries)
    {
        CreateEngine();
        await Recover().ConfigureAwait(false);

        for (var i = 0; i < queries.Length; i++)
        {
            var query = queries[i];

            query.Channel.Publish(1);

            Check.Equal(2, query.Sink.Count, "events received by " + query.Uri);
            Check.Equal(2 * Queries.Project(1, i % DistinctShapes), query.Sink.Last, "sum received by " + query.Uri);
        }

        DisposeEngine();
    }
}
