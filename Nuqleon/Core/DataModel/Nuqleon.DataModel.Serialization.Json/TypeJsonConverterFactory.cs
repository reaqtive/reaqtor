// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Text.Json;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for <see cref="Type"/>, which can occur as a constant in an expression.
/// </summary>
/// <remarks>
/// System.Text.Json does not support this because loading a type by name is not safe for untrusted input. The data
/// serializer is not meant for that: expressions refer to types and methods by name as well.
/// </remarks>
internal sealed class TypeJsonConverterFactory : JsonConverterFactory
{
    // NB: The runtime type of an instance is a derived type.
    public override bool CanConvert(Type typeToConvert) => typeof(Type).IsAssignableFrom(typeToConvert);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) => (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert));

    private sealed class Converter<T> : JsonConverter<T>
        where T : Type
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
        {
            var name = reader.GetString();

            try
            {
                return (T)Type.GetType(name, throwOnError: true);
            }
            catch (Exception ex) when (ex is TypeLoadException or IOException or ArgumentException or BadImageFormatException)
            {
                throw new JsonException($"The type '{name}' could not be loaded.", ex);
            }
        }

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => writer.WriteStringValue(value.AssemblyQualifiedName);
    }
}
