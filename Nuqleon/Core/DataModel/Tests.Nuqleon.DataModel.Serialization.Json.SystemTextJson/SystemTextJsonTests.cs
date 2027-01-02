// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Buffers;
using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using System.Dynamic;
using System.Globalization;
using System.Linq.Expressions;
using System.Numerics;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;

using Newtonsoft.Json.Linq;

using Nuqleon.DataModel.Serialization.Json;

namespace Nuqleon.DataModel.Serialization.JsonTest;

/// <summary>
/// Tests that are specific to the implementation using System.Text.Json. The overloads that take a type of
/// Newtonsoft.Json always use the other implementation, so these can be used to compare them.
/// </summary>
[TestClass]
public class SystemTextJsonTests
{
    private static readonly JsonDataSerializer s_serializer = new();

    [TestMethod]
    public void UsesSystemTextJson()
    {
        // NB: If this fails, all tests in this project test the wrong implementation.
        var ex = Assert.ThrowsExactly<DataSerializerException>(() => Read<int>("x"));
        Assert.IsInstanceOfType<System.Text.Json.JsonException>(ex.InnerException);
    }

    [TestMethod]
    public void Compare_Numbers()
    {
        var random = new Random(1983);
        var bytes = new byte[8];

        for (var i = 0; i < 50_000; i++)
        {
            random.NextBytes(bytes);

            Compare(BitConverter.ToDouble(bytes));
            Compare(BitConverter.ToSingle(bytes));
            Compare(random.Next(-1000, 1000) / 8.0);
            Compare(new decimal(random.Next(), random.Next(), random.Next(), random.Next(2) == 0, (byte)random.Next(29)));
            Compare(new TimeOnly(random.NextInt64(TimeOnly.MaxValue.Ticks)));
            Compare(new DateTime(random.NextInt64(DateTime.MaxValue.Ticks), (DateTimeKind)random.Next(2)));
        }
    }

    [TestMethod]
    public void Compare_Strings()
    {
        // NB: The text can differ, but each implementation has to read what the other one wrote.
        for (var c = 0; c <= char.MaxValue; c++)
        {
            if (!char.IsSurrogate((char)c))
            {
                AssertCompatible($"a{(char)c}b");
            }
        }

        for (var c = 0x10000; c <= 0x10FFFF; c += 0x101)
        {
            AssertCompatible(char.ConvertFromUtf32(c));
        }

        // NB: Half of a surrogate pair has no representation in UTF-8.
        Assert.AreEqual("a\uFFFDb", ReadStream<string>(WriteStream("a\uD83Db")));

        static void AssertCompatible(string value)
        {
            var json = Write(value);
            Assert.AreEqual(value, ReadOther<string>(json));
            Assert.AreEqual(value, Read<string>(json));
            Assert.AreEqual(value, Read<string>(WriteOther(value)));
        }
    }

    [TestMethod]
    public void Untyped_Containers()
    {
        var obj = Assert.IsInstanceOfType<JsonObject>(Read<object>("""{"a":[1.0,"2014-07-18T12:34:04Z"]}"""));
        Assert.AreEqual("""{"a":[1.0,"2014-07-18T12:34:04Z"]}""", Write<object>(obj));
        Assert.IsInstanceOfType<JsonArray>(Read<object>("[1]"));

        var dictionary = Read<Dictionary<string, object>>("""{"a":1,"b":{"c":2}}""");
        Assert.AreEqual(1L, dictionary["a"]);
        Assert.IsInstanceOfType<JsonObject>(dictionary["b"]);
    }

    [TestMethod]
    public void Untyped_Dates()
    {
        foreach (var text in new[] { "2014-07-18T12:34:04", "2014-07-18T12:34:04Z", "2014-07-18T12:34:04.1234567", "2014-07-18T12:34:04+02:00", "2014-07-18", "2014-07-18 12:34:04", "2014-07-18T12:34", "2014-07-18T12:34:99", "0000-00-00T00:00:00", "abcdefghijTklmnopqr" })
        {
            var json = $"\"{text}\"";
            var expected = ReadOther<object>(json);
            var actual = Read<object>(json);

            Assert.AreEqual(expected, actual, text);

            if (expected is DateTime date)
            {
                Assert.AreEqual(date.Kind, ((DateTime)actual).Kind, text);
            }
        }
    }

