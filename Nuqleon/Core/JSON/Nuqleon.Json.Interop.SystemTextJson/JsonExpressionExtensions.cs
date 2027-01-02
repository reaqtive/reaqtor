// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

using Nuqleon.Json.Expressions;

namespace Nuqleon.Json.Interop.SystemTextJson;

/// <summary>
/// Provides methods to convert between System.Text.Json readers and writers and <see cref="Expression"/> objects.
/// </summary>
public static class JsonExpressionExtensions
{
    /// <summary>
    /// Reads one JSON value from the specified <paramref name="reader"/>.
    /// </summary>
    /// <param name="reader">The reader to read from. If no token has been read yet, the first one is read. After this method returns, the reader is positioned on the last token of the value.</param>
    /// <returns>An expression representing the JSON value.</returns>
    /// <remarks>The text of numbers is retained. If an object has multiple members with the same name, the last one is used.</remarks>
    /// <exception cref="JsonException">The JSON is invalid, incomplete, or exceeds the maximum depth of the reader, or the reader is not positioned on a value.</exception>
    public static Expression ReadExpression(this ref Utf8JsonReader reader)
    {
        if (reader.TokenType is JsonTokenType.None or JsonTokenType.Comment)
        {
            Advance(ref reader);
        }

        return ReadCore(ref reader);
    }

    /// <summary>
    /// Writes the JSON value represented by the specified <paramref name="expression"/> to the specified <paramref name="writer"/>.
    /// </summary>
    /// <param name="expression">The expression to write.</param>
    /// <param name="writer">The writer to write to.</param>
    /// <remarks>The text of numbers is retained. Strings are escaped by the encoder of the writer.</remarks>
    /// <exception cref="ArgumentNullException"><paramref name="expression"/> or <paramref name="writer"/> is <c>null</c>.</exception>
    /// <exception cref="JsonException">The expression contains a number whose text is not a valid JSON number.</exception>
    public static void WriteTo(this Expression expression, Utf8JsonWriter writer)
    {
        ArgumentNullException.ThrowIfNull(expression);
        ArgumentNullException.ThrowIfNull(writer);

        WriteCore(expression, writer);
    }

    private static Expression ReadCore(ref Utf8JsonReader reader)
    {
        return reader.TokenType switch
        {
            JsonTokenType.StartObject => ReadObject(ref reader),
            JsonTokenType.StartArray => ReadArray(ref reader),
            JsonTokenType.String => Expression.String(reader.GetString()),
            JsonTokenType.Number => Expression.Number(ReadNumber(ref reader)),
            JsonTokenType.True => Expression.Boolean(true),
            JsonTokenType.False => Expression.Boolean(false),
            JsonTokenType.Null => Expression.Null(),
            _ => throw new JsonException(string.Format(CultureInfo.InvariantCulture, "Expected the start of a JSON value, but found token '{0}'.", reader.TokenType)),
        };
    }

    private static ObjectExpression ReadObject(ref Utf8JsonReader reader)
    {
        // NB: The depth of the JSON is limited by the reader, but the caller can set that limit to any value.
        RuntimeHelpers.EnsureSufficientExecutionStack();

        var members = new Dictionary<string, Expression>();

        Advance(ref reader);

        while (reader.TokenType != JsonTokenType.EndObject)
        {
            var name = reader.GetString();

            Advance(ref reader);

            members[name] = ReadCore(ref reader);

            Advance(ref reader);
        }

        return Expression.Object(members);
    }

    private static ArrayExpression ReadArray(ref Utf8JsonReader reader)
    {
        RuntimeHelpers.EnsureSufficientExecutionStack();

        var elements = new List<Expression>();

        Advance(ref reader);

        while (reader.TokenType != JsonTokenType.EndArray)
        {
            elements.Add(ReadCore(ref reader));

            Advance(ref reader);
        }

        return Expression.Array(elements);
    }

    private static string ReadNumber(ref Utf8JsonReader reader)
    {
        return reader.HasValueSequence
            ? Encoding.UTF8.GetString(reader.ValueSequence)
            : Encoding.UTF8.GetString(reader.ValueSpan);
    }

    private static void Advance(ref Utf8JsonReader reader)
    {
        do
        {
            // NB: The reader only returns false if it was told that more data follows. Otherwise, it throws.
            if (!reader.Read())
            {
                throw new JsonException("Unexpected end of JSON input.");
            }
        }
        while (reader.TokenType == JsonTokenType.Comment);
    }

    private static void WriteCore(Expression expression, Utf8JsonWriter writer)
    {
        switch (expression.NodeType)
        {
            case ExpressionType.Object:
                RuntimeHelpers.EnsureSufficientExecutionStack();

                writer.WriteStartObject();

                foreach (var member in ((ObjectExpression)expression).Members)
                {
                    writer.WritePropertyName(member.Key);
                    WriteCore(member.Value, writer);
                }

                writer.WriteEndObject();
                break;
            case ExpressionType.Array:
                RuntimeHelpers.EnsureSufficientExecutionStack();

                // NB: Using GetElement rather than Elements avoids allocating a collection.
                var array = (ArrayExpression)expression;

                writer.WriteStartArray();

                for (var i = 0; i < array.ElementCount; i++)
                {
                    WriteCore(array.GetElement(i), writer);
                }

                writer.WriteEndArray();
                break;
            case ExpressionType.String:
                writer.WriteStringValue((string)((ConstantExpression)expression).Value);
                break;
            case ExpressionType.Number:
                WriteNumber((string)((ConstantExpression)expression).Value, writer);
                break;
            case ExpressionType.Boolean:
                writer.WriteBooleanValue((bool)((ConstantExpression)expression).Value);
                break;
            case ExpressionType.Null:
                writer.WriteNullValue();
                break;
        }
    }

    private static void WriteNumber(string value, Utf8JsonWriter writer)
    {
        // NB: Expression.Number accepts any text. WriteRawValue checks that the text is one valid JSON value, and a
        //     value that starts and ends like this can only be a number.
        if (value.Length == 0 || !(value[0] == '-' || char.IsAsciiDigit(value[0])) || !char.IsAsciiDigit(value[^1]))
        {
            throw new JsonException(string.Format(CultureInfo.InvariantCulture, "'{0}' is not a valid JSON number.", value));
        }

        writer.WriteRawValue(value);
    }
}
