// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Implementation of the data serializer on top of System.Text.Json.
/// </summary>
/// <remarks>
/// Query engine checkpoints contain the output of the data serializer, so the settings and converters used here
/// reproduce the text written by the implementation on top of Newtonsoft.Json, and read what it wrote.
/// </remarks>
internal sealed class SystemTextJsonSerializer
{
    /// <summary>
    /// The maximum nesting depth, for reading and writing. This is the limit of the Newtonsoft.Json implementation for
    /// reading, so anything that gets written can be read by both implementations.
    /// </summary>
    private const int MaxDepth = 64;

    // NB: These are shared because System.Text.Json shares its metadata cache between options that are equal, and it
    //     compares resolvers and converters by reference. This makes it cheap to create a serializer without converters.
    private static readonly DefaultJsonTypeInfoResolver s_resolver = new() { Modifiers = { new MappingContractModifier(includePrivate: false).Apply } };
    private static readonly DefaultJsonTypeInfoResolver s_includePrivateResolver = new() { Modifiers = { new MappingContractModifier(includePrivate: true).Apply } };

    private static readonly JsonConverter[] s_converters =
    [
        new ObjectConverter(),
        new DoubleConverter(),
        new SingleConverter(),
        new DecimalConverter(),
        new BigIntegerConverter(),
        new TimeOnlyConverter(),
        new TypeJsonConverterFactory(),
        new StringTypeConverterFactory(),
        new MultidimensionalArrayConverterFactory(),
        new ConstructedCollectionConverterFactory(),
        new RuntimeTypeConverterFactory(),
    ];

    private readonly JsonSerializerOptions _options;
    private readonly int _bufferSize;

    public SystemTextJsonSerializer(DataConverter[] converters, JsonConverter expressionConverter, bool includePrivate, int bufferSize)
    {
        _bufferSize = Math.Max(bufferSize, 128);

        _options = new JsonSerializerOptions
        {
            TypeInfoResolver = includePrivate ? s_includePrivateResolver : s_resolver,
            IncludeFields = true,
            PreferredObjectCreationHandling = JsonObjectCreationHandling.Populate,
            MaxDepth = MaxDepth,

            // NB: The output is not embedded in HTML, so there is no need for the additional escapes of the default encoder.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        };

        // NB: The first converter that supports a type wins.
        foreach (var converter in converters ?? [])
        {
            _options.Converters.Add(new DataConverterFactory(converter));
        }

        if (expressionConverter != null)
        {
            _options.Converters.Add(expressionConverter);
        }

        foreach (var converter in s_converters)
        {
            _options.Converters.Add(converter);
        }
    }

    public void Serialize<T>(T value, Stream stream)
    {
        // NB: This matches StreamWriter. Values in a checkpoint follow other data, so they have no byte order mark.
        if (!stream.CanSeek || stream.Position == 0)
        {
            stream.Write(Encoding.UTF8.Preamble);
        }

        if (typeof(T).IsValueType)
        {
            JsonSerializer.Serialize(stream, value, _options);
        }
        else
        {
            JsonSerializer.Serialize(stream, value, GetRuntimeType(value), _options);
        }
    }

    public void Serialize<T>(T value, TextWriter writer) => writer.Write(JsonSerializer.Serialize(value, GetRuntimeType(value), _options));

    public void Serialize<T>(T value, Utf8JsonWriter writer)
    {
        if (typeof(T).IsValueType)
        {
            JsonSerializer.Serialize(writer, value, _options);
        }
        else
        {
            JsonSerializer.Serialize(writer, value, GetRuntimeType(value), _options);
        }
    }

    public T Deserialize<T>(Stream stream)
    {
        var buffer = ArrayPool<byte>.Shared.Rent(_bufferSize);
        var length = 0;

        try
        {
            int read;

            while ((read = stream.Read(buffer, length, buffer.Length - length)) > 0)
            {
                length += read;

                if (length == buffer.Length)
                {
                    var larger = ArrayPool<byte>.Shared.Rent(checked(buffer.Length * 2));
                    buffer.AsSpan(0, length).CopyTo(larger);
                    Return(buffer, length);
                    buffer = larger;
                }
            }

            ReadOnlySpan<byte> json = buffer.AsSpan(0, length);

            if (json.StartsWith(Encoding.UTF8.Preamble))
            {
                json = json[Encoding.UTF8.Preamble.Length..];
            }

            return json.IndexOfAnyExcept(" \t\r\n"u8) < 0 ? GetValueForEmptyInput<T>() : JsonSerializer.Deserialize<T>(json, _options);
        }
        finally
        {
            Return(buffer, length);
        }

        static void Return(byte[] buffer, int length)
        {
            buffer.AsSpan(0, length).Clear();
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    public T Deserialize<T>(TextReader reader)
    {
        var json = reader.ReadToEnd();

        return string.IsNullOrWhiteSpace(json) ? GetValueForEmptyInput<T>() : JsonSerializer.Deserialize<T>(json, _options);
    }

    public T Deserialize<T>(ref Utf8JsonReader reader) => JsonSerializer.Deserialize<T>(ref reader, _options);

    public object Deserialize(ref Utf8JsonReader reader, Type type) => JsonSerializer.Deserialize(ref reader, type, _options);

    private static T GetValueForEmptyInput<T>() => default(T) is null ? default : throw new JsonException($"The input is empty, and type '{typeof(T)}' does not allow null.");

    // NB: System.Text.Json uses the declared type by default.
    private static Type GetRuntimeType<T>(T value) => value?.GetType() ?? typeof(object);
}
