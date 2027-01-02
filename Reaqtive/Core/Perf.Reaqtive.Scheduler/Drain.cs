// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace Perf.Reaqtive.Scheduler;

/// <summary>
/// Lets a benchmark wait until every task that it scheduled has finished.
/// </summary>
internal sealed class Drain : IDisposable
{
    private static readonly TimeSpan s_timeout = TimeSpan.FromMinutes(1);

    //
    // Each wait consumes the one release made by the last task, so unlike a manual-reset event this needs
    // no reset, which could race with that task.
    //
    private readonly SemaphoreSlim _finished = new(0);
    private int _remaining;

    /// <summary>Sets the number of tasks to wait for. Call this before scheduling the first of them.</summary>
    public void Expect(int tasks) => Volatile.Write(ref _remaining, tasks);

    /// <summary>Reports that one task has finished.</summary>
    public void Signal()
    {
        if (Interlocked.Decrement(ref _remaining) == 0)
        {
            _finished.Release();
        }
    }

    public void Wait()
    {
        if (!_finished.Wait(s_timeout))
        {
            throw new TimeoutException($"{Volatile.Read(ref _remaining)} tasks did not finish within {s_timeout}.");
        }
    }

    public void Dispose() => _finished.Dispose();
}
