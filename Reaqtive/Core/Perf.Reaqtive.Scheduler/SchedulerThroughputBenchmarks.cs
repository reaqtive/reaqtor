// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// Does the scheduler run more tasks per second when it has more workers?
//
// Each category answers this for one kind of load. Times are per task execution, measured from the start
// of scheduling until the last task has finished:
//
//   - EmptyTasks: one thread schedules tasks that do nothing, so this is the scheduler's own overhead.
//     That thread can be the bottleneck, and then more workers do not help.
//   - RecurringTasks: the tasks ask to run again, as the query engine's event-processing tasks do, so the
//     workers themselves do the scheduling and compete with each other.
//   - CpuBoundTasks: each task does several microseconds of work, so this shows how close the scheduler
//     gets to using every worker.
//
// The baseline is the .NET thread pool. It ignores the Workers parameter, so it is a fixed reference and
// the ratios can be compared between worker counts. It is not an equivalent: it has no priorities,
// pausing or accounting. A machine with fewer processors than workers cannot show any more scaling.
//
// The physical scheduler's own Schedule method is internal, so the tasks go through one logical
// scheduler. Its lock and its accounting are part of the result. The accounting reads the thread's cycle
// count on Windows only, so results from Windows and Linux are not comparable.
//
// Everything is warm: the setup starts the workers and runs each kind of task once.
//

using BenchmarkDotNet.Attributes;

using Reaqtive.Scheduler;

namespace Perf.Reaqtive.Scheduler;

public class SchedulerThroughputBenchmarks
{
    private const int EmptyTaskCount = 10_000;
    private const int RecurringTaskCount = 100;
    private const int RunsPerRecurringTask = 100;
    private const int CpuBoundTaskCount = 1_000;
    private const int CpuBoundIterations = 10_000;

    private Drain _drain;
    private BenchmarkTask[] _emptyTasks;
    private BenchmarkTask[] _recurringTasks;
    private BenchmarkTask[] _cpuBoundTasks;
    private PhysicalScheduler _physicalScheduler;
    private LogicalScheduler _scheduler;

    [Params(1, 2, 4, 8)]
    public int Workers { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _drain = new Drain();
        _emptyTasks = [.. Enumerable.Repeat(new EmptyTask(_drain), EmptyTaskCount)];
        _recurringTasks = [.. Enumerable.Range(0, RecurringTaskCount).Select(_ => new RecurringTask(_drain, RunsPerRecurringTask))];
        _cpuBoundTasks = [.. Enumerable.Range(0, CpuBoundTaskCount).Select(_ => new CpuBoundTask(_drain, CpuBoundIterations))];
        _physicalScheduler = PhysicalScheduler.Create(Workers);

        //
        // The workers are foreground threads, so they keep the process alive if the setup fails.
        //
        try
        {
            _scheduler = new LogicalScheduler(_physicalScheduler);

            Reaqtive_EmptyTasks();
            Reaqtive_RecurringTasks();
            Reaqtive_CpuBoundTasks();

            CheckExecutionCount(EmptyTaskCount + (RecurringTaskCount * RunsPerRecurringTask) + CpuBoundTaskCount);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    private void CheckExecutionCount(int expected)
    {
        //
        // The scheduler counts an execution just after the task returns, which is after the task has
        // signalled the drain, so the last few can be late.
        //
        if (!SpinWait.SpinUntil(() => _scheduler.QueryPerformanceCounters(includeChildren: false).TaskExecutionCount == expected, TimeSpan.FromSeconds(10)))
        {
            throw new InvalidOperationException($"The scheduler did not report {expected} task executions.");
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _scheduler?.Dispose();
        _physicalScheduler.Dispose();
        _drain.Dispose();
    }

    private void RunOnThreadPool(BenchmarkTask[] tasks)
    {
        _drain.Expect(tasks.Length);

        foreach (var task in tasks)
        {
            task.Queue();
        }

        _drain.Wait();
    }

    private void RunOnScheduler(BenchmarkTask[] tasks)
    {
        _drain.Expect(tasks.Length);

        foreach (var task in tasks)
        {
            _scheduler.Schedule(task);
        }

        _drain.Wait();
    }

    [BenchmarkCategory("EmptyTasks"), Benchmark(Baseline = true, OperationsPerInvoke = EmptyTaskCount)]
    public void ThreadPool_EmptyTasks() => RunOnThreadPool(_emptyTasks);

    [BenchmarkCategory("EmptyTasks"), Benchmark(OperationsPerInvoke = EmptyTaskCount)]
    public void Reaqtive_EmptyTasks() => RunOnScheduler(_emptyTasks);

    [BenchmarkCategory("RecurringTasks"), Benchmark(Baseline = true, OperationsPerInvoke = RecurringTaskCount * RunsPerRecurringTask)]
    public void ThreadPool_RecurringTasks() => RunOnThreadPool(_recurringTasks);

    [BenchmarkCategory("RecurringTasks"), Benchmark(OperationsPerInvoke = RecurringTaskCount * RunsPerRecurringTask)]
    public void Reaqtive_RecurringTasks() => RunOnScheduler(_recurringTasks);

    [BenchmarkCategory("CpuBoundTasks"), Benchmark(Baseline = true, OperationsPerInvoke = CpuBoundTaskCount)]
    public void ThreadPool_CpuBoundTasks() => RunOnThreadPool(_cpuBoundTasks);

    [BenchmarkCategory("CpuBoundTasks"), Benchmark(OperationsPerInvoke = CpuBoundTaskCount)]
    public void Reaqtive_CpuBoundTasks() => RunOnScheduler(_cpuBoundTasks);
}
