// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// How does the cost of the scheduler's priority queue grow with the number of items in it?
//
//   - DequeueEnqueue: takes the first item and adds it again with a later priority, which is what a
//     worker does with its queues. The cost should grow with the logarithm of the depth.
//   - RemoveEnqueue: removes a given item and adds it again, which is what a worker does for each ready
//     task when a scheduler pauses or recalculates priorities. The queue searches for the item from the
//     start, so the cost should grow in proportion to the depth.
//
// The queue keeps its depth between operations, so its array does not grow or shrink. The priorities are
// random, with few duplicates, as the due times of timers are.
//
// The baseline is the .NET PriorityQueue, using the same comparer. It does not keep items of equal
// priority in order, which HeapBasedPriorityQueue does.
//
// Everything is warm: the setup fills the queues and runs each operation.
//

using BenchmarkDotNet.Attributes;

using Reaqtive.Scheduler;

namespace Perf.Reaqtive.Scheduler;

public class PriorityQueueBenchmarks
{
    private const int DequeueCount = 1_024;
    private const int RemoveCount = 64;
    private const int MaxDelay = 1_000_000;

    //
    // A worker compares its work items through a delegate too.
    //
    private static readonly Comparer<Item> s_comparer = Comparer<Item>.Create((a, b) => a.Priority.CompareTo(b.Priority));

    private PriorityQueue<Item, Item> _dotNetQueue;
    private HeapBasedPriorityQueue<Item> _reaqtiveQueue;
    private Item[] _dotNetItems;
    private Item[] _reaqtiveItems;
    private int[] _delays;
    private int[] _itemsToRemove;
    private int _nextToRemove;

    [Params(16, 1_024, 65_536)]
    public int Depth { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var random = new Random(42);
        var priorities = CreateRandomNumbers(random, Depth, MaxDelay);

        _delays = CreateRandomNumbers(random, DequeueCount, MaxDelay);

        //
        // An item that has just been added is usually near the end of the queue. If the same few items were
        // removed each time, they would all collect there, so use many more than one invocation needs.
        //
        _itemsToRemove = CreateRandomNumbers(random, RemoveCount * 1_024, Depth);

        _dotNetItems = [.. priorities.Select(priority => new Item { Priority = priority })];
        _reaqtiveItems = [.. priorities.Select(priority => new Item { Priority = priority })];
        _dotNetQueue = new PriorityQueue<Item, Item>(s_comparer);
        _reaqtiveQueue = new HeapBasedPriorityQueue<Item>(s_comparer);

        foreach (var item in _dotNetItems)
        {
            _dotNetQueue.Enqueue(item, item);
        }

        foreach (var item in _reaqtiveItems)
        {
            _reaqtiveQueue.Enqueue(item);
        }

        Check(DotNet_DequeueEnqueue() == Reaqtive_DequeueEnqueue(), "The queues returned different priorities.");
        Check(DotNet_RemoveEnqueue() == RemoveCount && Reaqtive_RemoveEnqueue() == RemoveCount, "An item was not found.");
        Check(_dotNetQueue.Count == Depth && _reaqtiveQueue.Count == Depth, "The depth of a queue changed.");
    }

    private static int[] CreateRandomNumbers(Random random, int count, int max) => [.. Enumerable.Range(0, count).Select(_ => random.Next(max))];

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    [BenchmarkCategory("DequeueEnqueue"), Benchmark(Baseline = true, OperationsPerInvoke = DequeueCount)]
    public long DotNet_DequeueEnqueue()
    {
        var sum = 0L;

        foreach (var delay in _delays)
        {
            var item = _dotNetQueue.Dequeue();
            sum += item.Priority;
            item.Priority += delay;
            _dotNetQueue.Enqueue(item, item);
        }

        return sum;
    }

    [BenchmarkCategory("DequeueEnqueue"), Benchmark(OperationsPerInvoke = DequeueCount)]
    public long Reaqtive_DequeueEnqueue()
    {
        var sum = 0L;

        foreach (var delay in _delays)
        {
            var item = _reaqtiveQueue.Dequeue();
            sum += item.Priority;
            item.Priority += delay;
            _reaqtiveQueue.Enqueue(item);
        }

        return sum;
    }

    [BenchmarkCategory("RemoveEnqueue"), Benchmark(Baseline = true, OperationsPerInvoke = RemoveCount)]
    public int DotNet_RemoveEnqueue()
    {
        var removed = 0;

        foreach (var index in NextItemsToRemove())
        {
            var item = _dotNetItems[index];

            if (_dotNetQueue.Remove(item, out _, out _))
            {
                removed++;
            }

            _dotNetQueue.Enqueue(item, item);
        }

        return removed;
    }

    [BenchmarkCategory("RemoveEnqueue"), Benchmark(OperationsPerInvoke = RemoveCount)]
    public int Reaqtive_RemoveEnqueue()
    {
        var removed = 0;

        foreach (var index in NextItemsToRemove())
        {
            var item = _reaqtiveItems[index];

            if (_reaqtiveQueue.Remove(item))
            {
                removed++;
            }

            _reaqtiveQueue.Enqueue(item);
        }

        return removed;
    }

    private ReadOnlySpan<int> NextItemsToRemove()
    {
        var items = _itemsToRemove.AsSpan(_nextToRemove, RemoveCount);

        _nextToRemove = (_nextToRemove + RemoveCount) % _itemsToRemove.Length;

        return items;
    }

    private sealed class Item
    {
        public long Priority { get; set; }
    }
}
