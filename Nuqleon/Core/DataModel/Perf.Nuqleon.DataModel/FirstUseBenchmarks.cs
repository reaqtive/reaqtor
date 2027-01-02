// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The first use of a type with a serializer, in a process where the libraries themselves are warm.
//
// Question: what does the binary serializer pay to build and compile the code for a type, compared with
// the metadata that System.Text.Json builds?
//
// This is a cold case. Every invocation does the work again:
//
//   - DataTypeBinarySerializer keeps its compiled code in the instance, so each call uses a new instance.
//   - System.Text.Json shares its metadata between options that are equal. A new resolver makes the options
//     unequal, so nothing is shared, but its process-wide reflection caches still help it.
//
// The JSON serializer of the data model is not here. Its metadata is in a process-wide cache that cannot be
// cleared, so only the first use in a process is cold: see ProcessFirstUseBenchmarks.
//
// The large payload is left out, as its cost here would be that of the nested payload plus one type.
//

using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using BenchmarkDotNet.Attributes;

using Nuqleon.DataModel.Serialization.Binary;

using SystemTextJson = System.Text.Json.JsonSerializer;

namespace Perf.Nuqleon.DataModel;

[GenericTypeArguments(typeof(Person))]
[GenericTypeArguments(typeof(Order))]
public class FirstUseBenchmarks<T>
{
    private readonly MemoryStream _output = new();

    private T _value;
    private MemoryStream _systemTextJsonInput;
    private MemoryStream _binaryInput;

    [GlobalSetup]
    public void Setup()
    {
        _value = Payloads.Create<T>();

        SystemTextJson_FirstSerialize();
        _systemTextJsonInput = new MemoryStream(_output.ToArray());

        DataModelBinary_FirstSerialize();
        _binaryInput = new MemoryStream(_output.ToArray());

        Check(nameof(SystemTextJson_FirstSerialize), SystemTextJson_FirstDeserialize());
        Check(nameof(DataModelBinary_FirstSerialize), DataModelBinary_FirstDeserialize());
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _output.Dispose();
        _systemTextJsonInput.Dispose();
        _binaryInput.Dispose();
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

    private static JsonSerializerOptions CreateOptions() => new() { TypeInfoResolver = new DefaultJsonTypeInfoResolver() };

    private static DataTypeBinarySerializer CreateBinarySerializer() => new(expressionSerializer: null);

    [BenchmarkCategory("FirstSerialize"), Benchmark(Baseline = true)]
    public long SystemTextJson_FirstSerialize()
    {
        _output.SetLength(0);

        SystemTextJson.Serialize(_output, _value, CreateOptions());

        return _output.Length;
    }

    [BenchmarkCategory("FirstSerialize"), Benchmark]
    public long DataModelBinary_FirstSerialize()
    {
        _output.SetLength(0);

        CreateBinarySerializer().Serialize(_output, _value);

        return _output.Length;
    }

    [BenchmarkCategory("FirstDeserialize"), Benchmark(Baseline = true)]
    public T SystemTextJson_FirstDeserialize() => SystemTextJson.Deserialize<T>(Rewind(_systemTextJsonInput), CreateOptions());

    [BenchmarkCategory("FirstDeserialize"), Benchmark]
    public T DataModelBinary_FirstDeserialize() => CreateBinarySerializer().Deserialize<T>(Rewind(_binaryInput));
}
