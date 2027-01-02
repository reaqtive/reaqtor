// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// Steady-state throughput of an existing serializer. The setup creates every serializer and uses it
// once, so the cost of creating one is not measured here: see CreationBenchmarks for that.
//
// Each payload is a separate type argument, and so a separate results table:
//
//   - Person: small and flat;
//   - Order: nested objects and lists;
//   - OrderBatch: large, with many orders.
//

using System.Globalization;

using BenchmarkDotNet.Attributes;

using Newtonsoft.Json;

using Nuqleon.Json.Serialization;

using NewtonsoftSerializer = Newtonsoft.Json.JsonSerializer;
using SystemTextJson = System.Text.Json.JsonSerializer;

namespace Perf.Nuqleon.Json.Serialization;

[GenericTypeArguments(typeof(Person))]
[GenericTypeArguments(typeof(Order))]
[GenericTypeArguments(typeof(OrderBatch))]
public class SerializationBenchmarks<T>
{
    private IFastJsonSerializer<T> _nuqleonSerializer;
    private IFastJsonDeserializer<T> _nuqleonDeserializer;
    private NewtonsoftSerializer _newtonsoftSerializer;
    private T _value;
    private string _json;

    [GlobalSetup]
    public void Setup()
    {
        _nuqleonSerializer = FastJsonSerializerFactory.CreateSerializer<T>(DefaultNameProvider.Instance, FastJsonConcurrencyMode.SingleThreaded);
        _nuqleonDeserializer = FastJsonSerializerFactory.CreateDeserializer<T>(DefaultNameResolver.Instance, FastJsonConcurrencyMode.SingleThreaded);
        _newtonsoftSerializer = NewtonsoftSerializer.CreateDefault();
        _value = Payloads.Create<T>();
        _json = SystemTextJson.Serialize(_value);

        //
        // The comparison is fair only if every serializer writes and reads all of the data.
        //
        CheckSerializer(nameof(SystemTextJson_Serialize), SystemTextJson_Serialize());
        CheckSerializer(nameof(Nuqleon_Serialize), Nuqleon_Serialize());
        CheckSerializer(nameof(Newtonsoft_JsonConvert_Serialize), Newtonsoft_JsonConvert_Serialize());
        CheckSerializer(nameof(Newtonsoft_JsonSerializer_Serialize), Newtonsoft_JsonSerializer_Serialize());

        Check(nameof(SystemTextJson_Deserialize), SystemTextJson_Deserialize());
        Check(nameof(Nuqleon_Deserialize), Nuqleon_Deserialize());
        Check(nameof(Newtonsoft_JsonConvert_Deserialize), Newtonsoft_JsonConvert_Deserialize());
        Check(nameof(Newtonsoft_JsonSerializer_Deserialize), Newtonsoft_JsonSerializer_Deserialize());
    }

    private void CheckSerializer(string benchmark, string json) => Check(benchmark, SystemTextJson.Deserialize<T>(json));

    private void Check(string benchmark, T value)
    {
        if (SystemTextJson.Serialize(value) != _json)
        {
            throw new InvalidOperationException($"{benchmark} did not preserve the payload of type '{typeof(T)}'.");
        }
    }

    [BenchmarkCategory("Serialize"), Benchmark(Baseline = true)]
    public string SystemTextJson_Serialize() => SystemTextJson.Serialize(_value);

    [BenchmarkCategory("Serialize"), Benchmark]
    public string Nuqleon_Serialize() => _nuqleonSerializer.Serialize(_value);

    [BenchmarkCategory("Serialize"), Benchmark]
    public string Newtonsoft_JsonConvert_Serialize() => JsonConvert.SerializeObject(_value);

    [BenchmarkCategory("Serialize"), Benchmark]
    public string Newtonsoft_JsonSerializer_Serialize()
    {
        using var writer = new StringWriter(CultureInfo.InvariantCulture);

        _newtonsoftSerializer.Serialize(writer, _value);

        return writer.ToString();
    }

    [BenchmarkCategory("Deserialize"), Benchmark(Baseline = true)]
    public T SystemTextJson_Deserialize() => SystemTextJson.Deserialize<T>(_json);

    [BenchmarkCategory("Deserialize"), Benchmark]
    public T Nuqleon_Deserialize() => _nuqleonDeserializer.Deserialize(_json);

    [BenchmarkCategory("Deserialize"), Benchmark]
    public T Newtonsoft_JsonConvert_Deserialize() => JsonConvert.DeserializeObject<T>(_json);

    [BenchmarkCategory("Deserialize"), Benchmark]
    public T Newtonsoft_JsonSerializer_Deserialize()
    {
        using var reader = new JsonTextReader(new StringReader(_json));

        return _newtonsoftSerializer.Deserialize<T>(reader);
    }
}
