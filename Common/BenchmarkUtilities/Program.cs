// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using BenchmarkDotNet.Configs;
using BenchmarkDotNet.ConsoleArguments;
using BenchmarkDotNet.ConsoleArguments.ListBenchmarks;
using BenchmarkDotNet.Loggers;
using BenchmarkDotNet.Reports;
using BenchmarkDotNet.Running;

namespace Perf;

/// <summary>
/// The entry point shared by every Perf.* project (linked in by Directory.Build.props). It passes the
/// command line to BenchmarkDotNet; run with <c>-- --help</c> to list the options.
/// </summary>
internal static class Program
{
    /// <summary>
    /// The options that print something and do not run any benchmarks, but that BenchmarkDotNet's parser
    /// reports in the same way as an error.
    /// </summary>
    private static readonly string[] s_helpOptions = ["--help", "--version"];

    /// <returns>
    /// Zero if every selected benchmark ran, or if the command line only asks for information, such as a list
    /// of the benchmarks. One if any benchmark did not run, if there were none, as when a filter matches
    /// nothing, or if the command line is not valid. BenchmarkDotNet itself only prints a message in these
    /// cases, so a script would not notice.
    /// </returns>
    public static int Main(string[] args)
    {
        var config = BenchmarkConfig.Create();
        var summaries = BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args, config).ToArray();

        var succeeded = summaries.Length > 0 ? summaries.All(Succeeded) : IsInformationRequest(args, config);

        return succeeded ? 0 : 1;
    }

    /// <summary>
    /// Parses the command line again, because there are no summaries after a request for information, and none
    /// after an error either. BenchmarkDotNet has already printed any errors.
    /// </summary>
    private static bool IsInformationRequest(string[] args, IConfig config)
    {
        if (args.Any(arg => s_helpOptions.Contains(arg.Split('=')[0], StringComparer.OrdinalIgnoreCase)))
        {
            return true;
        }

        var (isSuccess, _, options) = ConfigParser.Parse(args, NullLogger.Instance, config);

        return isSuccess && (options.PrintInformation || options.ListBenchmarkCaseMode != ListBenchmarkCaseMode.Disabled);
    }

    private static bool Succeeded(Summary summary) =>
        !summary.HasCriticalValidationErrors
        && summary.Reports.Length == summary.BenchmarksCases.Length
        && summary.Reports.All(report => report.Success);
}
