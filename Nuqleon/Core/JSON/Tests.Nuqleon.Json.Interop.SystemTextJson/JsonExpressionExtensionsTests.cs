// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Reflection;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Xml.Linq;

using Nuqleon.Json.Expressions;
using Nuqleon.Json.Interop.SystemTextJson;

namespace Tests.Nuqleon.Json.Interop.SystemTextJson;

[TestClass]
public class JsonExpressionExtensionsTests
{
    private static readonly string[] s_json =
    [
        "null", "true", "false",
        "0", "1", "-1", "-0", "42", "1.0", "-0.98", "5.00", "1e20", "1E+20", "1.0e-123", "18446744073709551616", "0.1234567890123456789012345678",
        "\"\"", "\"bar\"", "\"a\\\"b\\\\c\\/d\\b\\f\\n\\r\\t\"", "\"\\u0000\\u001F\\u007F\\u0123\\uAB98\"", "\"<h\u00E9llo> '\u2603' \U0001F600 \u2028\"",
        "[]", "[1]", "[1,2]", "[1,2,3]", "[1,2,3,4]", "[1,2,3,4,5]", "[1,2,3,4,5,6]", "[1,2,3,4,5,6,7]", "[1,[2,[]],{}]",
        "{}", "{\"\":1}", "{\"bar\":42,\"qux\":\"foo\"}", "{\"a\\\"b\":[{\"c\":null}],\"d\":{\"e\":1.0}}",
        " { \"a\" : [ 1 , true ] } ",
    ];

    [TestMethod]
    public void ArgumentChecks()
    {
        using var writer = new Utf8JsonWriter(new ArrayBufferWriter<byte>());

        Assert.AreEqual("expression", Assert.ThrowsExactly<ArgumentNullException>(() => default(Expression).WriteTo(writer)).ParamName);
        Assert.AreEqual("writer", Assert.ThrowsExactly<ArgumentNullException>(() => Expression.Null().WriteTo(writer: null)).ParamName);
    }

    [TestMethod]
    public void Read_SameAsParse()
    {
        foreach (var json in s_json.Concat(GetFragments()))
        {
            Assert.AreEqual(Parse(json).ToString(), Read(json).ToString(), json);
        }
    }

    [TestMethod]
    public void Read_Segmented()
    {
        foreach (var json in s_json)
        {
            var reader = new Utf8JsonReader(CreateSegments(Encoding.UTF8.GetBytes(json)));

            Assert.AreEqual(Parse(json).ToString(), reader.ReadExpression().ToString(), json);
        }
    }

    [TestMethod]
    public void Read_EscapedSurrogatePair()
    {
        const string json = "\"\\uD83D\\uDE00\"";

        Assert.AreEqual("\U0001F600", ((ConstantExpression)Read(json)).Value);
        Assert.AreEqual("\U0001F600", ((ConstantExpression)Parse(json)).Value);
    }

    [TestMethod]
    public void Read_DuplicateNames_LastWins()
    {
        const string json = """{"a":1,"b":2,"a":3}""";

        Assert.AreEqual("""{"a":3,"b":2}""", Read(json).ToString());
        Assert.AreEqual(Parse(json).ToString(), Read(json).ToString());
    }

    [TestMethod]
    public void Read_Position()
    {
        var reader = new Utf8JsonReader("""[{"a":[1]},2]"""u8);

        Assert.IsTrue(reader.Read());
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("""{"a":[1]}""", reader.ReadExpression().ToString());
        Assert.AreEqual(JsonTokenType.EndObject, reader.TokenType);

        Assert.IsTrue(reader.Read());
        Assert.AreEqual("2", reader.ReadExpression().ToString());
        Assert.AreEqual(JsonTokenType.Number, reader.TokenType);

        Assert.IsTrue(reader.Read());
        Assert.AreEqual(JsonTokenType.EndArray, reader.TokenType);
        Assert.IsFalse(reader.Read());
    }

    [TestMethod]
    public void Read_Comments()
    {
        var options = new JsonReaderOptions { CommentHandling = JsonCommentHandling.Allow };

        var reader = new Utf8JsonReader("""/*x*/{/*x*/"a":/*x*/[/*x*/1/*x*/,/*x*/2/*x*/]/*x*/}"""u8, options);
        Assert.AreEqual("""{"a":[1,2]}""", reader.ReadExpression().ToString());

        reader = new Utf8JsonReader("/*x*/1"u8, options);
        Assert.IsTrue(reader.Read());
        Assert.AreEqual(JsonTokenType.Comment, reader.TokenType);
        Assert.AreEqual("1", reader.ReadExpression().ToString());
    }

    [TestMethod]
    public void Read_Invalid()
    {
        foreach (var json in new[] { "", " ", "[", "[1", "[1,", "[1,]", "{", "{\"a\"", "{\"a\":", "{\"a\":1", "{\"a\":1,}", "{1:2}", "01", "1.", "+1", "nul", "\"a", "]", "/*x*/1" })
        {
            Assert.Throws<JsonException>(() => Read(json), json);
        }
    }

