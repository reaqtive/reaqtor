// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections;
using System.ComponentModel;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for types that System.Text.Json has no string representation for, but that have a <see cref="TypeConverter"/>
/// for conversion to a string, for example <see cref="System.Globalization.CultureInfo"/> and <see cref="Int128"/>.
/// </summary>
internal sealed class StringTypeConverterFactory : JsonConverterFactory
{
    private static readonly HashSet<Type> s_supported =
    [
        typeof(object),
        typeof(string),
        typeof(decimal),
        typeof(DateTime),
        typeof(DateTimeOffset),
        typeof(DateOnly),
        typeof(TimeOnly),
        typeof(TimeSpan),
        typeof(Guid),
        typeof(Uri),
        typeof(Version),
    ];

    public override bool CanConvert(Type typeToConvert)
    {
        if (typeToConvert.IsPrimitive || typeToConvert.IsEnum || typeToConvert.IsInterface || s_supported.Contains(typeToConvert) || Nullable.GetUnderlyingType(typeToConvert) != null || typeof(IEnumerable).IsAssignableFrom(typeToConvert))
        {
            return false;
        }

        var converter = TypeDescriptor.GetConverter(typeToConvert);

        return converter.GetType() != typeof(TypeConverter)
            && converter.GetType().FullName is not ("System.ComponentModel.ComponentConverter" or "System.ComponentModel.ReferenceConverter")
            && converter.CanConvertTo(typeof(string));
    }

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
        (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert), TypeDescriptor.GetConverter(typeToConvert));

    private sealed class Converter<T>(TypeConverter converter) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var text = reader.GetString();

            try
            {
                return (T)converter.ConvertFromInvariantString(text);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or NotSupportedException)
            {
                throw new JsonException($"The text could not be converted to type '{typeof(T)}'.", ex);
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(converter.ConvertToInvariantString(value));
    }
}
