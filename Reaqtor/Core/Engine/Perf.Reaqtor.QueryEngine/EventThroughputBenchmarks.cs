// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of taking one event through a subscription (Where, Select, Scan and a sink). The questions are:
//
//   - Do the operators run as fast in an engine as in a subscription that C# code creates directly? The
//     engine compiles its operators from expression trees. Compare Engine with Direct, the baseline.
//   - What does the scheduler add? Compare the two categories:
//       SynchronousEvents: the operators run on the publishing thread. This is the cost of the operators.
//       ScheduledEvents: the source queues each event, and a scheduler thread runs the operators, as the
//       sources of a real host do.
//   - Does the cost change with the number of subscriptions?
//
// Every invocation makes the same number of deliveries, and the results are per delivery (one event through
// one subscription), so they can be compared across all parameters. ScheduledEvents measures elapsed time:
// with 100 subscriptions, the scheduler threads (one for each processor) share the work. It includes the
// time for the queues to drain. With one subscription, the whole load can wait in one queue.
//
// The subscriptions exist before the measurement, so no compilation is measured.
//

using BenchmarkDotNet.Attributes;

using Reaqtive;

using Reaqtor.QueryEngine;

namespace Perf.Reaqtor.QueryEngine;

public class EventThroughputBenchmarks
{
    private const int Deliveries = 10_000;

    private static readonly TimeSpan s_timeout = TimeSpan.FromSeconds(30);

    private readonly List<ISubscription> _directSubscriptions = [];
    private EngineHost _host;
    private CheckpointingQueryEngine _engine;
    private Query[] _queries;
    private CountdownEvent _received;
    private int _events;

    [Params(1, 100)]
    public int Subscriptions { get; set; }

    [GlobalSetup(Target = nameof(Synchronous_Direct))]
    public Task SetupSynchronousDirect() => SetupAsync(Queries.SynchronousSource, SubscribeDirectAsync);

    [GlobalSetup(Target = nameof(Synchronous_Engine))]
    public Task SetupSynchronousEngine() => SetupAsync(Queries.SynchronousSource, SubscribeInEngineAsync);

    [GlobalSetup(Target = nameof(Scheduled_Direct))]
    public Task SetupScheduledDirect() => SetupAsync(Queries.ScheduledSource, SubscribeDirectAsync);

    [GlobalSetup(Target = nameof(Scheduled_Engine))]
    public Task SetupScheduledEngine() => SetupAsync(Queries.ScheduledSource, SubscribeInEngineAsync);

    [GlobalCleanup]
    public void Cleanup()
    {
        foreach (var subscription in _directSubscriptions)
        {
            subscription.Dispose();
        }

        _engine?.Dispose();
        _host.Dispose();
        _received?.Dispose();
    }

    [BenchmarkCategory("SynchronousEvents"), Benchmark(Baseline = true, OperationsPerInvoke = Deliveries)]
    public int Synchronous_Direct() => Publish();

    [BenchmarkCategory("SynchronousEvents"), Benchmark(OperationsPerInvoke = Deliveries)]
    public int Synchronous_Engine() => Publish();

    [BenchmarkCategory("ScheduledEvents"), Benchmark(Baseline = true, OperationsPerInvoke = Deliveries)]
    public int Scheduled_Direct() => PublishAndWait();

    [BenchmarkCategory("ScheduledEvents"), Benchmark(OperationsPerInvoke = Deliveries)]
    public int Scheduled_Engine() => PublishAndWait();

    private int Publish()
    {
        for (var i = 0; i < _events; i++)
        {
            foreach (var query in _queries)
            {
                query.Channel.Publish(i);
            }
        }

        return _queries[^1].Sink.Last;
    }

    private int PublishAndWait()
    {
        _received.Reset();

        foreach (var query in _queries)
        {
            query.Sink.Expect(_events, _received);
        }

        Publish();

        if (!_received.Wait(s_timeout))
        {
            Cleanup();
            throw new TimeoutException($"The events did not arrive at {_received.CurrentCount} of the sinks.");
        }

        return _queries[^1].Sink.Last;
    }

    private async Task SetupAsync(string source, Func<string, Task> subscribe)
    {
        _host = new EngineHost();

        try
        {
            _events = Deliveries / Subscriptions;
            _received = new CountdownEvent(Subscriptions);
            _queries = Queries.CreateMany("throughput", Subscriptions, source: source);

            await subscribe(source).ConfigureAwait(false);

            //
            // Waiting works for both kinds of source. Every subscription must receive every event and
            // calculate the right sum.
            //
            PublishAndWait();

            var expected = Enumerable.Range(0, _events).Sum(x => Queries.Project(x, shape: 0));

            foreach (var query in _queries)
            {
                Check.Equal(_events, query.Sink.Count, "events received by " + query.Uri);
                Check.Equal(expected, query.Sink.Last, "sum received by " + query.Uri);
            }
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    private async Task SubscribeInEngineAsync(string source)
    {
        _engine = await _host.CreateEngineAsync().ConfigureAwait(false);

        foreach (var query in _queries)
        {
            await query.CreateAsync(_engine).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Creates the subscriptions that the expressions from <see cref="Queries.Create"/> describe.
    /// </summary>
    private Task SubscribeDirectAsync(string source)
    {
        for (var i = 0; i < _queries.Length; i++)
        {
            var query = _queries[i];
            var name = "throughput" + i;
            var unique = -1 - i;

            ISubscribable<int> events = source == Queries.ScheduledSource ? new ScheduledSource<int>(name) : new SynchronousSource<int>(name);

            var subscription = events
                .Where(x => x != unique)
                .Select(x => x + 1 + 2 + 3 + 4 + 5 + 6 + 7 + 8)
                .Scan(0, (sum, x) => sum + x)
                .Subscribe(query.Sink);

            _directSubscriptions.Add(subscription);

            SubscriptionInitializeVisitor.Initialize(subscription, new OperatorContext(query.Uri, _host.Scheduler));
        }

        return Task.CompletedTask;
    }
}
