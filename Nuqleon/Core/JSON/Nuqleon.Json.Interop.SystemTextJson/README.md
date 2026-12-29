# Nuqleon.Json.Interop.SystemTextJson

Provides interoperability with `System.Text.Json` using `Utf8JsonReader` and `Utf8JsonWriter`.

> **Note:** This assembly converts between the lightweight `Nuqleon.Json.Expressions` object model and the `System.Text.Json` reader and writer, without having to go through intermediate strings. For `Newtonsoft.Json`, see [`Nuqleon.Json.Interop.Newtonsoft`](../Nuqleon.Json.Interop.Newtonsoft).

## ReadExpression

The `ReadExpression` extension method reads one JSON value from a `Utf8JsonReader` and returns a `Nuqleon.Json.Expressions.Expression` object. For example:

```csharp
var utf8 = JsonSerializer.SerializeToUtf8Bytes(new { bar = 42 });
var reader = new Utf8JsonReader(utf8);
var expr = reader.ReadExpression();
```

After the call, the reader is positioned on the last token of the value, so the method can also be used in the `Read` method of a `JsonConverter<T>`.

## WriteTo

The `WriteTo` extension method writes a `Nuqleon.Json.Expressions.Expression` object to a `Utf8JsonWriter`. For example:

```csharp
var expr = Nuqleon.Json.Expressions.Expression.Parse("{ \"bar\": 42 }");
var buffer = new ArrayBufferWriter<byte>();
using (var writer = new Utf8JsonWriter(buffer))
{
    expr.WriteTo(writer);
}
var res = JsonSerializer.Deserialize<Dictionary<string, int>>(buffer.WrittenSpan);
```

## Details

* The text of numbers is retained in both directions, so `1.0` does not become `1`, and large numbers do not lose digits.
* Strings are escaped by the encoder of the `Utf8JsonWriter`. By default, it escapes more characters than `Expression.ToString`. The value of the string is the same.
* If an object has multiple members with the same name, the last one is used. This is also what `Expression.Parse` does.
