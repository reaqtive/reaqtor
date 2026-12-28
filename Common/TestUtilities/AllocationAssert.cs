// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

/// <summary>
/// Checks the memory that an operation allocates.
/// </summary>
public static class AllocationAssert
{
    /// <summary>
    /// Checks that an operation does not allocate memory on the managed heap when it is warm.
    /// </summary>
    /// <param name="operation">The operation. It runs many times, on the current thread.</param>
    /// <remarks>
    /// Only the current thread is measured, so other threads have no effect. The first runs can allocate, to
    /// fill caches or because the code is not optimized yet, so the check passes when one whole round of
    /// operations allocates nothing. An operation that always allocates does so in every round.
    /// </remarks>
    public static void DoesNotAllocate(Action operation)
    {
        const int Rounds = 20;
        const int OperationsPerRound = 1_000;

        var allocated = 0L;

        for (var round = 0; round < Rounds; round++)
        {
            var before = GC.GetAllocatedBytesForCurrentThread();

            for (var i = 0; i < OperationsPerRound; i++)
            {
                operation();
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;

            if (allocated == 0)
            {
                return;
            }

            //
            // Gives the runtime time to compile optimized code on its own thread.
            //
            Thread.Sleep(50);
        }

        Assert.Fail($"{OperationsPerRound} operations allocated {allocated} bytes.");
    }
}
