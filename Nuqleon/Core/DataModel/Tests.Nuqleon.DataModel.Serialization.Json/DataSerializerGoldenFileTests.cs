// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Numerics;
using System.Text;

using Nuqleon.DataModel.Serialization.Json;

using Tests;

namespace Nuqleon.DataModel.Serialization.JsonTest;

/// <summary>
/// Pins the JSON written by the data serializer, and what it accepts when reading. Query engine checkpoints contain
/// this JSON, so a change to these tests can mean that existing state no longer loads.
/// </summary>
[TestClass]
public class DataSerializerGoldenFileTests
{
    private const string FileName = "DataSerializer.txt";

    /// <summary>
    /// The cases for which the implementation using System.Text.Json writes something else.
    /// </summary>
    private const string DifferencesFileName = "DataSerializer.SystemTextJson.txt";

    private static readonly bool s_isSystemTextJson =
#if SYSTEM_TEXT_JSON
        true;
#else
        false;
#endif

    private const string Throws = "throws NotSupportedException";

    [TestMethod]
    public void GoldenFile_Write()
    {
        var actual = GetCases().ToDictionary(c => c.Name, c => TryWrite(c.Write));

        if (s_isSystemTextJson)
        {
            var golden = GoldenFile.Read(FileName);
            var differences = GoldenFile.Read(DifferencesFileName);

            foreach (var name in differences.Keys)
            {
                Assert.AreNotEqual(golden[name], actual[name], $"{name} is no longer different. Remove it from {DifferencesFileName}.");
            }

            GoldenFile.AssertMatches(DifferencesFileName, actual.Where(kv => differences.ContainsKey(kv.Key)));
            actual = actual.ToDictionary(kv => kv.Key, kv => differences.ContainsKey(kv.Key) ? golden[kv.Key] : kv.Value);
        }

        GoldenFile.AssertMatches(FileName, actual);

        static string TryWrite(Func<string> write)
        {
            try
            {
                return write();
            }
            catch (NotSupportedException)
            {
                return Throws;
            }
        }
    }

    [TestMethod]
    public void GoldenFile_Read()
    {
        var golden = GoldenFile.Read(FileName);
        var differences = GoldenFile.Read(DifferencesFileName);

        foreach (var c in GetCases())
        {
            var json = golden[c.Name];
            var other = differences.GetValueOrDefault(c.Name, json);

            if (c.ReadThrows)
            {
                Assert.ThrowsExactly<DataSerializerException>(() => c.ReadAndWrite(json), c.Name);
            }
            else
            {
                // NB: Writing the value again shows that reading did not lose anything. Some cases do lose something, and
                //     specify what is left. Both implementations have to read what the other one writes, so nodes in a
                //     cluster can be upgraded, and rolled back, one at a time.
                var expected = c.ReadsAs ?? (s_isSystemTextJson ? other : json);
                Assert.AreEqual(expected, c.ReadAndWrite(json), c.Name);

                if (other != Throws)
                {
                    Assert.AreEqual(expected, c.ReadAndWrite(other), c.Name);
                }
            }
        }
    }

    [TestMethod]
    public void ByteOrderMark()
    {
        var serializer = DataSerializer.Create();

        // NB: Values in a checkpoint follow other data, so they have no byte order mark.
        var stream = new MemoryStream();
        serializer.Serialize(42, stream);
        CollectionAssert.AreEqual(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'4', (byte)'2' }, stream.ToArray());

        stream = new MemoryStream();
        stream.WriteByte(0);
        serializer.Serialize(42, stream);
        CollectionAssert.AreEqual(new byte[] { 0, (byte)'4', (byte)'2' }, stream.ToArray());

