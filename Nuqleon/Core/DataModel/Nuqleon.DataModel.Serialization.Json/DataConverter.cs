// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

namespace Nuqleon.DataModel.Serialization.Json;

/// <summary>
/// Provides an extensibility point to convert objects of custom types during serialization and deserialization.
/// </summary>
public abstract class DataConverter
{
    /// <summary>
    /// Creates a new DataConverter instance.
    /// </summary>
    protected DataConverter()
    {
    }

    /// <summary>
    /// Checks whether objects of specified type can be converted into objects of some target type.
    /// This method is called during serialization using the runtime type of the object to serialize,
    /// and during deserialization using the static type of the assignment target.
    /// </summary>
    /// <param name="fromType">Type to check for a suitable conversion.</param>
    /// <param name="targetType">Type suitable for conversion of objects of the original type.</param>
    /// <returns>true if the data converter can convert instances of the specified type; otherwise, false.</returns>
    public abstract bool TryCanConvert(Type fromType, out Type targetType);

    /// <summary>
    /// Converts an object of the specified source type to the corresponding target type during serialization.
    /// </summary>
    /// <param name="value">Object to convert to the specified target type.</param>
    /// <param name="sourceType">Type of the source object.</param>
    /// <param name="targetType">Type to convert the object into.</param>
    /// <returns>Conversion of the given object to the specified target type, used for further serialization.</returns>
    public abstract object ConvertTo(object value, Type sourceType, Type targetType);

    /// <summary>
    /// Converts an object of the specified source type to the corresponding target type during deserialization.
    /// </summary>
    /// <param name="value">Object to convert to the specified target type.</param>
    /// <param name="sourceType">Type of the source object.</param>
    /// <param name="targetType">Type to convert the object into.</param>
    /// <returns>Conversion of the given object to the specified target type, used for further deserialization.</returns>
    public abstract object ConvertFrom(object value, Type sourceType, Type targetType);
}
