// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Linq.Expressions;
using System.Text.Json;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Serializer to JSON.
/// </summary>
public sealed class JsonDataSerializer : DataSerializer
{
    /// <summary>
    /// Default cache buffer size.
    /// </summary>
    private const int DEFAULT_CACHE_BUFFER_SIZE = 1024;

    /// <summary>
    /// The underlying JSON serializer.
    /// </summary>
    private readonly SystemTextJsonSerializer _systemTextJson;

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDataSerializer" /> class without support for expression serialization.
    /// </summary>
    public JsonDataSerializer()
        : this(DEFAULT_CACHE_BUFFER_SIZE)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDataSerializer" /> class without support for expression serialization.
    /// </summary>
    /// <param name="cacheBufferSize">Size of the cache buffer.</param>
    public JsonDataSerializer(int cacheBufferSize)
    {
        _systemTextJson = new SystemTextJsonSerializer(converters: null, expressionConverter: null, includePrivate: false, cacheBufferSize);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDataSerializer" /> class with support for expression serialization.
    /// </summary>
    /// <param name="expressionSerializer">Serialization callback for expressions.</param>
    /// <param name="includePrivate">If true, private members are included in serialization.</param>
    /// <param name="converters">Custom converters to use during serialization and deserialization.</param>
    public JsonDataSerializer(
        IExpressionSerializer expressionSerializer,
        bool includePrivate,
        params DataConverter[] converters)
        : this(expressionSerializer, DEFAULT_CACHE_BUFFER_SIZE, includePrivate, converters)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDataSerializer" /> class with support for expression serialization.
    /// </summary>
    /// <param name="serializeExpression">Serialization callback for expressions.</param>
    /// <param name="deserializeExpression">Deserialization callback for expressions.</param>
    /// <param name="includePrivate">If true, private members are included in serialization.</param>
    /// <param name="converters">Custom converters to use during serialization and deserialization.</param>
    public JsonDataSerializer(
        Func<Expression, string> serializeExpression,
        Func<string, Expression> deserializeExpression,
        bool includePrivate,
        params DataConverter[] converters)
        : this(serializeExpression, deserializeExpression, DEFAULT_CACHE_BUFFER_SIZE, includePrivate, converters)
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDataSerializer" /> class with support for expression serialization.
    /// </summary>
    /// <param name="expressionSerializer">Serialization callback for expressions.</param>
    /// <param name="cacheBufferSize">Size of the cache buffer.</param>
    /// <param name="includePrivate">If true, private members are included in serialization.</param>
    /// <param name="converters">Custom converters to use during serialization and deserialization.</param>
    public JsonDataSerializer(
        IExpressionSerializer expressionSerializer,
        int cacheBufferSize,
        bool includePrivate,
        params DataConverter[] converters)
    {
        ArgumentNullException.ThrowIfNull(expressionSerializer);

        _systemTextJson = new SystemTextJsonSerializer(converters, new ExpressionConverterFactory(expressionSerializer), includePrivate, cacheBufferSize);
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="JsonDataSerializer" /> class with support for expression serialization.
    /// </summary>
    /// <param name="serializeExpression">Serialization callback for expressions.</param>
    /// <param name="deserializeExpression">Deserialization callback for expressions.</param>
    /// <param name="cacheBufferSize">Size of the cache buffer.</param>
    /// <param name="includePrivate">If true, private members are included in serialization.</param>
    /// <param name="converters">Custom converters to use during serialization and deserialization.</param>
    public JsonDataSerializer(
        Func<Expression, string> serializeExpression,
        Func<string, Expression> deserializeExpression,
        int cacheBufferSize,
        bool includePrivate,
        params DataConverter[] converters)
    {
        ArgumentNullException.ThrowIfNull(serializeExpression);
        ArgumentNullException.ThrowIfNull(deserializeExpression);

        _systemTextJson = new SystemTextJsonSerializer(converters, new ExpressionConverterFactory(serializeExpression, deserializeExpression), includePrivate, cacheBufferSize);
    }

    /// <summary>
    /// Serializes the specified value.
    /// </summary>
    /// <typeparam name="T">Type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="writer">The text writer to write to.</param>
    /// <exception cref="ArgumentNullException">The text writer is not allowed to be null.</exception>
    /// <exception cref="DataSerializerException">The object cannot be serialized. Please check the inner exception.</exception>
    public void SerializeTo<T>(T value, TextWriter writer)
    {
        // COMPAT: Users of DataSerializer tend to use reflection to discover the Serialize<T>
        //         method on the runtime type of a serializer, for late bound calls. To avoid
        //         breaking these with ambiguous matches during a call to GetMethod, we use a
        //         suffix in the method name.

        ArgumentNullException.ThrowIfNull(writer);

        try
        {
            // NB: This has always closed the writer.
            using (writer)
            {
                _systemTextJson.Serialize(value, writer);
            }
        }
        catch (Exception ex) when (IsJsonException(ex))
        {
            throw SerializeError(ex);
        }
    }

    /// <summary>
    /// Serializes the specified value.
    /// </summary>
    /// <typeparam name="T">Type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="writer">The JSON writer to write to.</param>
    /// <exception cref="ArgumentNullException">The JSON writer is not allowed to be null.</exception>
    /// <exception cref="DataSerializerException">The object cannot be serialized. Please check the inner exception.</exception>
    /// <remarks>
    /// The options of the writer determine how strings are escaped, except in expressions. These are written exactly as
    /// the expression serializer returned them, including any white space.
    /// </remarks>
    public void SerializeTo<T>(T value, Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(writer);

        try
        {
            _systemTextJson.Serialize(value, writer);
        }
        catch (Exception ex) when (IsJsonException(ex))
        {
            throw SerializeError(ex);
        }
    }

    /// <summary>
    /// Deserializes one value from the specified reader.
    /// </summary>
    /// <typeparam name="T">Type of the serialized object.</typeparam>
    /// <param name="reader">The JSON reader to read from. After the call, it is positioned on the last token of the value.</param>
    /// <returns>
    /// A deserialized object.
    /// </returns>
    /// <exception cref="DataSerializerException">The object cannot be deserialized. Please check the inner exception.</exception>
    /// <remarks>
    /// The options of the reader determine whether comments are allowed.
    /// Values without a static type, such as members declared as <see cref="object"/>, keep strings that look like dates
    /// as strings. The overloads that read from a stream or a text reader turn these into <see cref="DateTime"/> values.
    /// </remarks>
    public T DeserializeFrom<T>(ref Utf8JsonReader reader)
    {
        try
        {
            return _systemTextJson.Deserialize<T>(ref reader);
        }
        catch (Exception ex) when (IsJsonException(ex))
        {
            throw DeserializeError(ex);
        }
    }

    /// <summary>
    /// Deserializes one value from the specified reader.
    /// </summary>
    /// <param name="reader">The JSON reader to read from. After the call, it is positioned on the last token of the value.</param>
    /// <param name="type">Type of the serialized object.</param>
    /// <returns>
    /// A deserialized object.
    /// </returns>
    /// <exception cref="ArgumentNullException">The type is not allowed to be null.</exception>
    /// <exception cref="DataSerializerException">The object cannot be deserialized. Please check the inner exception.</exception>
    /// <remarks>
    /// The options of the reader determine whether comments are allowed.
    /// Values without a static type, such as members declared as <see cref="object"/>, keep strings that look like dates
    /// as strings. The overloads that read from a stream or a text reader turn these into <see cref="DateTime"/> values.
    /// </remarks>
    public object DeserializeFrom(ref Utf8JsonReader reader, Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        try
        {
            return _systemTextJson.Deserialize(ref reader, type);
        }
        catch (Exception ex) when (IsJsonException(ex))
        {
            throw DeserializeError(ex);
        }
    }

    /// <summary>
    /// Deserializes the serialized stream.
    /// </summary>
    /// <typeparam name="T">Type of the serialized object.</typeparam>
    /// <param name="reader">The text reader to read from.</param>
    /// <returns>
    /// A deserialized object.
    /// </returns>
    /// <exception cref="ArgumentNullException">The text reader is not allowed to be null.</exception>
    /// <exception cref="DataSerializerException">The object cannot be deserialized. Please check the inner exception.</exception>
    public T DeserializeFrom<T>(TextReader reader)
    {
        // COMPAT: Users of DataSerializer tend to use reflection to discover the Deserialize<T>
        //         method on the runtime type of a serializer, for late bound calls. To avoid
        //         breaking these with ambiguous matches during a call to GetMethod, we use a
        //         suffix in the method name.

        ArgumentNullException.ThrowIfNull(reader);

        try
        {
            // NB: This has always closed the reader.
            using (reader)
            {
                return _systemTextJson.Deserialize<T>(reader);
            }
        }
        catch (Exception ex) when (IsJsonException(ex))
        {
            throw DeserializeError(ex);
        }
    }

    /// <summary>
    /// Serializes the specified value.
    /// </summary>
    /// <typeparam name="T">Type of the value.</typeparam>
    /// <param name="value">The value.</param>
    /// <param name="serialized">The serialized object.</param>
    protected override void SerializeCore<T>(T value, Stream serialized)
    {
        Debug.Assert(serialized != null, "Stream is not allowed to be null.");

        _systemTextJson.Serialize(value, serialized);
    }

    /// <summary>
    /// Deserializes the serialized stream.
    /// </summary>
    /// <typeparam name="T">Type of the serialized object.</typeparam>
    /// <param name="serialized">The serialized object.</param>
    /// <returns>
    /// A deserialized object.
    /// </returns>
    protected override T DeserializeCore<T>(Stream serialized)
    {
        Debug.Assert(serialized != null, "Stream is not allowed to be null.");

        return _systemTextJson.Deserialize<T>(serialized);
    }
}
