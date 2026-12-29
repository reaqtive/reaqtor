// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Makes a <see cref="DataConverter"/> available to System.Text.Json.
/// </summary>
internal sealed class DataConverterFactory(DataConverter dataConverter) : JsonConverterFactory
{
    // NB: System.Text.Json calls this once per type.
    public override bool CanConvert(Type typeToConvert) => dataConverter.TryCanConvert(typeToConvert, out _);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        _ = dataConverter.TryCanConvert(typeToConvert, out var targetType);

        return (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert), dataConverter, targetType);
    }

    private sealed class Converter<T>(DataConverter dataConverter, Type targetType) : JsonConverter<T>
    {
        public override bool HandleNull => true;

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var value = JsonSerializer.Deserialize(ref reader, targetType, options);

            return (T)dataConverter.ConvertFrom(value, targetType, typeof(T));
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            var type = value.GetType();
            var target = targetType;

            if (type != typeof(T) && !dataConverter.TryCanConvert(type, out target))
            {
                JsonSerializer.Serialize(writer, value, type, options);
                return;
            }

            var converted = dataConverter.ConvertTo(value, type, target);

            JsonSerializer.Serialize(writer, converted, converted?.GetType() ?? typeof(object), options);
        }
    }
}
