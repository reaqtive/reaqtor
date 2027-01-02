// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Diagnostics;
using System.Dynamic;
using System.Globalization;
using System.Reflection;
using System.Runtime.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Changes System.Text.Json contracts to follow the data model: only members with a <see cref="MappingAttribute"/> are
/// serialized, using the URI as the name.
/// </summary>
internal sealed class MappingContractModifier(bool includePrivate)
{
    private const BindingFlags PublicMembers = BindingFlags.Instance | BindingFlags.Public;

    /// <summary>
    /// Applies the data model rules to the specified contract.
    /// </summary>
    /// <param name="contract">The contract to change.</param>
    /// <exception cref="NotSupportedException">The type is not supported.</exception>
    public void Apply(JsonTypeInfo contract)
    {
        var type = contract.Type;

        switch (contract.Kind)
        {
            case JsonTypeInfoKind.Enumerable:
                ThrowIfJsonToken(type);
                ThrowIfMappingAttributesAreFound(type, includePrivate);
                break;

            case JsonTypeInfoKind.Dictionary:
                ThrowIfJsonToken(type);
                ThrowIfMappingAttributesAreFound(type, includePrivate);
                CheckDictionary(type);
                break;

            case JsonTypeInfoKind.Object:
                ApplyToObject(contract);
                break;
        }
    }

    /// <summary>
    /// Throws if the specified type has members with a mapping attribute.
    /// </summary>
    /// <param name="type">The type to check.</param>
    /// <param name="includePrivate">If true, private members are checked as well.</param>
    public static void ThrowIfMappingAttributesAreFound(Type type, bool includePrivate)
    {
        if (GetMembers(type, includePrivate).Any(m => GetMapping(m) != null))
        {
            throw NotSupported("Type '{0}' is  not allowed to have mapping properties.", type);
        }
    }

    private static void CheckDictionary(Type type)
    {
        var interfaces = type.GetInterfaces().Append(type).Where(i => i.IsGenericType).ToArray();
        var dictionaries = interfaces.Where(i => i.GetGenericTypeDefinition() == typeof(IDictionary<,>)).ToArray();

        if (dictionaries.Length == 0)
        {
            dictionaries = [.. interfaces.Where(i => i.GetGenericTypeDefinition() == typeof(IReadOnlyDictionary<,>))];
        }

        if (dictionaries.Length != 1)
        {
            throw NotSupported("Exactly one implementation of IDictionary<TKey, TValue> is required. Please, fix type '{0}'.", type);
        }

        var keyType = dictionaries[0].GetGenericArguments()[0];

        if (keyType != typeof(string))
        {
            throw NotSupported("Unsupported type '{0}' is used as a key in type '{1}'. Only strings are currently supported.", keyType, type);
        }
    }