        Assert.AreEqual(42, serializer.Deserialize<int>(new MemoryStream([0xEF, 0xBB, 0xBF, (byte)'4', (byte)'2'])));
        Assert.AreEqual(42, serializer.Deserialize<int>(new MemoryStream([(byte)'4', (byte)'2'])));
    }

    [TestMethod]
    public void Read_Untyped()
    {
        Assert.AreEqual(42L, Read<object>("42"));
        Assert.AreEqual(1.0, Read<object>("1.0"));
        Assert.AreEqual(BigInteger.Parse("18446744073709551615", CultureInfo.InvariantCulture), Read<object>("18446744073709551615"));
        Assert.AreEqual("s", Read<object>("\"s\""));
        Assert.IsTrue((bool)Read<object>("true"));
        Assert.IsNull(Read<object>("null"));

        // NB: Text that looks like a date becomes a date.
        Assert.AreEqual(new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc), Read<object>("\"2014-07-18T12:34:04Z\""));
    }

    [TestMethod]
    public void Read_Lenient()
    {
        Assert.IsNull(Read<Person>(""));
        Assert.IsNull(Read<int?>(""));

        // NB: Unknown names are ignored, and the last duplicate wins.
        Assert.AreEqual(21, Read<Person>(/*lang=json,strict*/ """{"unknown":{"x":[1]},"contoso://entities/person/age":21}""").Age);
        Assert.AreEqual(21, Read<Person>(/*lang=json,strict*/ """{"contoso://entities/person/age":1,"contoso://entities/person/age":21}""").Age);
    }

    [TestMethod]
    public void Read_NotWrittenBySerializer()
    {
        // NB: The serializer does not write JSON like this. The implementation using System.Text.Json is strict.
        AssertRead("\"42\"", 42);
        AssertRead("/* comment */ 42", 42);
        AssertRead("1 2", 1);
        AssertRead("\"EnumValue2\"", EnumInt.EnumValue2);

        if (s_isSystemTextJson)
        {
            Assert.ThrowsExactly<DataSerializerException>(() => Read<int[]>("[1,2,]"));
            Assert.AreEqual(0, Read<Person>(/*lang=json,strict*/ """{"CONTOSO://entities/person/age":21}""").Age);
        }
        else
        {
            CollectionAssert.AreEqual(new[] { 1, 2 }, Read<int[]>("[1,2,]"));
            Assert.AreEqual(21, Read<Person>(/*lang=json,strict*/ """{"CONTOSO://entities/person/age":21}""").Age);
        }

        static void AssertRead<T>(string json, T expected)
        {
            if (s_isSystemTextJson)
            {
                Assert.ThrowsExactly<DataSerializerException>(() => Read<T>(json), json);
            }
            else
            {
                Assert.AreEqual(expected, Read<T>(json), json);
            }
        }
    }

    [TestMethod]
    public void Read_Invalid()
    {
        foreach (var json in new[] { "", "null", "\"x\"", "{", "[1" })
        {
            Assert.ThrowsExactly<DataSerializerException>(() => Read<int>(json), json);
        }
    }

    [TestMethod]
    public void Write_Unsupported()
    {
        // NB: These are contract errors, which are not wrapped.
        Assert.ThrowsExactly<NotSupportedException>(() => Write(new Dictionary<int, int> { [1] = 2 }));
        Assert.ThrowsExactly<NotSupportedException>(() => Write(new DuplicateMappingClass()));
        Assert.ThrowsExactly<NotSupportedException>(() => Write(new ListWithMapping()));

        var cycle = new Node();
        cycle.Next = cycle;
        Assert.ThrowsExactly<DataSerializerException>(() => Write(cycle));
    }

    private static IEnumerable<Case> GetCases()
    {
        yield return Case.Create("bool", true);
        yield return Case.Create("char", 'a');
        yield return Case.Create("char NUL", '\0');
        yield return Case.Create("char non-ASCII", '\u00E9');
        yield return Case.Create("byte max", byte.MaxValue);
        yield return Case.Create("sbyte min", sbyte.MinValue);
        yield return Case.Create("short min", short.MinValue);
        yield return Case.Create("ushort max", ushort.MaxValue);
        yield return Case.Create("int min", int.MinValue);
        yield return Case.Create("uint max", uint.MaxValue);
        yield return Case.Create("long min", long.MinValue);
        yield return Case.Create("long max", long.MaxValue);
        yield return Case.Create("ulong max", ulong.MaxValue);

        foreach (var value in new[] { 0.0f, -0.0f, 1.0f, 0.1f, 3.14f, 1e20f, 1e-7f, float.MinValue, float.MaxValue, float.Epsilon, float.NaN, float.PositiveInfinity, float.NegativeInfinity })
        {
            yield return Case.Create("float " + value.ToString("R", CultureInfo.InvariantCulture), value);
        }

        foreach (var value in new[] { 0.0, -0.0, 1.0, 0.1 + 0.2, 3.14, 1e15, 1e16, 1e20, 1e-5, 1e-7, 123456789012345678.0, double.MinValue, double.MaxValue, double.Epsilon, double.NaN, double.PositiveInfinity, double.NegativeInfinity })
        {
            yield return Case.Create("double " + value.ToString("R", CultureInfo.InvariantCulture), value);
        }

        foreach (var value in new[] { 0m, 5m, 5.00m, 4.95m, 1e-28m, 0.1234567890123456789012345678m, decimal.MinValue, decimal.MaxValue })
        {
            yield return Case.Create("decimal " + value.ToString(CultureInfo.InvariantCulture), value);
        }

        yield return Case.Create("int? null", default(int?));
        yield return Case.Create("int? 1", (int?)1);

        yield return Case.Create("string null", default(string));
        yield return Case.Create("string empty", "");
        yield return Case.Create("string controls", new string([.. Enumerable.Range(0, 0x20).Select(i => (char)i), '\u007F', '\u0085']));
        yield return Case.Create("string ASCII", new string([.. Enumerable.Range(0x20, 0x5F).Select(i => (char)i)]));
        yield return Case.Create("string non-ASCII", "h\u00E9llo \u2603 \U0001F600 \u00A0 \uFEFF");
        yield return Case.Create("string line separators", "\u2028\u2029");
        yield return Case.Create("string like a date", "2014-07-18T12:34:04.7389871-07:00");

        yield return Case.Create("Guid", Guid.Parse("0195cf68-14fc-491a-b4a8-9ded5419a386"));
        yield return Case.Create("Uri null", default(Uri));

        foreach (var value in new[] { "http://www.example.com", "reactor://example.com/xs ys", "reactor://example.com/xs%20ys", "reactor://example.com/xs?a=b&c=d#e", "http://ex\u00E4mple.com/\u00FC", "a/b c" })
        {
            yield return Case.Create("Uri " + value, new Uri(value, UriKind.RelativeOrAbsolute));
        }

        // NB: Local times are left out because their text depends on the time zone of the computer.
        yield return Case.Create("DateTime UTC", new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc));
        yield return Case.Create("DateTime UTC ms", new DateTime(2014, 7, 18, 12, 34, 4, 500, DateTimeKind.Utc));
        yield return Case.Create("DateTime UTC ticks", new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc).AddTicks(7389871));
        yield return Case.Create("DateTime unspecified", new DateTime(1983, 2, 11, 12, 34, 56));
        yield return Case.Create("DateTime min", DateTime.MinValue);
        yield return Case.Create("DateTime max", DateTime.MaxValue);
        yield return Case.Create("DateTimeOffset +8", new DateTimeOffset(1983, 2, 11, 12, 34, 56, TimeSpan.FromHours(8)));
        yield return Case.Create("DateTimeOffset -7 ticks", new DateTimeOffset(2014, 7, 18, 12, 34, 4, TimeSpan.FromHours(-7)).AddTicks(7399882));
        yield return Case.Create("DateTimeOffset UTC", new DateTimeOffset(100, TimeSpan.Zero));
        yield return Case.Create("DateTimeOffset min", DateTimeOffset.MinValue);
        yield return Case.Create("DateTimeOffset max", DateTimeOffset.MaxValue);

        foreach (var value in new[] { TimeSpan.Zero, TimeSpan.FromTicks(50), TimeSpan.FromTicks(-50), new TimeSpan(2, 3, 4), new TimeSpan(1, 2, 3, 4, 5), TimeSpan.MinValue, TimeSpan.MaxValue })
        {
            yield return Case.Create("TimeSpan " + value.ToString("c", CultureInfo.InvariantCulture), value);
        }

        yield return Case.Create("DateOnly", new DateOnly(2020, 1, 2));
        yield return Case.Create("TimeOnly", new TimeOnly(1, 2, 3, 4));

        yield return Case.Create("enum byte", EnumByte.EnumValue2);
        yield return Case.Create("enum long", EnumLong.EnumValue2);
        yield return Case.Create("enum undefined", (EnumInt)13);
        yield return Case.Create("enum ulong max", (EnumUlong)ulong.MaxValue, readThrows: !s_isSystemTextJson);

        yield return Case.Create("byte[]", new byte[] { 0, 1, 2, 254, 255 });
        yield return Case.Create("byte[] empty", Array.Empty<byte>());
        yield return Case.Create("sbyte[]", new sbyte[] { -1, 2 });
        yield return Case.Create("char[]", new[] { 'a', 'b' });
        yield return Case.Create("int[]", new[] { 1, 2, 3 });
        yield return Case.Create("int[] empty", Array.Empty<int>());
        yield return Case.Create("int[][]", new[] { new[] { 1 }, [2, 3], null });
        yield return Case.Create("int[,]", new[,] { { 1, 2 }, { 3, 4 } });
        yield return Case.Create("double[]", new[] { 1.0, 2.5, double.NaN });
        yield return Case.Create("List<string>", new List<string> { "a", null, "c" });
        yield return Case.Create("HashSet<int>", new HashSet<int> { 3, 1 });
        yield return Case.Create("Queue<int>", new Queue<int>([1, 2, 3]));
        yield return Case.Create("Stack<int>", new Stack<int>([1, 2, 3]), readsAs: "[1,2,3]");
        yield return Case.Create("LinkedList<int>", new LinkedList<int>([1, 2]));
        yield return Case.Create("ReadOnlyCollection<int>", new ReadOnlyCollection<int>([1, 2]));
        yield return Case.Create("ImmutableArray<int>", ImmutableArray.Create(1, 2));
        yield return Case.Create("ImmutableList<int>", ImmutableList.Create(1, 2));
        yield return Case.Create("IEnumerable<bool>", (IEnumerable<bool>)[true, false]);
        yield return Case.Create("IList<int>", (IList<int>)[1]);
        yield return Case.Create("IReadOnlyList<int>", (IReadOnlyList<int>)[1]);
        yield return Case.Create("ISet<int>", (ISet<int>)new HashSet<int> { 1 });
        yield return Case.Create("Dictionary<string, int>", new Dictionary<string, int> { ["a"] = 1, ["B c"] = 2, [""] = 3 });
        yield return Case.Create("SortedDictionary<string, int>", new SortedDictionary<string, int>(StringComparer.Ordinal) { ["b"] = 1, ["a"] = 2 });
        yield return Case.Create("ConcurrentDictionary<string, int>", new ConcurrentDictionary<string, int> { ["a"] = 1 });
        yield return Case.Create("KeyValuePair<string, int>", KeyValuePair.Create("k", 1));

        yield return Case.Create("Dictionary<string, object>", new Dictionary<string, object>
        {
            ["int"] = 42,
            ["long"] = 1L << 40,
            ["ulong"] = ulong.MaxValue,
            ["double whole"] = 1.0,
            ["double"] = 2.5,
            ["float"] = 1f,
            ["string"] = "x",
            ["date"] = new DateTime(2014, 7, 18, 0, 0, 0, DateTimeKind.Utc),
            ["null"] = null,
            ["bool"] = true,
            ["array"] = new object[] { 1, 1.0, "a" },
            ["nested"] = new Dictionary<string, object> { ["x"] = 1.0 },
            ["entity"] = new Person { Name = "Bart", Age = 21 },
        });
        yield return Case.Create<object>("object int", 42);
        yield return Case.Create<object>("object double", 1.0);
        yield return Case.Create<object>("object entity", new Person { Name = "Bart", Age = 21 });
        yield return Case.Create("object[]", new object[] { 1, 1.0, 5m, "s", null, new() });

        yield return Case.Create("entity null", default(Person));
        yield return Case.Create("entity", new Person { Name = "Bart", Age = 21 });
        yield return Case.Create("entity no mapping", new EmptyClass { NotSerializable = 1 });
        yield return Case.Create("entity recursive", RecursiveClass.Create());
        yield return Case.Create("entity collections", CollectionsClass.Create());
        yield return Case.Create("entity nested", new NestedClass { Serializable = 1, TypeFlat = CreateFlatClass(new FlatClass()) });
        yield return Case.Create("entity inherited", CreateFlatClass(new InheritedClass { TypeInt = 7 }));
        yield return Case.Create("entity fields first", new FieldsAndProperties { Property = 1, Field = 2 });
        yield return Case.Create("entity get-only", new GetOnly("x", 1));
        yield return Case.Create("entity runtime type", (Person)new DerivedPerson { Name = "Bart", Age = 21, Extra = 7 }, readsAs: """{"contoso://entities/person/name":"Bart","contoso://entities/person/age":21}""");
        yield return Case.Create("entity member runtime type", new PersonContainer { Person = new DerivedPerson { Name = "Bart", Age = 21, Extra = 7 } }, readsAs: """{"person":{"contoso://entities/person/name":"Bart","contoso://entities/person/age":21}}""");
