# Nuqleon.DataModel.Serialization.Json

JSON serialization for Nuqleon data model entity values.

## DataSerializer

To serialize objects that are data model compliant (see `DataType.Check`), one can use the `DataSerializer` in this library. For historical reasons including earlier support for a BSON format in addition to JSON support, the `DataSerializer` is an abstract base class with various factory methods on it. Alternatively, the `JsonDataSerializer` class can be used directly.

```csharp
public abstract class DataSerializer
{
    public static DataSerializer Create() => new JsonDataSerializer();
    public static DataSerializer Create(IExpressionSerializer expressionSerializer);
    public static DataSerializer Create(IExpressionSerializer expressionSerializer, params DataConverter[] converters);

    public void Serialize<T>(T value, Stream serialized);
    public T Deserialize<T>(Stream serialized);
}
```

If values may include expression trees, an `IExpressionSerializer` has to be provided as well. Data and expression serializers are typically defined in a mutually recursive way, because data values may contain properties whose type is an expression tree, and expression trees may contain constant nodes that contain a data value. The `IExpressionSerializer` interface is defined in `Nuqleon.Linq.Expressions.Bonsai` and looks like this:

```csharp
public interface IExpressionSerializer
{
    ExpressionSlim Lift(Expression expression);
    Expression Reduce(ExpressionSlim expression);

    string Serialize(ExpressionSlim expression);
    ExpressionSlim Deserialize(string expression);
}
```

The `Lift` and `Reduce` methods support conversion between `Expression` and `ExpressionSlim` because Bonsai serialization is only supported on `ExpressionSlim` instances. Because the interface is defined in the Bonsai assembly and a textual format is used, the `Serialize` and `Deserialize` methods operate on `string` values.

Additionally, during creation of serializers, custom `DataConverter`s can be registered as well. Under the hood, the serializer uses Newtonsoft JSON. Once a serializer is created, serialization and deserialization operations are straightforward through the `Serialize<T>` and `Deserialize<T>` methods:

```csharp
var ser = DataSerializer.Create();

var ms = new MemoryStream();

ser.Serialize(new Person { Name = "Bart", Age = 21 }, ms);

ms.Position = 0;

var persoon = ser.Deserialize<Persoon>(ms);
```

where `Person` and `Persoon` (in Dutch) are structurally compatible types (with the same values for `Mapping` attributes on properties).

## System.Text.Json

The library also has an implementation that uses `System.Text.Json`, which will replace the one that uses Newtonsoft JSON. It is off by default. To try it, turn on this switch before creating a serializer:

```csharp
AppContext.SetSwitch("Nuqleon.DataModel.Serialization.Json.UseSystemTextJson", true);
```

Both implementations write the same JSON for data model types, apart from how some rare characters are escaped, and each can read what the other writes. These are the differences:

- Objects and arrays without a static type are read as `JsonObject` and `JsonArray`, rather than `JObject` and `JArray`.
- Reading is strict. Comments, trailing commas, numbers and enum names in strings, and data after the value are errors. Property names are case-sensitive.
- If a member is declared as a class and holds an instance of a derived class, only the members of the declared class are written. A `DataConverter` for the derived class is not used either.
- Objects nested more than 64 levels deep can't be written. The other implementation writes them, but can't read them.
- Multidimensional arrays, exceptions, and other types that use `ISerializable` are not supported.

The `SerializeTo` and `DeserializeFrom` methods that take a `Utf8JsonWriter`, `Utf8JsonReader`, `JsonWriter`, or `JsonReader` always use the matching implementation.
