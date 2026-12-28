// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Runtime.CompilerServices;

namespace Microsoft.VisualStudio.TestTools.UnitTesting;

public static partial class AssertEx
{
    public static void AreSequenceEqual<T>(IEnumerable<T> expected, IEnumerable<T> actual)
    {
        var expList = expected.ToList();
        var actList = actual.ToList();

        if (expList.Count != actList.Count)
        {
            Assert.Fail("Sequences do not have equal length." + Environment.NewLine + GetValues());
        }

        if (!expList.SequenceEqual(actList))
        {
            Assert.Fail("Sequences are not equal." + Environment.NewLine + GetValues());
        }

        string GetValues()
        {
            var exp = string.Join(", ", expList);
            var act = string.Join(", ", actList);

            return $"Expected = {{{exp}}}{Environment.NewLine}  Actual = {{{act}}}";
        }
    }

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

[AttributeUsage(AttributeTargets.Method, AllowMultiple = false)]
public sealed class FlakyTestMethodAttribute : TestMethodAttribute
{
    private readonly int _repeatCount;

    public FlakyTestMethodAttribute(int repeatCount, [CallerFilePath] string callerFilePath = "", [CallerLineNumber] int callerLineNumber = -1)
        : base(callerFilePath, callerLineNumber) => _repeatCount = repeatCount;

    public override async Task<TestResult[]> ExecuteAsync(ITestMethod testMethod)
    {
        var res = new List<TestResult>();

        for (int i = 0; i < _repeatCount; i++)
        {
            foreach (var x in await base.ExecuteAsync(testMethod).ConfigureAwait(false))
            {
                x.DisplayName = testMethod.TestMethodName + " - Iteration " + (i + 1);
                res.Add(x);
            }
        }

        return [.. res];
    }
}

[AttributeUsage(AttributeTargets.Class, AllowMultiple = false)]
public sealed class FlakyTestClassAttribute : TestClassAttribute
{
    private readonly int _repeatCount;

    public FlakyTestClassAttribute(int repeatCount) => _repeatCount = repeatCount;

    public override TestMethodAttribute GetTestMethodAttribute(TestMethodAttribute testMethodAttribute)
    {
        return new FlakyTestMethodAttribute(_repeatCount);
    }
}
