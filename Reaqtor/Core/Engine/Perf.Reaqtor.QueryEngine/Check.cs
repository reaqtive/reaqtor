// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace Perf.Reaqtor.QueryEngine;

/// <summary>
/// Used in setup, to stop a benchmark that does not do the work that it claims to.
/// </summary>
internal static class Check
{
    public static void Equal<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
        {
            throw new InvalidOperationException($"Unexpected {what}: expected {expected}, but was {actual}.");
        }
    }
}