#pragma warning disable 618 // Deprecated
        yield return Case.Create("entity private members", new PrivateMembers(1, 2), DataSerializer.Create(e => null, _ => null, includePrivate: true));
#pragma warning restore 618

        yield return Case.Create("anonymous", new { a = 1, b = "x", c = new { d = 1.0 } });
        yield return Case.Create("tuple", Tuple.Create(1, "a", new Person { Name = "Bart", Age = 21 }));
        yield return Case.Create("tuple nested", Tuple.Create(1, 2, 3, 4, 5, 6, 7, Tuple.Create(8)));
        yield return Case.Create("tuple derived", new TupleClass(1) { Property = 2 });

        // NB: These are not data model types, but operator state can hold them.
        yield return Case.Create("BigInteger", BigInteger.Parse("123456789012345678901234567890", CultureInfo.InvariantCulture));
        yield return Case.Create("Version", new Version(1, 2, 3, 4));
        yield return Case.Create("CultureInfo", CultureInfo.GetCultureInfo("en-GB"));
        yield return Case.Create("Half", (Half)1.5);
        yield return Case.Create("Int128", (Int128)5);
    }

    private static T CreateFlatClass<T>(T value)
        where T : FlatClass
    {
        value.TypeBool = true;
        value.TypeShort = -1;
        value.TypeLong = 1L << 40;
        value.TypeUlong = ulong.MaxValue;
        value.TypeString = "a\"b";
        value.TypeFloat = 0.5f;
        value.TypeDouble = 1.0;
        value.TypeDateTime = new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc);
        value.TypeUri = new Uri("contoso://entities/flat");
        value.TypeDateTimeOffset = new DateTimeOffset(2014, 7, 18, 12, 34, 4, TimeSpan.FromHours(1));
        value.TypeTimeSpan = new TimeSpan(1, 2, 3, 4, 5);
        value.TypeGuid = Guid.Parse("0195cf68-14fc-491a-b4a8-9ded5419a386");
        value.TypeIEnumerableBool = [true, false];
        value.TypeArrayBool = [];
        value.TypeEnumInt = EnumInt.EnumValue2;
        return value;
    }

    private static string Write<T>(T value) => Write(DataSerializer.Create(), value);

    private static string Write<T>(DataSerializer serializer, T value)
    {
        // NB: Start after the first byte, like in a checkpoint, so there is no byte order mark.
        var stream = new MemoryStream();
        stream.WriteByte(0);
        serializer.Serialize(value, stream);
        return new UTF8Encoding(false, throwOnInvalidBytes: true).GetString(stream.ToArray(), 1, (int)stream.Length - 1);
    }

    private static T Read<T>(string json) => Read<T>(DataSerializer.Create(), json);

    private static T Read<T>(DataSerializer serializer, string json) => serializer.Deserialize<T>(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    /// <summary>
    /// A case in the golden file.
    /// </summary>
    /// <param name="Name">The name of the case.</param>
    /// <param name="Write">Writes the value.</param>
    /// <param name="ReadAndWrite">Reads the specified JSON, and writes the result.</param>
    /// <param name="ReadsAs">The JSON for the result of reading, if reading does not restore the value.</param>
    /// <param name="ReadThrows">Indicates whether the JSON can't be read.</param>
    private sealed record Case(string Name, Func<string> Write, Func<string, string> ReadAndWrite, string ReadsAs, bool ReadThrows)
    {
        public static Case Create<T>(string name, T value, string readsAs = null, bool readThrows = false) => Create(name, value, DataSerializer.Create(), readsAs, readThrows);

        public static Case Create<T>(string name, T value, DataSerializer serializer, string readsAs = null, bool readThrows = false) => new(
            name,
            () => DataSerializerGoldenFileTests.Write(serializer, value),
            json => DataSerializerGoldenFileTests.Write(serializer, Read<T>(serializer, json)),
            readsAs,
            readThrows);
    }

    private class DerivedPerson : Person
    {
        [Mapping("contoso://entities/person/extra")]
        public int Extra { get; set; }
    }

    private class PersonContainer
    {
        [Mapping("person")]
        public Person Person { get; set; }
    }

    private class FieldsAndProperties
    {
        [Mapping("property")]
        public int Property { get; set; }

        [Mapping("field")]
        public int Field;
    }

    private class Node
    {
        [Mapping("next")]
        public Node Next { get; set; }
    }

    private class GetOnly
    {
        public GetOnly([Mapping("name")] string name, [Mapping("age")] int age) => (Name, Age) = (name, age);

        [Mapping("name")]
        public string Name { get; }

        [Mapping("age")]
        public int Age { get; }
    }

    private class PrivateMembers
    {
#pragma warning disable IDE0032, IDE0044 // Use auto property, make field readonly (a private field is the point of this type)
        [Mapping("field")]
        private int _field;
#pragma warning restore IDE0032, IDE0044

        public PrivateMembers()
        {
        }

        public PrivateMembers(int field, int property) => (_field, Property) = (field, property);

        [Mapping("property")]
        private int Property { get; set; }

        public int Sum => _field + Property;
    }
}
