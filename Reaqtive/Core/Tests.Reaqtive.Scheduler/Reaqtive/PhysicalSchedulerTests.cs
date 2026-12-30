// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using Reaqtive.Scheduler;

namespace Test.Reaqtive.Scheduler;

[TestClass]
public class PhysicalSchedulerTests
{
    /// <summary>
    /// The counter that selects a worker must keep giving a valid index when it passes the largest signed value,
    /// and when it wraps around to zero. Every run of a task uses it, also when a worker puts a task back.
    /// </summary>
    [TestMethod]
    [DataRow(1, (uint)int.MaxValue)]
    [DataRow(3, (uint)int.MaxValue)]
    [DataRow(4, (uint)int.MaxValue)]
    [DataRow(1, uint.MaxValue)]
    [DataRow(3, uint.MaxValue)]
    [DataRow(4, uint.MaxValue)]
    public void PhysicalScheduler_WorkerCounterOverflow(int workers, uint boundary)
    {
        const int Tasks = 50;
        const int RunsPerTask = 4;

        using var physical = PhysicalScheduler.Create(workers);
        using var logical = new LogicalScheduler(physical);
        using var runs = new CountdownEvent(Tasks * RunsPerTask);

        var start = boundary - 100;
        physical._currentWorker = start;

        for (var i = 0; i < Tasks; i++)
        {
            logical.Schedule(new RepeatingTask(runs, RunsPerTask));
        }

        Assert.IsTrue(runs.Wait(TimeSpan.FromSeconds(30)), $"{runs.CurrentCount} runs are missing.");

        // Checks that the runs did cross the boundary.
        Assert.AreEqual(unchecked(start + (Tasks * RunsPerTask)), physical._currentWorker);
    }

    private sealed class RepeatingTask(CountdownEvent runs, int count) : ISchedulerTask
    {
        private int _remaining = count;

        public long Priority => 1;

        public bool IsRunnable => true;

        public bool Execute(IScheduler scheduler)
        {
            var completed = --_remaining == 0;

            runs.Signal();

            return completed;
        }

        public void RecalculatePriority()
        {
        }
    }
}
