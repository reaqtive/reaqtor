// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Converter for collections that System.Text.Json can write but not read, because their elements have to be passed to
/// the constructor, for example <see cref="System.Collections.ObjectModel.ReadOnlyCollection{T}"/>.
/// </summary>
internal sealed class ConstructedCollectionConverterFactory : JsonConverterFactory
{
    public override bool CanConvert(Type typeToConvert) => TryGetConstructor(typeToConvert, out _, out _, out _);

    public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options)
    {
        MappingContractModifier.ThrowIfMappingAttributesAreFound(typeToConvert, SystemTextJsonSerializer.IncludesPrivate(options));

        _ = TryGetConstructor(typeToConvert, out var constructor, out var interfaceType, out var bufferType);

        return (JsonConverter)Activator.CreateInstance(typeof(Converter<>).MakeGenericType(typeToConvert), constructor, interfaceType, bufferType);
    }

    private static bool TryGetConstructor(Type type, out ConstructorInfo constructor, out Type interfaceType, out Type bufferType)
    {
        constructor = null;
        interfaceType = null;
        bufferType = null;

        if (type.IsAbstract || type.IsArray || type == typeof(string) || !typeof(IEnumerable).IsAssignableFrom(type) || typeof(JsonNode).IsAssignableFrom(type) || type.GetConstructor(Type.EmptyTypes) != null)
        {
            return false;
        }

        if (TryGetInterface(type, typeof(IDictionary<,>), out interfaceType))
        {
            if (interfaceType.GetGenericArguments()[0] != typeof(string))
            {
                return false;
            }

            bufferType = typeof(Dictionary<,>).MakeGenericType(interfaceType.GetGenericArguments());
        }
        else if (TryGetInterface(type, typeof(IEnumerable<>), out interfaceType))
        {
            bufferType = typeof(List<>).MakeGenericType(interfaceType.GetGenericArguments());
        }
        else
        {
            return false;
        }

        foreach (var candidate in type.GetConstructors())
        {
            if (candidate.GetParameters() is [{ ParameterType: var parameterType }] && interfaceType.IsAssignableFrom(parameterType) && parameterType.IsAssignableFrom(bufferType))
            {
                constructor = candidate;
                return true;
            }
        }

        return false;
    }

    private static bool TryGetInterface(Type type, Type definition, out Type interfaceType)
    {
        var interfaces = type.GetInterfaces().Where(i => i.IsGenericType && i.GetGenericTypeDefinition() == definition).ToArray();

        interfaceType = interfaces.Length == 1 ? interfaces[0] : null;

        return interfaceType != null;
    }

    private sealed class Converter<T>(ConstructorInfo constructor, Type interfaceType, Type bufferType) : JsonConverter<T>
    {
        public override T Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            (T)constructor.Invoke([JsonSerializer.Deserialize(ref reader, bufferType, options)]);

        public override void Write(Utf8JsonWriter writer, T value, JsonSerializerOptions options) => JsonSerializer.Serialize(writer, value, interfaceType, options);
    }
}
