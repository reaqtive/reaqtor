// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;

using Reaqtive;

namespace Perf.Reaqtor.QueryEngine;

/// <summary>
/// Carries events from a benchmark to one subscription. The expressions in the engine refer to a channel by
/// its name, because they must survive serialization.
/// </summary>
/// <remarks>
/// A channel has one observer only, so that adding a subscription costs the same however many there are.
/// </remarks>
public sealed class EventChannel<T>
{
    private static readonly ConcurrentDictionary<string, EventChannel<T>> s_channels = new();

    private volatile IObserver<T> _observer;

    private EventChannel() { }

    public static EventChannel<T> Get(string name) => s_channels.GetOrAdd(name, _ => new EventChannel<T>());

    public bool HasSubscription => _observer != null;

    public void Publish(T value)
    {
        var observer = _observer ?? throw new InvalidOperationException("Nothing is subscribed to the channel.");

        observer.OnNext(value);
    }

    internal void Attach(IObserver<T> observer)
    {
        if (Interlocked.CompareExchange(ref _observer, observer, null) != null)
        {
            throw new InvalidOperationException("The channel already has a subscription.");
        }
    }

    internal void Detach(IObserver<T> observer) => Interlocked.CompareExchange(ref _observer, null, observer);
}

/// <summary>
/// A source that runs the operators on the thread that publishes the event.
/// </summary>
public sealed class SynchronousSource<T> : SubscribableBase<T>
{
    private readonly EventChannel<T> _channel;

    public SynchronousSource(string channel) => _channel = EventChannel<T>.Get(channel);

    protected override ISubscription SubscribeCore(IObserver<T> observer) => new Subscription(this, observer);

    private sealed class Subscription(SynchronousSource<T> parent, IObserver<T> observer) : UnaryOperator<SynchronousSource<T>, T>(parent, observer), IObserver<T>, IUnloadableOperator
    {
        public void OnNext(T value) => Output.OnNext(value);

        public void OnError(Exception error) => Output.OnError(error);

        public void OnCompleted() => Output.OnCompleted();

        public void Unload() => Params._channel.Detach(this);

        protected override void OnStart() => Params._channel.Attach(this);

        protected override void OnDispose() => Params._channel.Detach(this);
    }
}

/// <summary>
/// A source that queues events and runs the operators on the engine's scheduler, as the sources of a real
/// host do.
/// </summary>
public sealed class ScheduledSource<T> : SubscribableBase<T>
{
    private readonly EventChannel<T> _channel;

    public ScheduledSource(string channel) => _channel = EventChannel<T>.Get(channel);

    protected override ISubscription SubscribeCore(IObserver<T> observer) => new Subscription(this, observer);

    private sealed class Subscription(ScheduledSource<T> parent, IObserver<T> observer) : ContextSwitchOperator<ScheduledSource<T>, T>(parent, observer), IUnloadableOperator
    {
        public override string Name => "perf:ScheduledSource";

        public override Version Version => new(1, 0, 0, 0);

        public void Unload() => Params._channel.Detach(this);

        protected override void OnStart()
        {
            base.OnStart();

            Params._channel.Attach(this);
        }

        protected override void OnDispose()
        {
            Params._channel.Detach(this);

            base.OnDispose();
        }
    }
}
