// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections;
using System.Linq.CompilerServices.TypeSystem;
using System.Linq.Expressions;

using Reaqtive;
using Reaqtive.Scheduler;

using Reaqtor;
using Reaqtor.Expressions.Core;
using Reaqtor.Metadata;
using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;
using Reaqtor.Reliable;
using Reaqtor.Reliable.Expressions;

namespace Perf.Reaqtor.QueryEngine;

/// <summary>
/// Owns the scheduler and creates query engines on it.
/// </summary>
/// <remarks>
/// The threads of the scheduler are foreground threads: the process does not exit until the host is disposed,
/// so a benchmark must dispose it before it lets an exception through.
/// </remarks>
internal sealed class EngineHost : IDisposable
{
    private static readonly Uri s_engineUri = new("perf://engine/1");

    private static readonly IQuotedTypeConversionTargets s_conversionTargets = QuotedTypeConversionTargets.From(new Dictionary<Type, Type>
    {
        { typeof(ReactiveQbservable), typeof(Subscribable) },
        { typeof(ReactiveQbserver), typeof(Observer) },
        { typeof(ReactiveQubjectFactory), typeof(ReliableSubjectFactory) },
    });

    private readonly PhysicalScheduler _physicalScheduler = PhysicalScheduler.Create();
    private readonly LogicalScheduler _logicalScheduler;

    public EngineHost() => _logicalScheduler = new LogicalScheduler(_physicalScheduler);

    public IScheduler Scheduler => _logicalScheduler;

    /// <summary>
    /// Creates an engine without any definitions, as a host does before recovery.
    /// </summary>
    public CheckpointingQueryEngine CreateEmptyEngine(bool templatize = false, ICompiledDelegateCache delegateCache = null, InMemoryKeyValueStore transactionLog = null)
    {
        var engine = new CheckpointingQueryEngine(
            s_engineUri,
            new NoServiceResolver(),
            _logicalScheduler.CreateChildScheduler(),
            new EmptyMetadata(),
            transactionLog ?? new InMemoryKeyValueStore(),
            SerializationPolicy.Default,
            s_conversionTargets,
            traceSource: null,
            delegateCache);

        engine.Options.TemplatizeExpressions = templatize;

        return engine;
    }

    /// <summary>
    /// Creates an engine that has the definitions used by <see cref="Queries"/>.
    /// </summary>
    public async Task<CheckpointingQueryEngine> CreateEngineAsync(bool templatize = false, ICompiledDelegateCache delegateCache = null, InMemoryKeyValueStore transactionLog = null)
    {
        var engine = CreateEmptyEngine(templatize: false, delegateCache, transactionLog);
        var service = engine.ServiceProvider;

        await DefineObservableAsync<Func<Tuple<string>, ISubscribable<T>>>(Queries.SynchronousSource, t => new SynchronousSource<T>(t.Item1)).ConfigureAwait(false);
        await DefineObservableAsync<Func<Tuple<string>, ISubscribable<T>>>(Queries.ScheduledSource, t => new ScheduledSource<T>(t.Item1)).ConfigureAwait(false);
        await DefineObservableAsync<Func<Tuple<IReactiveQbservable<T>, Expression<Func<T, bool>>>, IReactiveQbservable<T>>>(Queries.Where, t => ReactiveQbservable.Where(t.Item1, t.Item2)).ConfigureAwait(false);
        await DefineObservableAsync<Func<Tuple<IReactiveQbservable<T>, Expression<Func<T, R>>>, IReactiveQbservable<R>>>(Queries.Select, t => ReactiveQbservable.Select(t.Item1, t.Item2)).ConfigureAwait(false);
        await DefineObservableAsync<Func<Tuple<IReactiveQbservable<T>, R, Expression<Func<R, T, R>>>, IReactiveQbservable<R>>>(Queries.Scan, t => ReactiveQbservable.Scan(t.Item1, t.Item2, t.Item3)).ConfigureAwait(false);

        Expression<Func<Tuple<string>, IObserver<T>>> sink = t => EventSink<T>.Get(t.Item1);
        await service.DefineObserverAsync(new Uri(Queries.Sink), sink, state: null, CancellationToken.None).ConfigureAwait(false);

        //
        // Templating is for the subscriptions. If it is on earlier, the engine also makes templates of the
        // definitions, and then it cannot bind the parameterized ones.
        //
        engine.Options.TemplatizeExpressions = templatize;

        return engine;

        Task DefineObservableAsync<TDelegate>(string uri, Expression<TDelegate> definition) =>
            service.DefineObservableAsync(new Uri(uri), definition, state: null, CancellationToken.None);
    }

