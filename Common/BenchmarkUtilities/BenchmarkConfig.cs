// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Configs;
using BenchmarkDotNet.Diagnosers;
using BenchmarkDotNet.Exporters;
using BenchmarkDotNet.Exporters.Json;
using BenchmarkDotNet.Jobs;

namespace Perf;

/// <summary>
/// The configuration shared by every Perf.* project (linked in by Directory.Build.props).
/// </summary>
/// <remarks>
/// BenchmarkDotNet merges command-line options into this configuration, so it holds only what every
/// run needs:
/// <list type="bullet">
///   <item>There is no job here, only a mutator, which changes the job that the command line or the
///   benchmark class selects. A job would run in addition to that one.</item>
///   <item>Disassembly is opt-in, using <c>--disasm</c> and <c>--disasmDepth</c>, because it is slow
///   and makes the reports large.</item>
/// </list>
/// Benchmarks are grouped by category, so a class can have one baseline in each category.
/// </remarks>
internal static class BenchmarkConfig
{
    /// <summary>
    /// The time allowed to build the project that BenchmarkDotNet generates. That build compiles every
    /// referenced project again, without the shared compiler, so the default of two minutes is too short
    /// even for a project with a few references. The <c>--buildTimeout</c> option can make it longer,
    /// but not shorter.
    /// </summary>
    private static readonly TimeSpan s_buildTimeout = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Turns the analyzers off in the generated build. They have already run in the normal build, and
    /// they do not change the compiled code.
    /// </summary>
    private static readonly Job s_withoutAnalyzers = new Job().WithArguments([new MsBuildArgument("/p:RunAnalyzers=false")]).AsMutator();

    public static IConfig Create() =>
        ManualConfig.CreateEmpty()
            .AddLogger([.. DefaultConfig.Instance.GetLoggers()])
            .AddAnalyser([.. DefaultConfig.Instance.GetAnalysers()])
            .AddValidator([.. DefaultConfig.Instance.GetValidators()])
            .AddColumnProvider(DefaultColumnProviders.Instance)
            .AddColumn(CategoriesColumn.Default)
            .AddLogicalGroupRules(BenchmarkLogicalGroupRule.ByCategory)
            .AddDiagnoser(MemoryDiagnoser.Default)
            .AddExporter(MarkdownExporter.GitHub, JsonExporter.Full)
            .AddJob(s_withoutAnalyzers)
            .WithBuildTimeout(s_buildTimeout);
}
