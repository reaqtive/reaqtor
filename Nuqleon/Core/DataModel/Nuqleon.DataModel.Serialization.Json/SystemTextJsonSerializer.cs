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

    /// <summary>
    /// The maximum size of the buffer for reading a stream at once. Longer streams are read incrementally.
    /// </summary>
    private const int MaxBufferSize = 64 * 1024;

    // NB: These are shared because System.Text.Json shares its metadata cache between options that are equal, and it
    //     compares resolvers and converters by reference. This makes it cheap to create a serializer without converters.
    private static readonly DefaultJsonTypeInfoResolver s_resolver = new() { Modifiers = { new MappingContractModifier(includePrivate: false).Apply } };
    private static readonly DefaultJsonTypeInfoResolver s_includePrivateResolver = new() { Modifiers = { new MappingContractModifier(includePrivate: true).Apply } };

    private static readonly ObjectConverter s_objectConverter = new(parseDates: true);
    private static readonly ObjectConverter s_objectConverterWithoutDates = new(parseDates: false);

    private static readonly JsonConverter[] s_converters =
    [
        s_objectConverter,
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
    private JsonSerializerOptions _optionsWithoutDates;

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

    /// <summary>
    /// Gets the options for reading untyped values without turning strings that look like dates into dates.
    /// </summary>
    /// <remarks>
    /// These are created on first use, because not every serializer needs them. Threads that do this at the same time
    /// create options that are equal, so it does not matter which ones are kept.
    /// </remarks>
    private JsonSerializerOptions OptionsWithoutDates
    {
        get
        {
            return _optionsWithoutDates ?? Create();

            JsonSerializerOptions Create()
            {
                var options = new JsonSerializerOptions(_options);

                options.Converters[options.Converters.IndexOf(s_objectConverter)] = s_objectConverterWithoutDates;

                return _optionsWithoutDates = options;
            }
        }
    }

    /// <summary>
    /// Checks whether the specified options, which belong to a serializer of this type, include private members.
    /// </summary>
    public static bool IncludesPrivate(JsonSerializerOptions options) => options.TypeInfoResolver == s_includePrivateResolver;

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
        // NB: The additional byte is for detecting the end of the stream.
        var bufferSize = stream.CanSeek && stream.Length - stream.Position is var remaining and >= 0 and < MaxBufferSize ? (int)remaining + 1 : _bufferSize;
        var buffer = ArrayPool<byte>.Shared.Rent(bufferSize);

        try
        {
            var length = Fill(buffer);
            var isComplete = length < buffer.Length;

            ReadOnlyMemory<byte> json = buffer.AsMemory(0, length);

            if (json.Span.StartsWith(Encoding.UTF8.Preamble))
            {
                json = json[Encoding.UTF8.Preamble.Length..];
            }

            while (json.Span.IndexOfAnyExcept(" \t\r\n"u8) < 0)
            {
                if (isComplete)
                {
                    return GetValueForEmptyInput<T>();
                }

                length = Fill(buffer);
                isComplete = length < buffer.Length;
                json = buffer.AsMemory(0, length);
            }

            if (isComplete)
            {
                return JsonSerializer.Deserialize<T>(json.Span, _options);
            }

            // NB: Most types are created while reading, so the whole text does not have to be in memory.
            using var prefixedStream = new PrefixedStream(json, stream);

            return JsonSerializer.Deserialize<T>(prefixedStream, _options);
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer, clearArray: true);
        }

        int Fill(byte[] buffer)
        {
            var length = 0;
            int read;

            while (length < buffer.Length && (read = stream.Read(buffer, length, buffer.Length - length)) > 0)
            {
                length += read;
            }

            return length;
        }
    }

    public T Deserialize<T>(TextReader reader)
    {
        var json = reader.ReadToEnd();

        return string.IsNullOrWhiteSpace(json) ? GetValueForEmptyInput<T>() : JsonSerializer.Deserialize<T>(json, _options);
    }

    // NB: These methods are for constants in expressions, which restore a string as a string.
    public T Deserialize<T>(ref Utf8JsonReader reader) => JsonSerializer.Deserialize<T>(ref reader, OptionsWithoutDates);

    public object Deserialize(ref Utf8JsonReader reader, Type type) => JsonSerializer.Deserialize(ref reader, type, OptionsWithoutDates);

    private static T GetValueForEmptyInput<T>() => default(T) is null ? default : throw new JsonException($"The input is empty, and type '{typeof(T)}' does not allow null.");

    // NB: System.Text.Json uses the declared type by default.
    private static Type GetRuntimeType<T>(T value) => value?.GetType() ?? typeof(object);

    /// <summary>
    /// Stream that returns bytes that were read from a stream before, followed by the rest of that stream. Disposing it
    /// does not dispose that stream.
    /// </summary>
    private sealed class PrefixedStream(ReadOnlyMemory<byte> prefix, Stream stream) : Stream
    {
        private ReadOnlyMemory<byte> _prefix = prefix;

        public override bool CanRead => true;

        public override bool CanSeek => false;

        public override bool CanWrite => false;

        public override long Length => throw new NotSupportedException();

        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

        public override int Read(Span<byte> buffer)
        {
            if (_prefix.IsEmpty)
            {
                return stream.Read(buffer);
            }

            var count = Math.Min(buffer.Length, _prefix.Length);

            _prefix.Span[..count].CopyTo(buffer);
            _prefix = _prefix[count..];

            return count;
        }

        public override void Flush() => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();

        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }
}
