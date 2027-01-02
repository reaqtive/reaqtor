// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using Reaqtive.Scheduler;

namespace Perf.Reaqtive.Scheduler;

/// <summary>
/// A task that runs on a Reaqtive scheduler or on the .NET thread pool, so both do the same work.
/// </summary>
internal abstract class BenchmarkTask : ISchedulerTask, IThreadPoolWorkItem
{
    public long Priority => 0;

    public bool IsRunnable => true;

    public void RecalculatePriority()
    {
    }

    public bool Execute(IScheduler scheduler) => Run();

    public void Execute()
    {
        if (!Run())
        {
            Queue();
        }
    }

    public void Queue() => ThreadPool.UnsafeQueueUserWorkItem(this, preferLocal: false);

    /// <returns><c>true</c> if the task has finished; <c>false</c> if it must run again.</returns>
    protected abstract bool Run();
}

/// <summary>Does nothing except report that it ran. One instance can be scheduled many times.</summary>
internal sealed class EmptyTask(Drain drain) : BenchmarkTask
{
    protected override bool Run()
    {
        drain.Signal();
        return true;
    }
}

/// <summary>Keeps a processor busy for a fixed amount of work. Each instance is scheduled once at a time.</summary>
internal sealed class CpuBoundTask(Drain drain, int iterations) : BenchmarkTask
{
    private ulong _result;

    protected override bool Run()
    {
        var state = 88172645463325252UL;

        for (var i = 0; i < iterations; i++)
        {
            state ^= state << 13;
            state ^= state >> 7;
            state ^= state << 17;
        }

        Volatile.Write(ref _result, state);
        drain.Signal();
        return true;
    }
}

/// <summary>Asks to run again until it has run a number of times. Each instance is scheduled once at a time.</summary>
internal sealed class RecurringTask(Drain drain, int runs) : BenchmarkTask
{
    private readonly int _runs = runs;
    private int _remaining = runs;

    protected override bool Run()
    {
        if (--_remaining > 0)
        {
            return false;
        }

        //
        // Get ready for the next invocation first, as it can start as soon as the drain has the signal.
        //
        _remaining = _runs;
        drain.Signal();
        return true;
    }
}