    /// <summary>
    /// Adds the definitions used by <see cref="Queries.CreateHigherOrder"/>. They are separate, so that the other
    /// benchmarks do not save and recover them.
    /// </summary>
    public static async Task DefineHigherOrderOperatorsAsync(CheckpointingQueryEngine engine)
    {
        await DefineAsync<Func<Tuple<IReactiveQbservable<T>, int>, IReactiveQbservable<IReactiveQbservable<T>>>>(Queries.Window, t => ReactiveQbservable.Window(t.Item1, t.Item2)).ConfigureAwait(false);
        await DefineAsync<Func<Tuple<IReactiveQbservable<T>, Expression<Func<T, R>>>, IReactiveQbservable<IReactiveGroupedQbservable<R, T>>>>(Queries.GroupBy, t => ReactiveQbservable.GroupBy(t.Item1, t.Item2)).ConfigureAwait(false);
        await DefineAsync<Func<Tuple<IReactiveQbservable<int>>, IReactiveQbservable<int>>>(Queries.Sum, t => ReactiveQbservable.Sum(t.Item1)).ConfigureAwait(false);
        await DefineAsync<Func<Tuple<IReactiveQbservable<T>, Expression<Func<T, IReactiveQbservable<R>>>>, IReactiveQbservable<R>>>(Queries.SelectMany, t => ReactiveQbservable.SelectMany(t.Item1, t.Item2)).ConfigureAwait(false);

        Task DefineAsync<TDelegate>(string uri, Expression<TDelegate> definition) =>
            engine.ServiceProvider.DefineObservableAsync(new Uri(uri), definition, state: null, CancellationToken.None);
    }

    public void Dispose()
    {
        _logicalScheduler.Dispose();
        _physicalScheduler.Dispose();
    }

    /// <summary>There are no other engines to connect to.</summary>
    private sealed class NoServiceResolver : IReactiveServiceResolver
    {
        public bool TryResolve(Uri uri, out IReactive service)
        {
            service = null;
            return false;
        }

        public bool TryResolve(Uri uri, out IReactiveProxy service)
        {
            service = null;
            return false;
        }

        public bool TryResolveReliable(Uri uri, out IReliableReactive service)
        {
            service = null;
            return false;
        }
    }

    /// <summary>All definitions are in the engine, so the external registry is empty.</summary>
    private sealed class EmptyMetadata : IReactiveMetadata
    {
        public IQueryableDictionary<Uri, IReactiveStreamFactoryDefinition> StreamFactories { get; } = new EmptyDictionary<IReactiveStreamFactoryDefinition>();

        public IQueryableDictionary<Uri, IReactiveStreamProcess> Streams { get; } = new EmptyDictionary<IReactiveStreamProcess>();

        public IQueryableDictionary<Uri, IReactiveObservableDefinition> Observables { get; } = new EmptyDictionary<IReactiveObservableDefinition>();

        public IQueryableDictionary<Uri, IReactiveObserverDefinition> Observers { get; } = new EmptyDictionary<IReactiveObserverDefinition>();

        public IQueryableDictionary<Uri, IReactiveSubscriptionFactoryDefinition> SubscriptionFactories { get; } = new EmptyDictionary<IReactiveSubscriptionFactoryDefinition>();

        public IQueryableDictionary<Uri, IReactiveSubscriptionProcess> Subscriptions { get; } = new EmptyDictionary<IReactiveSubscriptionProcess>();
    }

    private sealed class EmptyDictionary<TValue> : IQueryableDictionary<Uri, TValue>
    {
        private static readonly IQueryable<KeyValuePair<Uri, TValue>> s_empty = Array.Empty<KeyValuePair<Uri, TValue>>().AsQueryable();

        public TValue this[Uri key] => throw new KeyNotFoundException();

        public int Count => 0;

        public IQueryable<Uri> Keys => s_empty.Select(entry => entry.Key);

        public IQueryable<TValue> Values => s_empty.Select(entry => entry.Value);

        IEnumerable<Uri> IReadOnlyDictionary<Uri, TValue>.Keys => [];

        IEnumerable<TValue> IReadOnlyDictionary<Uri, TValue>.Values => [];

        public Type ElementType => s_empty.ElementType;

        public Expression Expression => s_empty.Expression;

        public IQueryProvider Provider => s_empty.Provider;

        public bool ContainsKey(Uri key) => false;

        public bool TryGetValue(Uri key, out TValue value)
        {
            value = default;
            return false;
        }

        public IEnumerator<KeyValuePair<Uri, TValue>> GetEnumerator() => s_empty.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