    [TestMethod]
    public void Read_Incomplete()
    {
        // NB: If more data can follow, the reader does not throw at the end of the input.
        foreach (var json in new[] { "", "[", "[1,", "{", "{\"a\"", "{\"a\":" })
        {
            Assert.ThrowsExactly<JsonException>(() => ReadFirstBlock(json), json);
        }

        static Expression ReadFirstBlock(string json)
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), isFinalBlock: false, state: default);
            return reader.ReadExpression();
        }
    }

    [TestMethod]
    public void Read_NotOnValue()
    {
        Assert.ThrowsExactly<JsonException>(() => ReadFromPropertyName());

        static Expression ReadFromPropertyName()
        {
            var reader = new Utf8JsonReader("""{"a":1}"""u8);
            reader.Read();
            reader.Read();
            return reader.ReadExpression();
        }
    }

    [TestMethod]
    public void MaxDepth()
    {
        Assert.AreEqual(Nested(64), Read(Nested(64)).ToString());
        Assert.Throws<JsonException>(() => Read(Nested(65)));
        Assert.AreEqual(Nested(500), Read(Nested(500), new JsonReaderOptions { MaxDepth = 500 }).ToString());
        Assert.AreEqual(Nested(500), Write(Parse(Nested(500)), new JsonWriterOptions { MaxDepth = 500 }));

        // NB: JSON that is nested too deeply for the stack must not end the process.
        Assert.ThrowsExactly<InsufficientExecutionStackException>(() => Read(Nested(1_000_000), new JsonReaderOptions { MaxDepth = 1_000_000 }));

        static string Nested(int depth) => new string('[', depth) + new string(']', depth);
    }

    [TestMethod]
    public void Write_SameValue()
    {
        foreach (var json in s_json.Concat(GetFragments()))
        {
            var expression = Parse(json);

            // NB: The encoder escapes more characters than ToString, so compare after reading the text again.
            Assert.AreEqual(expression.ToString(), Read(Write(expression)).ToString(), json);
            Assert.AreEqual(expression.ToString(), Read(Write(expression, new JsonWriterOptions { Indented = true })).ToString(), json);
        }
    }

    [TestMethod]
    public void Write_UsesEncoder()
    {
        var expression = Expression.String("<\u00E9>");

        Assert.AreEqual("\"\\u003C\\u00E9\\u003E\"", Write(expression));
        Assert.AreEqual("\"<\u00E9>\"", Write(expression, new JsonWriterOptions { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping }));
    }

    [TestMethod]
    public void Write_InvalidNumber()
    {
        foreach (var number in new[] { "", " ", "a", "NaN", "Infinity", "-", "+1", "01", "1.", ".5", "1e", " 1", "1 ", "1 2", "1,2", "[1]", "\"1\"", "true", "1\"\"1" })
        {
            Assert.Throws<JsonException>(() => Write(Expression.Array(Expression.Number(number))), number);
        }
    }

    [TestMethod]
    public void Serializer()
    {
        // NB: This is how a converter for a type with an embedded expression uses the library.
        var options = new JsonSerializerOptions { Converters = { new ExpressionConverter() } };

        const string json = """{"Before":1,"Value":{"a":[1.0,"x"]},"After":2}""";

        var holder = JsonSerializer.Deserialize<Holder>(json, options);

        Assert.AreEqual(1, holder.Before);
        Assert.AreEqual("""{"a":[1.0,"x"]}""", holder.Value.ToString());
        Assert.AreEqual(2, holder.After);
        Assert.AreEqual(json, JsonSerializer.Serialize(holder, options));
    }

    private static Expression Parse(string json) => Expression.Parse(json, ensureTopLevelObjectOrArray: false);

    private static Expression Read(string json, JsonReaderOptions options = default)
    {
        var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json), options);
        return reader.ReadExpression();
    }

    private static string Write(Expression expression, JsonWriterOptions options = default)
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer, options))
        {
            expression.WriteTo(writer);
        }

        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static IEnumerable<string> GetFragments()
    {
        var assembly = Assembly.GetExecutingAssembly();

        using var stream = assembly.GetManifestResourceStream(assembly.GetName().Name + ".JsonFragments.xml");

        var fragments = XDocument.Load(stream).Descendants("Template").Select(e => e.Value).ToArray();

        Assert.IsNotEmpty(fragments);

        return fragments;
    }

    private static ReadOnlySequence<byte> CreateSegments(byte[] bytes)
    {
        // NB: One byte per segment, so every token of more than one byte spans segments.
        var first = new Segment(default, 0);
        var last = first;

        for (var i = 0; i < bytes.Length; i++)
        {
            last = last.Append(bytes.AsMemory(i, 1));
        }

        return new ReadOnlySequence<byte>(first, 0, last, last.Memory.Length);
    }

    private sealed class Segment : ReadOnlySequenceSegment<byte>
    {
        public Segment(ReadOnlyMemory<byte> memory, long index) => (Memory, RunningIndex) = (memory, index);

        public Segment Append(ReadOnlyMemory<byte> memory)
        {
            var next = new Segment(memory, RunningIndex + Memory.Length);
            Next = next;
            return next;
        }
    }

    private sealed class Holder
    {
        public int Before { get; set; }

        public Expression Value { get; set; }

        public int After { get; set; }
    }

    private sealed class ExpressionConverter : JsonConverter<Expression>
    {
        public override Expression Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) => reader.ReadExpression();

        public override void Write(Utf8JsonWriter writer, Expression value, JsonSerializerOptions options) => value.WriteTo(writer);
    }
}
