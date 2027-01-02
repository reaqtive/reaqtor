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

Additionally, during creation of serializers, custom `DataConverter`s can be registered as well. Under the hood, the serializer uses `System.Text.Json`. Once a serializer is created, serialization and deserialization operations are straightforward through the `Serialize<T>` and `Deserialize<T>` methods:

```csharp
var ser = DataSerializer.Create();

var ms = new MemoryStream();

ser.Serialize(new Person { Name = "Bart", Age = 21 }, ms);

ms.Position = 0;

var persoon = ser.Deserialize<Persoon>(ms);
```

where `Person` and `Persoon` (in Dutch) are structurally compatible types (with the same values for `Mapping` attributes on properties).

The `JsonDataSerializer` class also has `SerializeTo` and `DeserializeFrom` methods. They support `TextWriter` and `TextReader`, and `Utf8JsonWriter` and `Utf8JsonReader` for use with `System.Text.Json`.

## Moving from the Newtonsoft-based serializer

Older versions of this library used Newtonsoft JSON. This version reads the JSON for data model types that older versions wrote. Older versions can also read what this version writes. The only difference in the text is how some rare characters are escaped.

These members were removed because they used types in Newtonsoft JSON:

| Removed | Use instead |
|---|---|
| `JsonDataSerializer.SerializeTo<T>(T, JsonWriter)` | `SerializeTo<T>(T, Utf8JsonWriter)` or `SerializeTo<T>(T, TextWriter)` |
| `JsonDataSerializer.DeserializeFrom<T>(JsonReader)` | `DeserializeFrom<T>(ref Utf8JsonReader)` or `DeserializeFrom<T>(TextReader)` |
| `DataSerializer.Serializer` (protected) | No replacement |

The protected constructors of `DataSerializer` that have parameters are obsolete, because the base class no longer uses the values.

The library no longer depends on the `Newtonsoft.Json` package. If your project uses that package without a reference of its own, add one.

The behavior is different in these cases:

- Objects and arrays without a static type are read as `JsonObject` and `JsonArray`, rather than `JObject` and `JArray`. Writing a `JObject` or `JArray` throws `NotSupportedException`.
- `DeserializeFrom` with a `Utf8JsonReader` keeps a string that looks like a date as a string if there is no static type. The removed overload with a `JsonReader` turned it into a `DateTime` by default. Reading from a stream or a `TextReader` still does.
- Reading is strict. Comments, trailing commas, numbers and enum names in strings, and data after the value are errors. Property names are case-sensitive.
- If a member is declared as a class and holds an instance of a derived class, only the members of the declared class are written. A `DataConverter` for the derived class is not used either.
- Objects nested more than 64 levels deep can't be written. Older versions wrote them, but could not read them.
- Exceptions and other types that use `ISerializable` are not supported.
- The `InnerException` of a `DataSerializerException` is a `System.Text.Json.JsonException`.