    [TestMethod]
    public void Collections_WithConstructor()
    {
        AssertRoundtrip(new ReadOnlyCollection<int>([1, 2]), "[1,2]");
        AssertRoundtrip(new ReadOnlyDictionary<string, int>(new Dictionary<string, int> { ["a"] = 1 }), """{"a":1}""");
        AssertRoundtrip(new CustomList([1, 2]), "[1,2]");
        AssertRoundtrip(new CollectionHolder { Values = new ReadOnlyCollection<string>(["x", null]) }, """{"values":["x",null]}""");

        Assert.IsNull(Read<ReadOnlyCollection<int>>("null"));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<ReadOnlyCollection<int>>("{}"));
    }

    [TestMethod]
    public void Collections_ExistingInstance()
    {
        // NB: Elements are added to the collections made by the constructor.
        const string json = """{"list":[1],"map":{"b":2},"settable":[3]}""";

        foreach (var value in new[] { Read<ExistingCollections>(json), ReadOther<ExistingCollections>(json) })
        {
            CollectionAssert.AreEqual(new[] { 0, 1 }, value.List);
            Assert.HasCount(2, value.Map);
            CollectionAssert.AreEqual(new[] { 0, 3 }, value.Settable);
        }
    }

    [TestMethod]
    public void TypesWithTypeConverter()
    {
        AssertRoundtrip(CultureInfo.GetCultureInfo("nl-BE"), "\"nl-BE\"");
        AssertRoundtrip(CultureInfo.InvariantCulture, "\"(Default)\"");
        AssertRoundtrip(UInt128.MaxValue, "\"340282366920938463463374607431768211455\"");
        AssertRoundtrip<Half?>((Half)0.5, "\"0.5\"");
        AssertRoundtrip<Half?>(null, "null");
        AssertRoundtrip(new Dictionary<string, CultureInfo> { ["a"] = CultureInfo.GetCultureInfo("en-GB"), ["b"] = null }, """{"a":"en-GB","b":null}""");

        Assert.ThrowsExactly<DataSerializerException>(() => Read<Int128>("\"x\""));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<Int128>("1"));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<CultureInfo>("\"not a culture name\""));
    }

    [TestMethod]
    public void Types()
    {
        foreach (var type in new[] { typeof(int), typeof(List<>), typeof(Dictionary<string, int[]>), typeof(Node) })
        {
            AssertRoundtrip(type, Write(type.AssemblyQualifiedName));
            Assert.AreEqual(type, Read<Type>(Write(type)));
        }

        AssertRoundtrip<Type>(null, "null");

        Assert.ThrowsExactly<DataSerializerException>(() => Read<Type>("\"No.Such.Type\""));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<Type>("\"No.Such.Type, No.Such.Assembly\""));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<Type>("\"\""));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<Type>("1"));
    }

    [TestMethod]
    public void MultidimensionalArrays()
    {
        AssertRoundtrip(new[,] { { 1, 2, 3 }, { 4, 5, 6 } }, "[[1,2,3],[4,5,6]]");
        AssertRoundtrip(new[, ,] { { { "a" }, { null } }, { { "c" }, { "d" } } }, """[[["a"],[null]],[["c"],["d"]]]""");
        AssertRoundtrip(new int[,][] { { [1, 2], [] } }, "[[[1,2],[]]]");
        AssertRoundtrip(new int[0, 0], "[]");
        AssertRoundtrip(new int[2, 0], "[[],[]]");
        AssertRoundtrip<int[,]>(null, "null");

        CollectionAssert.AreEqual(new[,] { { 1, 2, 3 }, { 4, 5, 6 } }, Read<int[,]>("[[1,2,3],[4,5,6]]"));

        foreach (var json in new[] { "[1]", "[[1],[1,2]]", "[[1],[]]", "[[],[1]]", "[[1],null]", "{}", "[[1]", "[[\"x\"]]" })
        {
            Assert.ThrowsExactly<DataSerializerException>(() => Read<int[,]>(json), json);
        }
    }

    [TestMethod]
    public void BigIntegers()
    {
        foreach (var value in new[] { BigInteger.Zero, BigInteger.MinusOne, BigInteger.Pow(10, 100), -BigInteger.Pow(10, 100) })
        {
            AssertRoundtrip(value, value.ToString(CultureInfo.InvariantCulture));
            Compare(value);
        }

        foreach (var json in new[] { "1.0", "1e2", "\"1\"", "null", "[]" })
        {
            Assert.ThrowsExactly<DataSerializerException>(() => Read<BigInteger>(json), json);
        }
    }

    [TestMethod]
    public void NonFiniteNumbers()
    {
        foreach (var json in new[] { "\"nan\"", "\"1\"", "\"\"", "\" NaN\"", "NaN" })
        {
            Assert.ThrowsExactly<DataSerializerException>(() => Read<double>(json), json);
            Assert.ThrowsExactly<DataSerializerException>(() => Read<float>(json), json);
        }
    }

    [TestMethod]
    public void Unsupported()
    {
        // NB: The other implementation keeps the data in these. Writing an empty value would lose it without notice.
        AssertNotSupported(new InvalidOperationException("Oops"));
        AssertNotSupported(typeof(int).GetMethod("ToString", Type.EmptyTypes));
        AssertNotSupported(new Action(Unsupported));
        AssertNotSupported(new Dynamic());
        AssertNotSupported(new JObject { ["a"] = 1 });
        AssertNotSupported(new JArray(1));
        AssertNotSupported(new JValue(1));
        AssertNotSupported(new Dictionary<string, object> { ["a"] = new JValue(1) });
        AssertNotSupported(new Dictionary<string, object> { ["a"] = new InvalidOperationException("Oops") });

        Assert.ThrowsExactly<NotSupportedException>(() => Read<InvalidOperationException>("{}"));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<IFormattable>("{}"));

        static void AssertNotSupported<T>(T value) => Assert.ThrowsExactly<NotSupportedException>(() => Write(value), typeof(T).ToString());
    }

    [TestMethod]
    public void MaxDepth_Objects()
    {
        // NB: Anything that can be written has to be readable, by both implementations.
        var json = Write(CreateNodes(64));
        Assert.IsNotNull(Read<Node>(json));
        Assert.IsNotNull(ReadOther<Node>(json));

        Assert.ThrowsExactly<DataSerializerException>(() => Write(CreateNodes(65)));
        Assert.ThrowsExactly<DataSerializerException>(() => Read<Node>(WriteOther(CreateNodes(65))));
        Assert.ThrowsExactly<DataSerializerException>(() => ReadOther<Node>(WriteOther(CreateNodes(65))));

        static Node CreateNodes(int depth)
        {
            Node node = null;

            for (var i = 0; i < depth; i++)
            {
                node = new Node { Next = node };
            }

            return node;
        }
    }

    [TestMethod]
    public void MaxDepth_Expressions()
    {
        for (var depth = 60; depth <= 66; depth++)
        {
            var nested = new string('[', depth) + new string(']', depth);
            var serializer = (JsonDataSerializer)DataSerializer.Create(_ => nested, s => Expression.Constant(s));

            AssertDepth<Expression>(serializer, Expression.Empty(), depth <= 64);
            AssertDepth(serializer, new ExpressionHolder { Value = Expression.Empty() }, depth <= 63);
        }

        static void AssertDepth<T>(JsonDataSerializer serializer, T value, bool supported)
        {
            var stream = new MemoryStream();

            if (supported)
            {
                serializer.Serialize(value, stream);
                stream.Position = 0;
                Assert.IsNotNull(serializer.Deserialize<T>(stream));
            }
            else
            {
                Assert.ThrowsExactly<DataSerializerException>(() => serializer.Serialize(value, stream));
            }
        }
    }

    [TestMethod]
    public void Expressions_Invalid()
    {
        foreach (var json in new[] { "", "[", "1 2", "x" })
        {
            var serializer = DataSerializer.Create(_ => json, _ => null);
            Assert.ThrowsExactly<DataSerializerException>(() => serializer.Serialize<Expression>(Expression.Empty(), new MemoryStream()), json);
        }
    }

    [TestMethod]
    public void Converters_AskedOncePerType()
    {
        var converter = new CountingConverter();
        var serializer = DataSerializer.Create(new BonsaiSerializer(), converter);

        serializer.Serialize(new int[1000], new MemoryStream());
        serializer.Serialize(new int[1000], new MemoryStream());

        Assert.IsNotEmpty(converter.Calls);

        foreach (var (type, count) in converter.Calls)
        {
            Assert.AreEqual(1, count, type.ToString());
        }
    }

    [TestMethod]
    public void Members()
    {
        Assert.AreEqual(0, Read<MemberKinds>("""{"private set":1}""").PrivateSet);
        Assert.AreEqual(0, ReadOther<MemberKinds>("""{"private set":1}""").PrivateSet);

        // NB: Required members can be missing, for example if a member gets added after saving a checkpoint.
        Assert.AreEqual(0, Read<MemberKinds>("{}").Required);

        Compare(new MemberKinds { Required = 1, Field = 2 });
        Compare(new DerivedKinds { Required = 1, Field = 2, DerivedField = 3, DerivedProperty = 4 });
    }

    [TestMethod]
    public void Streams()
    {
        var values = Enumerable.Range(0, 10_000).ToArray();

        foreach (var bufferSize in new[] { -1, 0, 1, 1024 })
        {
            var serializer = new JsonDataSerializer(bufferSize);

            var stream = new MemoryStream();
            serializer.Serialize(values, stream);
            CollectionAssert.AreEqual(values, serializer.Deserialize<int[]>(new SlowStream(stream.ToArray())));
        }

        Assert.IsNull(s_serializer.Deserialize<string>(new MemoryStream([0xEF, 0xBB, 0xBF, (byte)' ', (byte)'\n'])));
        Assert.ThrowsExactly<DataSerializerException>(() => s_serializer.Deserialize<int>(new MemoryStream([0xEF, 0xBB, 0xBF])));
    }

    [TestMethod]
    public void Utf8Json_ArgumentChecks()
    {
        Assert.ThrowsExactly<ArgumentNullException>(() => s_serializer.SerializeTo(1, default(Utf8JsonWriter)));
        Assert.ThrowsExactly<ArgumentNullException>(() => ReadNullType());

        static object ReadNullType()
        {
            var reader = new Utf8JsonReader("1"u8);
            return s_serializer.DeserializeFrom(ref reader, type: null);
        }
    }

    [TestMethod]
    public void Utf8Json_Roundtrip()
    {
        var buffer = new ArrayBufferWriter<byte>();

        using (var writer = new Utf8JsonWriter(buffer, new JsonWriterOptions { Encoder = JavaScriptEncoder.Default }))
        {
            writer.WriteStartArray();
            s_serializer.SerializeTo(1.0, writer);
            s_serializer.SerializeTo<object>(new Person { Name = "<Bart>", Age = 21 }, writer);
            s_serializer.SerializeTo(default(Person), writer);
            writer.WriteEndArray();
        }

        Assert.AreEqual("""[1.0,{"contoso://entities/person/name":"\u003CBart\u003E","contoso://entities/person/age":21},null]""", Encoding.UTF8.GetString(buffer.WrittenSpan));

        var reader = new Utf8JsonReader(buffer.WrittenSpan);
        Assert.IsTrue(reader.Read());
        Assert.IsTrue(reader.Read());
        Assert.AreEqual(1.0, s_serializer.DeserializeFrom<double>(ref reader));
        Assert.IsTrue(reader.Read());
        Assert.AreEqual("<Bart>", ((Person)s_serializer.DeserializeFrom(ref reader, typeof(Person))).Name);
        Assert.AreEqual(JsonTokenType.EndObject, reader.TokenType);
        Assert.IsTrue(reader.Read());
        Assert.IsNull(s_serializer.DeserializeFrom<Person>(ref reader));
        Assert.IsTrue(reader.Read());
        Assert.AreEqual(JsonTokenType.EndArray, reader.TokenType);
    }

    [TestMethod]
    public void Utf8Json_Errors()
    {
        var cycle = new Node();
        cycle.Next = cycle;

        Assert.ThrowsExactly<DataSerializerException>(() => s_serializer.SerializeTo(cycle, new Utf8JsonWriter(new ArrayBufferWriter<byte>())));
        Assert.ThrowsExactly<DataSerializerException>(() => ReadInt32());
        Assert.ThrowsExactly<DataSerializerException>(() => ReadInt32AsObject());

        static int ReadInt32()
        {
            var reader = new Utf8JsonReader("\"x\""u8);
            return s_serializer.DeserializeFrom<int>(ref reader);
        }

        static object ReadInt32AsObject()
        {
            var reader = new Utf8JsonReader("\"x\""u8);
            return s_serializer.DeserializeFrom(ref reader, typeof(int));
        }
    }

    private static void Compare<T>(T value)
    {
        var json = Write(value);
        Assert.AreEqual(WriteOther(value), json);
        Assert.AreEqual(json, Write(Read<T>(json)));
    }

    private static void AssertRoundtrip<T>(T value, string json)
    {
        Assert.AreEqual(json, Write(value));
        Assert.AreEqual(json, WriteOther(value));
        Assert.AreEqual(json, Write(Read<T>(json)));
    }

    private static string Write<T>(T value)
    {
        var writer = new StringWriter();
        s_serializer.SerializeTo(value, writer);
        return writer.ToString();
    }

    private static T Read<T>(string json) => s_serializer.DeserializeFrom<T>(new StringReader(json));

    private static string WriteOther<T>(T value)
    {
        var writer = new StringWriter();
        s_serializer.SerializeTo(value, new Newtonsoft.Json.JsonTextWriter(writer));
        return writer.ToString();
    }

    private static T ReadOther<T>(string json) => s_serializer.DeserializeFrom<T>(new Newtonsoft.Json.JsonTextReader(new StringReader(json)));

    private static byte[] WriteStream<T>(T value)
    {
        var stream = new MemoryStream();
        s_serializer.Serialize(value, stream);
        return stream.ToArray();
    }

    private static T ReadStream<T>(byte[] json) => s_serializer.Deserialize<T>(new MemoryStream(json));

    private sealed class Node
    {
        [Mapping("next")]
        public Node Next { get; set; }
    }

    private sealed class ExpressionHolder
    {
        [Mapping("value")]
        public Expression Value { get; set; }
    }

    private sealed class CollectionHolder
    {
        [Mapping("values")]
        public ReadOnlyCollection<string> Values { get; set; }
    }

    private sealed class ExistingCollections
    {
        [Mapping("list")]
        public List<int> List { get; } = [0];

        [Mapping("map")]
        public Dictionary<string, int> Map { get; } = new() { ["a"] = 1 };

        [Mapping("settable")]
        public List<int> Settable { get; set; } = [0];
    }

    private class MemberKinds
    {
        [Mapping("private set")]
        public int PrivateSet { get; private set; }

        [Mapping("required")]
        public required int Required { get; set; }

        [Mapping("field")]
        public int Field;
    }

    private sealed class DerivedKinds : MemberKinds
    {
        [Mapping("derived property")]
        public int DerivedProperty { get; set; }

        [Mapping("derived field")]
        public int DerivedField;
    }

    private sealed class CustomList(IEnumerable<int> values) : List<int>(values);

    private sealed class Dynamic : DynamicObject;

    private sealed class CountingConverter : DataConverter
    {
        public ConcurrentDictionary<Type, int> Calls { get; } = new();

        public override bool TryCanConvert(Type fromType, out Type targetType)
        {
            Calls.AddOrUpdate(fromType, 1, (_, n) => n + 1);
            targetType = null;
            return false;
        }

        public override object ConvertTo(object value, Type sourceType, Type targetType) => throw new NotImplementedException();

        public override object ConvertFrom(object value, Type sourceType, Type targetType) => throw new NotImplementedException();
    }

    private sealed class BonsaiSerializer : IExpressionSerializer
    {
        public ExpressionSlim Lift(Expression expression) => throw new NotImplementedException();

        public Expression Reduce(ExpressionSlim expression) => throw new NotImplementedException();

        public string Serialize(ExpressionSlim expression) => throw new NotImplementedException();

        public ExpressionSlim Deserialize(string expression) => throw new NotImplementedException();
    }

    /// <summary>
    /// A stream that can't seek and that returns a few bytes at a time.
    /// </summary>
    private sealed class SlowStream(byte[] data) : MemoryStream(data)
    {
        public override bool CanSeek => false;

        public override int Read(byte[] buffer, int offset, int count) => base.Read(buffer, offset, Math.Min(count, 7));
    }
}
