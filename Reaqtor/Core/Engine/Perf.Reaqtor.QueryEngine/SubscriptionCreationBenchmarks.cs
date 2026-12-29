// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of creating one subscription in a running engine. The questions are:
//
//   - What does a miss in the compiled delegate cache cost? Compare ColdCache with WarmCache.
//   - What does templating add, now that the engine must also find the template? Compare Templatize.
//   - Does the cost depend on how many subscriptions there are? Compare ExistingSubscriptions.
//
// WarmCache: the cache already holds the delegate for a subscription that differs in its constants only.
// ColdCache: the cache is empty before every creation, so the engine compiles the expression each time.
// Only the engine's cache is cold. The process is warm: the engine and the expression compiler are already
// JIT-compiled, as they are in a host that has run for a while.
//
// Templating changes the registry: the first subscription of a form adds a template, and later ones use it.
// These benchmarks measure a LATER subscription. The setup creates the template, and templates stay when a
// subscription is deleted. Nothing here measures the creation of a template.
//
// Creation goes through the engine's service provider, as in a host, so it includes writing the operation to
// the transaction log (in an in-memory store). It does not include work in a client library.
//
// The setup takes a checkpoint after it creates the existing subscriptions, which removes them from the
// transaction log. A host that takes regular checkpoints has a short log too. Without this, the log would grow
// with ExistingSubscriptions, and the comparison would include the cost of a large log.
//
// Each invocation creates a batch, and the iteration cleanup deletes it. So the number of subscriptions
// during an iteration goes from ExistingSubscriptions to that number plus the batch size.
//

using System.Linq.Expressions;
using System.Xml.Linq;

using BenchmarkDotNet.Attributes;

using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;

namespace Perf.Reaqtor.QueryEngine;

[BenchmarkCategory("CreateSubscription")]
public class SubscriptionCreationBenchmarks
{
    private const int BatchSize = 100;

    private readonly SimpleCompiledDelegateCache _cache = new();
    private readonly InMemoryKeyValueStore _transactionLog = new();
    private EngineHost _host;
    private CheckpointingQueryEngine _engine;
    private Query[] _batch;

    [Params(0, 5_000)]
    public int ExistingSubscriptions { get; set; }

    [Params(false, true)]
    public bool Templatize { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        _host = new EngineHost();

        try
        {
            _engine = await _host.CreateEngineAsync(Templatize, _cache, _transactionLog).ConfigureAwait(false);

            foreach (var query in Queries.CreateMany("existing", ExistingSubscriptions))
            {
                await query.CreateAsync(_engine).ConfigureAwait(false);
            }

            await TruncateTransactionLogAsync().ConfigureAwait(false);

            _batch = Queries.CreateMany("new", BatchSize);

            //
            // The first use fills the cache and adds the template.
            //
            await WarmCache().ConfigureAwait(false);
            await CheckAsync().ConfigureAwait(false);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    [IterationCleanup]
    public void DeleteBatch() => DeleteBatchAsync().GetAwaiter().GetResult();

    [GlobalCleanup]
    public void Cleanup()
    {
        _engine?.Dispose();
        _host.Dispose();
    }

    [Benchmark(Baseline = true, OperationsPerInvoke = BatchSize)]
    public async Task<int> WarmCache()
    {
        foreach (var query in _batch)
        {
            await query.CreateAsync(_engine).ConfigureAwait(false);
        }

        return _cache.Count;
    }

    [Benchmark(OperationsPerInvoke = BatchSize)]
    public async Task<int> ColdCache()
    {
        foreach (var query in _batch)
        {
            _cache.Clear();

            await query.CreateAsync(_engine).ConfigureAwait(false);
        }

        return _cache.Count;
    }

    /// <summary>
    /// Takes a checkpoint, and checks that the existing subscriptions are no longer in the transaction log.
    /// </summary>
    private async Task TruncateTransactionLogAsync()
    {
        using (var writer = new InMemoryStateWriter(new InMemoryStateStore("setup"), CheckpointKind.Full))
        {
            await _engine.CheckpointAsync(writer).ConfigureAwait(false);
        }

        using var stream = new MemoryStream();
        _transactionLog.Save(stream);
        stream.Position = 0;

        var entries = XDocument.Load(stream).Root.Elements().Count();
        Check.Equal(true, entries < 10, $"a short transaction log after a checkpoint, with {entries} entries");
    }

    private async Task DeleteBatchAsync()
    {
        foreach (var query in _batch)
        {
            await query.DeleteAsync(_engine).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Checks that the subscriptions work, that they have a template only if they should, and that the two
    /// benchmarks hit and miss the cache. Leaves the batch deleted and the cache warm.
    /// </summary>
    private async Task CheckAsync()
    {
        foreach (var query in _batch)
        {
            query.Channel.Publish(1);

            Check.Equal(1, query.Sink.Count, "events received by " + query.Uri);

            var isTemplatized = _engine.ReactiveService.Subscriptions[query.Uri].Expression is InvocationExpression { Expression: ParameterExpression { Name: var name } }
                && name.StartsWith("rx://template/", StringComparison.Ordinal);

            Check.Equal(Templatize, isTemplatized, "use of a template by " + query.Uri);
        }

        await DeleteBatchAsync().ConfigureAwait(false);

        var warm = _cache.Count;
        Check.Equal(warm, await WarmCache().ConfigureAwait(false), "delegates in the cache after hits");
        await DeleteBatchAsync().ConfigureAwait(false);

        _cache.Clear();
        await _batch[0].CreateAsync(_engine).ConfigureAwait(false);
        Check.Equal(true, _cache.Count > 0, "compilation after a miss");
        await _batch[0].DeleteAsync(_engine).ConfigureAwait(false);
    }
}
