// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using Reaqtive;

namespace Perf.Reaqtive.Linq;

/// <summary>
/// A running query with a subject at the start and an observer at the end.
/// </summary>
/// <remarks>
/// Queries for both libraries start at the same type of subject and end at the same type of observer, so
/// a difference between two pipelines comes from the operators and from how each library subscribes.
/// </remarks>
internal sealed class Pipeline : IDisposable
{
    /// <summary>For operators that do not depend on time.</summary>
    private static readonly OperatorContext s_context = new(new Uri("perf://subscription/pipeline"), new ImmediateScheduler());

    private readonly SimpleSubject<int> _source = new();
    private readonly CountingObserver _observer = new();
    private readonly IDisposable _subscription;

    private Pipeline(Func<SimpleSubject<int>, CountingObserver, IDisposable> subscribe) => _subscription = subscribe(_source, _observer);

    public static Pipeline CreateReaqtive(Func<ISubscribable<int>, ISubscribable<int>> query, IOperatorContext context = null) => new((source, observer) =>
    {
        var subscription = query(source).Subscribe(observer);

        //
        // No events flow until the operators have subscribed to their inputs and have started.
        //
        SubscriptionInitializeVisitor.Initialize(subscription, context ?? s_context);

        return subscription;
    });

    public static Pipeline CreateRx(Func<IObservable<int>, IObservable<int>> query) => new((source, observer) => query(source).Subscribe(observer));

    /// <returns>The sum of everything that has arrived so far, over all calls.</returns>
    public long Push(int[] events)
    {
        foreach (var value in events)
        {
            _source.OnNext(value);
        }

        return _observer.Sum;
    }

    /// <summary>
    /// Pushes the events through a new pipeline and checks what arrives.
    /// </summary>
    public Pipeline Verify(int[] events, IEnumerable<int> expected)
    {
        var results = expected.ToArray();

        Push(events);

        if (_observer.Count != results.Length || _observer.Sum != results.Sum(value => (long)value))
        {
            throw new InvalidOperationException($"Expected {results.Length} events, but {_observer.Count} arrived, or their values were wrong.");
        }

        return this;
    }

    public void Dispose()
    {
        _subscription.Dispose();
        _source.Dispose();
    }
}
