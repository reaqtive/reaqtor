// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using Reaqtive.Scheduler;

namespace Perf.Reaqtive.Linq;

/// <summary>
/// Runs a task at once, on the thread that schedules it. This is for operators such as Window, which use a task
/// to subscribe to their source: without it, the first events could arrive before the operator is ready. It does
/// not support operators that depend on time.
/// </summary>
internal sealed class ImmediateScheduler : IScheduler
{
    public DateTimeOffset Now => DateTimeOffset.UtcNow;

    public event EventHandler<SchedulerUnhandledExceptionEventArgs> UnhandledException
    {
        add { }
        remove { }
    }

    public IScheduler CreateChildScheduler() => new ImmediateScheduler();

    public void Schedule(ISchedulerTask task)
    {
        while (!task.Execute(this))
        {
        }
    }

    public void Schedule(TimeSpan dueTime, ISchedulerTask task) => throw new NotSupportedException();

    public void Schedule(DateTimeOffset dueTime, ISchedulerTask task) => throw new NotSupportedException();

    public Task PauseAsync() => throw new NotSupportedException();

    public void Continue() => throw new NotSupportedException();

    public void RecalculatePriority() { }

    public bool CheckAccess() => true;

    public void VerifyAccess() { }

    public void Dispose() { }
}
