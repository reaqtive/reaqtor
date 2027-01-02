// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// Steady-state throughput of the data model serializers, with System.Text.Json as the baseline.
//
// Question: how do the binary and JSON serializers of the data model compare, by size of payload?
//
// This is the warm case. The setup has used every serializer with the payload, so the binary serializer
// has compiled its code for the type, and the JSON serializers have their metadata. FirstUseBenchmarks and
// ProcessFirstUseBenchmarks measure the cold cases.
//
// Every benchmark writes to or reads from a memory stream that is used again, because the data model
// serializers have only a stream API in common. The stream has grown to its final size in the setup, so its
// buffer is not part of the results.
//
// Each payload is a separate type argument, and so a separate results table:
//
//   - Person: small and flat;
//   - Order: nested objects and lists;
//   - OrderBatch: large, with many orders.
//

using BenchmarkDotNet.Attributes;

using Nuqleon.DataModel.Serialization.Binary;
using Nuqleon.DataModel.Serialization.Json;

using SystemTextJson = System.Text.Json.JsonSerializer;

namespace Perf.Nuqleon.DataModel;

[GenericTypeArguments(typeof(Person))]
[GenericTypeArguments(typeof(Order))]
[GenericTypeArguments(typeof(OrderBatch))]
public class SerializationBenchmarks<T>
{
    //
    // The payloads contain no expressions, so the binary serializer does not need an expression serializer.
    //
    private readonly DataTypeBinarySerializer _binarySerializer = new(expressionSerializer: null);
    private readonly DataSerializer _jsonSerializer = DataSerializer.Create();

    private readonly MemoryStream _output = new();

    private T _value;
    private MemoryStream _systemTextJsonInput;
    private MemoryStream _binaryInput;
    private MemoryStream _jsonInput;

    [GlobalSetup]
    public void Setup()
    {
        _value = Payloads.Create<T>();

        SystemTextJson_Serialize();
        _systemTextJsonInput = new MemoryStream(_output.ToArray());

        DataModelBinary_Serialize();
        _binaryInput = new MemoryStream(_output.ToArray());

        DataModelJson_Serialize();
        _jsonInput = new MemoryStream(_output.ToArray());

        //
        // The comparison is fair only if every serializer writes and reads all of the data. The inputs come
        // from the serialize benchmarks, so this checks both directions.
        //
        Check(nameof(SystemTextJson_Serialize), SystemTextJson_Deserialize());
        Check(nameof(DataModelBinary_Serialize), DataModelBinary_Deserialize());
        Check(nameof(DataModelJson_Serialize), DataModelJson_Deserialize());

        //
        // System.Text.Json ignores names that it does not know, so this fails unless the names are the same.
        //
        Check(nameof(DataModelJson_Serialize), SystemTextJson.Deserialize<T>(Rewind(_jsonInput)));
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _output.Dispose();
        _systemTextJsonInput.Dispose();
        _binaryInput.Dispose();
        _jsonInput.Dispose();
    }

    private void Check(string benchmark, T value)
    {
        if (SystemTextJson.Serialize(value) != SystemTextJson.Serialize(_value))
        {
            throw new InvalidOperationException($"{benchmark} and its counterpart did not preserve the payload of type '{typeof(T)}'.");
        }
    }

    private static MemoryStream Rewind(MemoryStream stream)
    {
        stream.Position = 0;

        return stream;
    }

    private MemoryStream ClearOutput()
    {
        _output.SetLength(0);

        return _output;
    }

    [BenchmarkCategory("Serialize"), Benchmark(Baseline = true)]
    public long SystemTextJson_Serialize()
    {
        SystemTextJson.Serialize(ClearOutput(), _value);

        return _output.Length;
    }

    [BenchmarkCategory("Serialize"), Benchmark]
    public long DataModelBinary_Serialize()
    {
        _binarySerializer.Serialize(ClearOutput(), _value);

        return _output.Length;
    }

    [BenchmarkCategory("Serialize"), Benchmark]
    public long DataModelJson_Serialize()
    {
        _jsonSerializer.Serialize(_value, ClearOutput());

        return _output.Length;
    }

    [BenchmarkCategory("Deserialize"), Benchmark(Baseline = true)]
    public T SystemTextJson_Deserialize() => SystemTextJson.Deserialize<T>(Rewind(_systemTextJsonInput));

    [BenchmarkCategory("Deserialize"), Benchmark]
    public T DataModelBinary_Deserialize() => _binarySerializer.Deserialize<T>(Rewind(_binaryInput));

    [BenchmarkCategory("Deserialize"), Benchmark]
    public T DataModelJson_Deserialize() => _jsonSerializer.Deserialize<T>(Rewind(_jsonInput));
}
