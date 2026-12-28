// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Runtime.ExceptionServices;

namespace Perf.Reaqtive.Linq;

/// <summary>
/// Records what arrives at the end of a query, so that a benchmark has a result to return and its setup
/// can check that the right events arrived.
/// </summary>
internal sealed class CountingObserver : IObserver<int>
{
    public int Count { get; private set; }

    public long Sum { get; private set; }

    public void OnNext(int value)
    {
        Count++;
        Sum += value;
    }

    public void OnCompleted() => throw new InvalidOperationException("The benchmarks do not complete their sequences.");

    public void OnError(Exception error) => ExceptionDispatchInfo.Throw(error);
}
