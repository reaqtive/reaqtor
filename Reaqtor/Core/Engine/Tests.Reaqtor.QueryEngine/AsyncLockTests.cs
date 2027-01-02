// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace Tests.Reaqtor.QueryEngine;

[TestClass]
public class AsyncLockTests
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    [TestMethod]
    public async Task AsyncLock_CanceledWaiters_LeaveTheQueue()
    {
        using var l = new AsyncLock();

        var holder = await l.EnterAsync();

        for (var i = 0; i < 5; i++)
        {
            using var cancel = new CancellationTokenSource();
            var waiter = l.EnterAsync(cancel.Token);

            Assert.IsFalse(waiter.IsCompleted);

            await cancel.CancelAsync();
            await Assert.ThrowsAsync<OperationCanceledException>(() => waiter.WaitAsync(Timeout));
        }

        holder.Dispose();

        // If a canceled waiter were still in the queue, it would get the lock first.
        var next = l.EnterAsync();
        Assert.IsTrue(next.IsCompletedSuccessfully);

        (await next).Dispose();
    }

    [TestMethod]
    public async Task AsyncLock_CanceledToken_DoesNotTakeFreeLock()
    {
        using var l = new AsyncLock();

        await Assert.ThrowsAsync<OperationCanceledException>(() => l.EnterAsync(new CancellationToken(canceled: true)));

        var next = l.EnterAsync();
        Assert.IsTrue(next.IsCompletedSuccessfully);

        (await next).Dispose();
    }

    [TestMethod]
    public async Task AsyncLock_CanceledWaiter_DoesNotAffectHolderOrOtherWaiters()
    {
        using var l = new AsyncLock();
        using var cancel = new CancellationTokenSource();

        var holder = await l.EnterAsync();

        var canceled = l.EnterAsync(cancel.Token);
        var waiter = l.EnterAsync();

        await cancel.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => canceled.WaitAsync(Timeout));

        // The holder still has the lock.
        Assert.IsFalse(waiter.IsCompleted);

        holder.Dispose();

        (await waiter.WaitAsync(Timeout)).Dispose();
    }
}
