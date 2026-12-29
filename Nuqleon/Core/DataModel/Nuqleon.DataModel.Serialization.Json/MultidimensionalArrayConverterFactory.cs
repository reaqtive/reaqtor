// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for arrays with more than one dimension, which are written as nested arrays.
/// </summary>
internal sealed class MultidimensionalArrayConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => typeToConvert.IsArray && typeToConvert.GetArrayRank() > 1;

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert), typeToConvert.GetElementType(), typeToConvert.GetArrayRank());

    private sealed class Converter<T>(Type elementType, int rank) : JsonConverter<T>
        where T : class
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var elements = new List<object>();
            var lengths = new int?[rank];

            ReadDimension(ref reader, dimension: 0, elements, lengths, options);

            var array = Array.CreateInstance(elementType, [.. lengths.Select(length => length ?? 0)]);

            var indices = new int[rank];

            foreach (var element in elements)
            {
                array.SetValue(element, indices);

                for (var i = rank - 1; i >= 0 && ++indices[i] == lengths[i]; i--)
                {
                    indices[i] = 0;
                }
            }

            return (T)(object)array;
        }

        private void ReadDimension(ref Utf8JsonReader reader, int dimension, List<object> elements, int?[] lengths, JsonSerializerOptions options)
        {
            if (reader.TokenType != JsonTokenType.StartArray)
            {
                throw new JsonException($"Expected {rank} levels of nested arrays.");
            }

            var length = 0;

            while (reader.Read() && reader.TokenType != JsonTokenType.EndArray)
            {
                if (dimension == rank - 1)
                {
                    elements.Add(JsonSerializer.Deserialize(ref reader, elementType, options));
                }
                else
                {
                    ReadDimension(ref reader, dimension + 1, elements, lengths, options);
                }

                length++;
            }

            if ((lengths[dimension] ??= length) != length)
            {
                throw new JsonException("Nested arrays for the same dimension have to have the same length.");
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => WriteDimension(writer, (Array)(object)value, new int[rank], dimension: 0, options);

        private void WriteDimension(Utf8JsonWriter writer, Array array, int[] indices, int dimension, JsonSerializerOptions options)
        {
            writer.WriteStartArray();

            for (var i = array.GetLowerBound(dimension); i <= array.GetUpperBound(dimension); i++)
            {
                indices[dimension] = i;

                if (dimension == rank - 1)
                {
                    JsonSerializer.Serialize(writer, array.GetValue(indices), elementType, options);
                }
                else
                {
                    WriteDimension(writer, array, indices, dimension + 1, options);
                }
            }

            writer.WriteEndArray();
        }
    }
}
