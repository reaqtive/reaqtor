// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The first serialization in a process, with everything cold: the time includes loading and JIT-compiling
// the library as well as its work for the type.
//
// Question: what does a process pay before each serializer is ready? This is also the only way to measure
// the JSON serializer of the data model cold, as its metadata is in a process-wide cache.
//
// Each measurement is one invocation in a new process, so the class sets the job options itself, and they
// override the same options on the command line, including those of --job Dry.
//
// The setup does not call any serializer, because that would warm it. SerializationBenchmarks checks that
// the serializers preserve the same payloads. Deserialization is left out, as its input would have to come
// from the serializer.
//
// The memory columns are hidden: BenchmarkDotNet measures memory in an extra iteration of the same process,
// so they would show a warm serializer. The JSON report still has them; ignore them there.
//

using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Columns;
using BenchmarkDotNet.Engines;
using BenchmarkDotNet.Jobs;

using Nuqleon.DataModel.Serialization.Binary;
using Nuqleon.DataModel.Serialization.Json;

using SystemTextJson = System.Text.Json.JsonSerializer;

namespace Perf.Nuqleon.DataModel;

[GenericTypeArguments(typeof(Person))]
[GenericTypeArguments(typeof(Order))]
[FirstInvocationOnly]
[HideColumns(Column.Gen0, Column.Gen1, Column.Gen2, Column.Allocated, Column.AllocRatio)]
public class ProcessFirstUseBenchmarks<T>
{
    private readonly MemoryStream _output = new();

    private T _value;

    [GlobalSetup]
    public void Setup() => _value = Payloads.Create<T>();

    [GlobalCleanup]
    public void Cleanup() => _output.Dispose();

    [BenchmarkCategory("ProcessFirstSerialize"), Benchmark(Baseline = true)]
    public long SystemTextJson_ProcessFirstSerialize()
    {
        _output.SetLength(0);

        SystemTextJson.Serialize(_output, _value);

        return _output.Length;
    }

    [BenchmarkCategory("ProcessFirstSerialize"), Benchmark]
    public long DataModelBinary_ProcessFirstSerialize()
    {
        _output.SetLength(0);

        new DataTypeBinarySerializer(expressionSerializer: null).Serialize(_output, _value);

        return _output.Length;
    }

    [BenchmarkCategory("ProcessFirstSerialize"), Benchmark]
    public long DataModelJson_ProcessFirstSerialize()
    {
        _output.SetLength(0);

        DataSerializer.Create().Serialize(_value, _output);

        return _output.Length;
    }
}

/// <summary>
/// Changes the selected job to measure only the first invocation in each of several processes.
/// </summary>
[AttributeUsage(AttributeTargets.Class)]
internal sealed class FirstInvocationOnlyAttribute : JobMutatorConfigBaseAttribute
{
    private const int Processes = 10;

    public FirstInvocationOnlyAttribute()
        : base(Job.Default
            .WithStrategy(RunStrategy.ColdStart)
            .WithLaunchCount(Processes)
            .WithWarmupCount(0)
            .WithIterationCount(1)
            .WithInvocationCount(1)
            .WithUnrollFactor(1))
    {
    }
}
