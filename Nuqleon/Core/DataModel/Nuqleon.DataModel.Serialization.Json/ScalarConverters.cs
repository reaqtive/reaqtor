// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for <see cref="double"/>.
/// </summary>
internal sealed class DoubleConverter : JsonConverter<double>
{
    public override double Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? NumberText.ReadNonFinite<double>(ref reader) : reader.GetDouble();

    public override void Write(Utf8JsonWriter writer, double value, JsonSerializerOptions options)
    {
        if (double.IsFinite(value))
        {
            NumberText.Write(writer, value);
        }
        else
        {
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>
/// Converter for <see cref="float"/>.
/// </summary>
internal sealed class SingleConverter : JsonConverter<float>
{
    public override float Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.String ? NumberText.ReadNonFinite<float>(ref reader) : reader.GetSingle();

    public override void Write(Utf8JsonWriter writer, float value, JsonSerializerOptions options)
    {
        if (float.IsFinite(value))
        {
            NumberText.Write(writer, value);
        }
        else
        {
            writer.WriteStringValue(value.ToString(CultureInfo.InvariantCulture));
        }
    }
}

/// <summary>
/// Converter for <see cref="decimal"/>.
/// </summary>
internal sealed class DecimalConverter : JsonConverter<decimal>
{
    public override decimal Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.GetDecimal();

    public override void Write(Utf8JsonWriter writer, decimal value, JsonSerializerOptions options) => NumberText.Write(writer, value);
}

/// <summary>
/// Converter for <see cref="BigInteger"/>, which System.Text.Json does not support.
/// </summary>
internal sealed class BigIntegerConverter : JsonConverter<BigInteger>
{
    public override BigInteger Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        reader.TokenType == JsonTokenType.Number && NumberText.IsInteger(ref reader, out var text)
            ? BigInteger.Parse(text, CultureInfo.InvariantCulture)
            : throw new JsonException("Expected an integer.");

    public override void Write(Utf8JsonWriter writer, BigInteger value, JsonSerializerOptions options) => writer.WriteRawValue(value.ToString(CultureInfo.InvariantCulture), skipInputValidation: true);
}

/// <summary>
/// Converter for <see cref="TimeOnly"/>, which omits trailing zeros.
/// </summary>
internal sealed class TimeOnlyConverter : JsonConverter<TimeOnly>
{
    public override TimeOnly Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
        TimeOnly.TryParse(reader.GetString(), CultureInfo.InvariantCulture, out var value) ? value : throw new JsonException("Expected a time.");

    public override void Write(Utf8JsonWriter writer, TimeOnly value, JsonSerializerOptions options) => writer.WriteStringValue(value.ToString("HH:mm:ss.FFFFFFF", CultureInfo.InvariantCulture));
}

/// <summary>
/// Helpers for the text of numbers.
/// </summary>
internal static class NumberText
{
    /// <summary>
    /// Writes a number that is not an integer type. The text always has a decimal point or an exponent, so a value
    /// without a static type is read as a floating point number again.
    /// </summary>
    public static void Write<T>(Utf8JsonWriter writer, T value)
        where T : IUtf8SpanFormattable
    {
        Span<byte> buffer = stackalloc byte[64];

        _ = value.TryFormat(buffer, out var length, format: default, CultureInfo.InvariantCulture);

        if (buffer[..length].IndexOfAny((byte)'.', (byte)'E') < 0)
        {
            buffer[length++] = (byte)'.';
            buffer[length++] = (byte)'0';
        }

        writer.WriteRawValue(buffer[..length], skipInputValidation: true);
    }

    /// <summary>
    /// Reads the text of a floating point number that JSON has no number for.
    /// </summary>
    public static T ReadNonFinite<T>(ref Utf8JsonReader reader)
        where T : IFloatingPointIeee754<T> =>
        reader.GetString() switch
        {
            "NaN" => T.NaN,
            "Infinity" => T.PositiveInfinity,
            "-Infinity" => T.NegativeInfinity,
            _ => throw new JsonException("Expected a number."),
        };

    /// <summary>
    /// Checks whether the current number has no decimal point and no exponent, and gets its text.
    /// </summary>
    public static bool IsInteger(ref Utf8JsonReader reader, out string text)
    {
        text = Encoding.UTF8.GetString(reader.HasValueSequence ? reader.ValueSequence.ToArray() : reader.ValueSpan);

        return text.AsSpan().IndexOfAny('.', 'e', 'E') < 0;
    }
}
