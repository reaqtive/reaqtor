// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// How does the cost of publishing an event through a subject grow with the number of observers?
//
// SimpleSubject<T> calls a single observer directly, and two or more through a list, so one observer is
// a separate case. Times are per event published, not per observer.
//
// Everything is warm: the observers subscribe in the setup, and the cost of that is not measured.
//

using BenchmarkDotNet.Attributes;

using Reaqtive;

using RxSubject = System.Reactive.Subjects.Subject<int>;

namespace Perf.Reaqtive.Linq;

public class SubjectFanOutBenchmarks
{
    private const int EventCount = 1_000;

    private readonly int[] _events = [.. Enumerable.Range(0, EventCount)];
    private RxSubject _rxSubject;
    private SimpleSubject<int> _reaqtiveSubject;
    private CountingObserver[] _rxObservers;
    private CountingObserver[] _reaqtiveObservers;

    [Params(1, 10, 1_000)]
    public int Observers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _rxSubject = new RxSubject();
        _reaqtiveSubject = new SimpleSubject<int>();
        _rxObservers = Subscribe(_rxSubject);
        _reaqtiveObservers = Subscribe(_reaqtiveSubject);

        Rx_Publish();
        Reaqtive_Publish();

        var expected = _events.Sum(value => (long)value);

        if (!_rxObservers.Concat(_reaqtiveObservers).All(observer => observer.Count == EventCount && observer.Sum == expected))
        {
            throw new InvalidOperationException("An observer did not receive every event.");
        }
    }

    //
    // Disposing a subject drops its observers, so there is no need to keep the subscriptions.
    //
    [GlobalCleanup]
    public void Cleanup()
    {
        _rxSubject.Dispose();
        _reaqtiveSubject.Dispose();
    }

    private CountingObserver[] Subscribe(IObservable<int> subject)
    {
        var observers = new CountingObserver[Observers];

        for (var i = 0; i < observers.Length; i++)
        {
            observers[i] = new CountingObserver();
            subject.Subscribe(observers[i]);
        }

        return observers;
    }

    [BenchmarkCategory("SubjectFanOut"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_Publish()
    {
        foreach (var value in _events)
        {
            _rxSubject.OnNext(value);
        }

        return _rxObservers[^1].Sum;
    }

    [BenchmarkCategory("SubjectFanOut"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_Publish()
    {
        foreach (var value in _events)
        {
            _reaqtiveSubject.OnNext(value);
        }

        return _reaqtiveObservers[^1].Sum;
    }
}
