// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Memory;
using System.Text.Encodings.Web;
using System.Text.Json;

using Nuqleon.DataModel.Serialization.Json;
using Nuqleon.Json.Interop.SystemTextJson;

using JsonExpression = Nuqleon.Json.Expressions.Expression;

namespace Reaqtor.QueryEngine;

/// <summary>
/// Converts between values of constants in expression trees, and the JSON object model used by Bonsai.
/// </summary>
internal static class JsonConstantSerializer
{
    /// <summary>
    /// The maximum capacity of the buffers that are kept for reuse.
    /// </summary>
    private const int MaxPooledCapacity = 64 * 1024;

    /// <summary>
    /// Pool of buffers. A value can contain expressions with constants, so one thread can use multiple buffers at once.
    /// </summary>
    private static readonly ObjectPool<JsonBuffer> s_pool = new(() => new JsonBuffer(), Environment.ProcessorCount * 2);

    /// <summary>
    /// Serializes the specified value.
    /// </summary>
    /// <param name="serializer">The serializer to use.</param>
    /// <param name="value">The value to serialize, using its runtime type.</param>
    /// <returns>JSON representation of the value.</returns>
    public static JsonExpression Serialize(JsonDataSerializer serializer, object value)
    {
        var buffer = s_pool.Allocate();

        try
        {
            serializer.SerializeTo(value, buffer.Writer);

            var reader = buffer.GetReader();

            return reader.ReadExpression();
        }
        finally
        {
            Free(buffer);
        }
    }

    /// <summary>
    /// Deserializes a value of the specified type.
    /// </summary>
    /// <param name="serializer">The serializer to use.</param>
    /// <param name="json">JSON representation of the value.</param>
    /// <param name="type">The type of the value.</param>
    /// <returns>The deserialized value.</returns>
    public static object Deserialize(JsonDataSerializer serializer, JsonExpression json, Type type)
    {
        var buffer = s_pool.Allocate();

        try
        {
            json.WriteTo(buffer.Writer);

            var reader = buffer.GetReader();

            return serializer.DeserializeFrom(ref reader, type);
        }
        finally
        {
            Free(buffer);
        }
    }

    private static void Free(JsonBuffer buffer)
    {
        if (buffer.TryReset())
        {
            s_pool.Free(buffer);
        }
    }

    private sealed class JsonBuffer
    {
        private readonly ArrayBufferWriter<byte> _bytes = new();

        // NB: The text is parsed again right away, so avoid escapes that are not required.
        public JsonBuffer() => Writer = new Utf8JsonWriter(_bytes, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping });

        public Utf8JsonWriter Writer { get; }

        public Utf8JsonReader GetReader()
        {
            Writer.Flush();

            return new Utf8JsonReader(_bytes.WrittenSpan);
        }

        public bool TryReset()
        {
            if (_bytes.Capacity > MaxPooledCapacity)
            {
                return false;
            }

            // NB: Resetting the writer first drops anything it did not flush because of an exception.
            Writer.Reset();
            _bytes.Clear();

            return true;
        }
    }
}
