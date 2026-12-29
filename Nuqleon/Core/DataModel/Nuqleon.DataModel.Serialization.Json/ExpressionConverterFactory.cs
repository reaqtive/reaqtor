// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Linq.Expressions;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for expressions, which are written as nested JSON rather than as a string.
/// </summary>
internal sealed class ExpressionConverterFactory : JsonConverterFactory
{
    private readonly IExpressionSerializer _expressionSerializer;
    private readonly Func<Expression, string> _serializeExpression;
    private readonly Func<string, Expression> _deserializeExpression;

    public ExpressionConverterFactory(IExpressionSerializer expressionSerializer) => _expressionSerializer = expressionSerializer;

    public ExpressionConverterFactory(Func<Expression, string> serializeExpression, Func<string, Expression> deserializeExpression)
    {
        _serializeExpression = serializeExpression;
        _deserializeExpression = deserializeExpression;
    }

    public override bool CanConvert(Type typeToConvert) => typeof(Expression).IsAssignableFrom(typeToConvert) || typeof(ExpressionSlim).IsAssignableFrom(typeToConvert);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert), this);

    private string Serialize(object value)
    {
        if (value is Expression expression)
        {
            return _expressionSerializer != null ? _expressionSerializer.Serialize(_expressionSerializer.Lift(expression)) : _serializeExpression(expression);
        }

        return _expressionSerializer.Serialize((ExpressionSlim)value);
    }

    private object Deserialize(string json, Type type)
    {
        if (!typeof(Expression).IsAssignableFrom(type))
        {
            return _expressionSerializer.Deserialize(json);
        }

        return _expressionSerializer != null ? _expressionSerializer.Reduce(_expressionSerializer.Deserialize(json)) : _deserializeExpression(json);
    }

    private sealed class Converter<T>(ExpressionConverterFactory parent) : JsonConverter<T>
        where T : class
    {
        public override bool HandleNull => true;

        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            // NB: The serializer for slim expressions gets to see null.
            if (reader.TokenType == JsonTokenType.Null && typeof(Expression).IsAssignableFrom(typeof(T)))
            {
                return null;
            }

            using var document = JsonDocument.ParseValue(ref reader);

            return (T)parent.Deserialize(document.RootElement.GetRawText(), typeof(T));
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options)
        {
            if (value == null)
            {
                writer.WriteNullValue();
                return;
            }

            var json = parent.Serialize(value);

            var buffer = ArrayPool<byte>.Shared.Rent(Encoding.UTF8.GetMaxByteCount(json.Length));
            var length = Encoding.UTF8.GetBytes(json, buffer);

            try
            {
                var utf8Json = buffer.AsSpan(0, length);

                Validate(utf8Json, options.MaxDepth - writer.CurrentDepth);

                writer.WriteRawValue(utf8Json, skipInputValidation: true);
            }
            finally
            {
                buffer.AsSpan(0, length).Clear();
                ArrayPool<byte>.Shared.Return(buffer);
            }
        }

        /// <summary>
        /// Checks for a single valid value. The validation done by the writer does not take the nesting depth of the
        /// value into account, so it would allow writing expressions that can't be read.
        /// </summary>
        private static void Validate(ReadOnlySpan<byte> utf8Json, int maxDepth)
        {
            if (maxDepth <= 0)
            {
                throw new JsonException("The expression is nested too deeply.");
            }

            var reader = new Utf8JsonReader(utf8Json, new JsonReaderOptions { MaxDepth = maxDepth });

            while (reader.Read())
            {
            }
        }
    }
}
