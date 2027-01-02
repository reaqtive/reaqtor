// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Numerics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for values without a static type. Scalars are read as the .NET type that matches the JSON best. Objects
/// and arrays are read as <see cref="JsonObject"/> and <see cref="JsonArray"/>.
/// </summary>
/// <param name="parseDates">If true, a string that looks like a date with a time is read as a <see cref="DateTime"/>.</param>
internal sealed class ObjectConverter(bool parseDates) : JsonConverter<object>
{
    public override object Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.True:
                return true;

            case JsonTokenType.False:
                return false;

            case JsonTokenType.String:
                // NB: The shortest text with a date and a time has 19 characters. Text with only a date stays a string.
                var text = reader.GetString();
                return parseDates && text.Length >= 19 && text[10] == 'T' && reader.TryGetDateTime(out var date) ? date : text;

            case JsonTokenType.Number:
                if (reader.TryGetInt64(out var integer))
                {
                    return integer;
                }

                return NumberText.IsInteger(ref reader, out var number) ? BigInteger.Parse(number, CultureInfo.InvariantCulture) : reader.GetDouble();

            default:
                return JsonNode.Parse(ref reader);
        }
    }

    public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
    {
        var type = value.GetType();

        if (type == typeof(object))
        {
            writer.WriteStartObject();
            writer.WriteEndObject();
            return;
        }

        JsonSerializer.Serialize(writer, value, type, options);
    }
}
