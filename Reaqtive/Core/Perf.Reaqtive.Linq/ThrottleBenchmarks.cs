// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// What does Throttle cost for each event of a fast source?
//
// Every event cancels the timer of the previous one and starts another, so this measures the timers as much
// as the operator. The duration is an hour, so no timer fires and no event passes: the result is the cost of
// an event that Throttle drops. Rx uses its default scheduler, and Reaqtive its own scheduler.
//
// Times are per event pushed in. Everything is warm: see OperatorChainBenchmarks.
//

using BenchmarkDotNet.Attributes;

using Reaqtive;
using Reaqtive.Scheduler;

using Rx = System.Reactive.Linq.Observable;

namespace Perf.Reaqtive.Linq;

public class ThrottleBenchmarks
{
    private const int EventCount = 1_000;

    private static readonly TimeSpan s_duration = TimeSpan.FromHours(1);

    private readonly int[] _events = [.. Enumerable.Range(0, EventCount)];
    private PhysicalScheduler _physicalScheduler;
    private LogicalScheduler _scheduler;
    private Pipeline _pipeline;

    [GlobalSetup(Target = nameof(Rx_Throttle))]
    public void SetupRx() => _pipeline = Pipeline.CreateRx(source => Rx.Throttle(source, s_duration)).Verify(_events, []);

    [GlobalSetup(Target = nameof(Reaqtive_Throttle))]
    public void SetupReaqtive()
    {
        _physicalScheduler = PhysicalScheduler.Create();

        //
        // The threads of the scheduler are foreground threads, so they keep the process alive if the setup fails.
        //
        try
        {
            _scheduler = new LogicalScheduler(_physicalScheduler);

            var context = new OperatorContext(new Uri("perf://subscription/throttle"), _scheduler);
            _pipeline = Pipeline.CreateReaqtive(source => source.Throttle(s_duration), context).Verify(_events, []);
        }
        catch
        {
            Cleanup();
            throw;
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _pipeline?.Dispose();
        _scheduler?.Dispose();
        _physicalScheduler?.Dispose();
    }

    [BenchmarkCategory("Throttle"), Benchmark(Baseline = true, OperationsPerInvoke = EventCount)]
    public long Rx_Throttle() => _pipeline.Push(_events);

    [BenchmarkCategory("Throttle"), Benchmark(OperationsPerInvoke = EventCount)]
    public long Reaqtive_Throttle() => _pipeline.Push(_events);
}
