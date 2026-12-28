// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;

namespace Perf.Reaqtor.QueryEngine;

/// <summary>
/// Receives the results of one subscription. As with <see cref="EventChannel{T}"/>, expressions refer to it by name.
/// </summary>
public sealed class EventSink<T> : IObserver<T>
{
    private static readonly ConcurrentDictionary<string, EventSink<T>> s_sinks = new();

    private CountdownEvent _received;
    private long _remaining;

    private EventSink() { }

    public static EventSink<T> Get(string name) => s_sinks.GetOrAdd(name, _ => new EventSink<T>());

    /// <summary>The number of events received since the last reset.</summary>
    public long Count { get; private set; }

    /// <summary>The most recent event.</summary>
    public T Last { get; private set; }

    /// <summary>
    /// Signals <paramref name="received"/> when another <paramref name="count"/> events have arrived.
    /// Call this before publishing the events.
    /// </summary>
    public void Expect(long count, CountdownEvent received)
    {
        _received = received;
        _remaining = count;
    }

    public void Reset()
    {
        Count = 0;
        Last = default;
    }

    public void OnNext(T value)
    {
        Last = value;
        Count++;

        if (--_remaining == 0)
        {
            _received.Signal();
        }
    }

    public void OnError(Exception error) => throw new InvalidOperationException("The subscription failed.", error);

    public void OnCompleted() => throw new InvalidOperationException("The subscription ended early.");
}