    private void ApplyToObject(JsonTypeInfo contract)
    {
        var type = contract.Type;

        // NB: For anonymous types and record types, we assume that the names of the properties are equal to the mapping attributes.
        if (type.IsAnonymousType() || type.IsRecordType())
        {
            return;
        }

        if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>))
        {
            return;
        }

        if (type.InheritanceChain().Any(t => t.IsTuple()))
        {
            ThrowIfMappingAttributesAreFound(type, includePrivate);
            return;
        }

        var properties = contract.Properties.ToDictionary(p => GetKey((MemberInfo)p.AttributeProvider));
        contract.Properties.Clear();

        var names = new HashSet<string>();

        foreach (var member in GetMembers(type, includePrivate))
        {
            var mapping = GetMapping(member);

            if (mapping == null)
            {
                continue;
            }

            if (!properties.TryGetValue(GetKey(member), out var property))
            {
                if (!includePrivate)
                {
                    continue;
                }

                property = contract.CreateJsonPropertyInfo(member is FieldInfo f ? f.FieldType : ((PropertyInfo)member).PropertyType, member.Name);
                property.AttributeProvider = member;
            }

            if (!names.Add(mapping.Uri))
            {
                throw NotSupported("Type '{0}' is not supported due to the duplicate mapping property '{1}'.", type, mapping.Uri);
            }

            if (includePrivate)
            {
                AddPrivateAccessors(property, member);
            }

            property.Name = mapping.Uri;
            property.Order = names.Count;
            property.IsRequired = false;

            contract.Properties.Add(property);
        }

        ThrowIfDataWouldBeLost(type, hasMappings: names.Count > 0);
    }

    /// <summary>
    /// Gets the members of the specified type in the order in which they are written: fields before properties, and
    /// members of a type before those of its base type. Indexers are left out.
    /// </summary>
    private static IEnumerable<MemberInfo> GetMembers(Type type, bool includePrivate)
    {
        var flags = includePrivate ? PublicMembers | BindingFlags.NonPublic : PublicMembers;

        return GetAll(t => t.GetFields(flags), t => t.GetFields(BindingFlags.Instance | BindingFlags.NonPublic).Where(f => f.IsPrivate))
            .Concat(GetAll(t => GetProperties(t, flags), t => GetProperties(t, BindingFlags.Instance | BindingFlags.NonPublic).Where(p => (p.GetMethod ?? p.SetMethod).IsPrivate)));

        static IEnumerable<PropertyInfo> GetProperties(Type type, BindingFlags flags) => type.GetProperties(flags).Where(p => p.GetIndexParameters().Length == 0);

        IEnumerable<MemberInfo> GetAll(Func<Type, IEnumerable<MemberInfo>> getMembers, Func<Type, IEnumerable<MemberInfo>> getPrivateMembers)
        {
            var members = getMembers(type);

            // NB: Reflection does not return private members of base types.
            return includePrivate ? members.Concat(type.InheritanceChain().Skip(1).SelectMany(getPrivateMembers)) : members;
        }
    }

    private static void AddPrivateAccessors(JsonPropertyInfo property, MemberInfo member)
    {
        if (member is FieldInfo field)
        {
            property.Get ??= field.GetValue;
            property.Set ??= field.SetValue;
        }
        else if (member is PropertyInfo info)
        {
            if (property.Get == null && info.CanRead)
            {
                property.Get = info.GetValue;
            }

            if (property.Set == null && info.CanWrite)
            {
                property.Set = info.SetValue;
            }
        }
    }

    /// <summary>
    /// Throws if instances of the specified type would be written as an empty object, because their data is not in fields
    /// and properties with a mapping attribute.
    /// </summary>
    private static void ThrowIfDataWouldBeLost(Type type, bool hasMappings)
    {
#pragma warning disable SYSLIB0050 // Type.IsSerializable is obsolete
        if (typeof(ISerializable).IsAssignableFrom(type) && (!hasMappings || type.IsSerializable))
#pragma warning restore SYSLIB0050
        {
            throw NotSupported("Type '{0}' is not supported because it uses ISerializable. Use a data model type or a data converter.", type);
        }

        if (!hasMappings && (typeof(IConvertible).IsAssignableFrom(type) || typeof(IDynamicMetaObjectProvider).IsAssignableFrom(type)))
        {
            throw NotSupported("Type '{0}' is not supported because it has no mapping properties. Use a data model type or a data converter.", type);
        }
    }

    /// <summary>
    /// Throws if the specified type is part of the object model of Newtonsoft.Json. These types look like collections, so
    /// they would be written as something else than the JSON they represent.
    /// </summary>
    private static void ThrowIfJsonToken(Type type)
    {
        if (type.Namespace == "Newtonsoft.Json.Linq")
        {
            throw NotSupported("Type '{0}' is not supported. Use a type in System.Text.Json.Nodes.", type);
        }
    }

    private static MappingAttribute GetMapping(MemberInfo member) => member.GetCustomAttribute<MappingAttribute>(inherit: false);

    // NB: Instances for the same member differ if they were obtained through different types.
    private static (Type, MemberTypes, string) GetKey(MemberInfo member)
    {
        Debug.Assert(member != null, "Every property is based on a member.");

        return (member.DeclaringType, member.MemberType, member.Name);
    }

    private static NotSupportedException NotSupported(string format, params object[] args) => new(string.Format(CultureInfo.InvariantCulture, format, args));
}
