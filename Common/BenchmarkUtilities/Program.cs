// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace Perf;

/// <summary>
/// The entry point shared by every Perf.* project (linked in by Directory.Build.props). It passes the
/// command line to BenchmarkDotNet; run with <c>-- --help</c> to list the options.
/// </summary>
internal static class Program
{
    /// <returns>
    /// Zero if every selected benchmark ran, or one if any did not. BenchmarkDotNet itself only prints a
    /// message for a benchmark that does not build or that throws, so a script would not notice.
    /// </returns>
    public static int Main(string[] args)
    {
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, BenchmarkConfig.Create());

        return summaries.All(Succeeded) ? 0 : 1;
    }

    private static bool Succeeded(Summary summary) =>
        !summary.HasCriticalValidationErrors
        && summary.Reports.Length == summary.BenchmarksCases.Length
        && summary.Reports.All(report => report.Success);
}
