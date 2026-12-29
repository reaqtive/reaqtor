// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of creating a serializer for a type, which a process pays before it can use the type.
//
// Every invocation does the work again; none of them is a lookup in a cache of serializers:
//
//   - FastJsonSerializerFactory has no cache of serializers. Each call builds new expression trees for
//     the type and compiles them, once for strings and once for text readers or writers.
//   - System.Text.Json shares its metadata between JsonSerializerOptions instances that are equal, so
//     new options alone would be a cache hit. A new resolver makes the options unequal.
//   - Newtonsoft.Json keeps contracts in the contract resolver, and the default resolver is shared, so
//     this also uses a new resolver.
//
// "Create" is creation alone. Compiled expressions are not JIT-compiled until they are first called, and
// the other libraries also defer work, so "CreateAndUse" adds one use and is the fairer comparison.
//
// The libraries themselves are warm: they are already JIT-compiled, and process-wide reflection caches
// in System.Text.Json and Newtonsoft.Json still help them. To measure the first creation in a process,
// run with: --strategy ColdStart --launchCount 20 --warmupCount 0 --iterationCount 1 --invocationCount 1
// --unrollFactor 1
// The setup does not use any of the libraries, so that the first creation is cold for all of them.
//
// The large payload is left out, as its cost here would be that of the nested payload plus one type.
//

using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using BenchmarkDotNet.Attributes;

using Newtonsoft.Json.Serialization;

using Nuqleon.Json.Serialization;

using NewtonsoftSerializer = Newtonsoft.Json.JsonSerializer;
using SystemTextJson = System.Text.Json.JsonSerializer;

namespace Perf.Nuqleon.Json.Serialization;

[GenericTypeArguments(typeof(Person))]
[GenericTypeArguments(typeof(Order))]
public class CreationBenchmarks<T>
{
    private T _value;
    private string _json;

    [GlobalSetup]
    public void Setup()
    {
        _value = Payloads.Create<T>();
        _json = Payloads.CreateJson<T>();
    }

    /// <summary>
    /// Checks the JSON text here and not in the setup, which must not use a library before it is measured.
    /// </summary>
    [GlobalCleanup]
    public void Check()
    {
        var expected = SystemTextJson.Serialize(_value);

        if (_json != expected)
        {
            throw new InvalidOperationException($"The JSON text for '{typeof(T)}' is '{_json}', but the value is '{expected}'.");
        }
    }

    private static JsonSerializerOptions CreateOptions()
    {
        var options = new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

        //
        // Until the options are read-only, GetTypeInfo returns metadata that is not ready for use.
        //
        options.MakeReadOnly();

        return options;
    }

    //
    // System.Text.Json and Newtonsoft.Json use the same metadata in both directions, so their benchmarks
    // for creating a serializer and a deserializer are the same. Each category needs its own baseline.
    //

    [BenchmarkCategory("CreateSerializer"), Benchmark(Baseline = true)]
    public object SystemTextJson_CreateSerializer() => CreateOptions().GetTypeInfo(typeof(T));

    [BenchmarkCategory("CreateSerializer"), Benchmark]
    public object Nuqleon_CreateSerializer() => FastJsonSerializerFactory.CreateSerializer<T>(DefaultNameProvider.Instance, FastJsonConcurrencyMode.SingleThreaded);

    [BenchmarkCategory("CreateSerializer"), Benchmark]
    public object Newtonsoft_CreateSerializer() => new DefaultContractResolver().ResolveContract(typeof(T));

    [BenchmarkCategory("CreateDeserializer"), Benchmark(Baseline = true)]
    public object SystemTextJson_CreateDeserializer() => CreateOptions().GetTypeInfo(typeof(T));

    [BenchmarkCategory("CreateDeserializer"), Benchmark]
    public object Nuqleon_CreateDeserializer() => FastJsonSerializerFactory.CreateDeserializer<T>(DefaultNameResolver.Instance, FastJsonConcurrencyMode.SingleThreaded);

    [BenchmarkCategory("CreateDeserializer"), Benchmark]
    public object Newtonsoft_CreateDeserializer() => new DefaultContractResolver().ResolveContract(typeof(T));

    [BenchmarkCategory("CreateAndUseSerializer"), Benchmark(Baseline = true)]
    public string SystemTextJson_CreateAndSerialize() => SystemTextJson.Serialize(_value, CreateOptions());

    [BenchmarkCategory("CreateAndUseSerializer"), Benchmark]
    public string Nuqleon_CreateAndSerialize() => FastJsonSerializerFactory.CreateSerializer<T>(DefaultNameProvider.Instance, FastJsonConcurrencyMode.SingleThreaded).Serialize(_value);

    [BenchmarkCategory("CreateAndUseSerializer"), Benchmark]
    public string Newtonsoft_CreateAndSerialize()
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);

        new NewtonsoftSerializer { ContractResolver = new DefaultContractResolver() }.Serialize(writer, _value);

        return writer.ToString();
    }

    [BenchmarkCategory("CreateAndUseDeserializer"), Benchmark(Baseline = true)]
    public T SystemTextJson_CreateAndDeserialize() => SystemTextJson.Deserialize<T>(_json, CreateOptions());

    [BenchmarkCategory("CreateAndUseDeserializer"), Benchmark]
    public T Nuqleon_CreateAndDeserialize() => FastJsonSerializerFactory.CreateDeserializer<T>(DefaultNameResolver.Instance, FastJsonConcurrencyMode.SingleThreaded).Deserialize(_json);

    [BenchmarkCategory("CreateAndUseDeserializer"), Benchmark]
    public T Newtonsoft_CreateAndDeserialize()
    {
        using var reader = new Newtonsoft.Json.JsonTextReader(new StringReader(_json));

        return new NewtonsoftSerializer { ContractResolver = new DefaultContractResolver() }.Deserialize<T>(reader);
    }
}
