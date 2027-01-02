// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq.Expressions;
using System.Linq.Expressions.Bonsai.Serialization;
using System.Text;
using System.Text.Json;

using Nuqleon.DataModel.Serialization.Json;

using JsonConstantExpression = Nuqleon.Json.Expressions.ConstantExpression;
using JsonExpression = Nuqleon.Json.Expressions.Expression;

namespace Nuqleon.DataModel.Serialization.JsonTest;

/// <summary>
/// Tests for the parts of the data serializer that existing checkpoints and data model types depend on.
/// </summary>
[TestClass]
public class DataSerializerCompatibilityTests
{
    [TestMethod]
    public void Collections_WithPrivateMapping()
    {
        // NB: The member is not written, so a serializer that includes private members has to reject these.
        AssertPrivateMapping(new PrivateList { 1, 2 }, "[1,2]");
        AssertPrivateMapping(new DerivedPrivateList { 1, 2 }, "[1,2]");
        AssertPrivateMapping(new PrivateDictionary { ["a"] = 1 }, """{"a":1}""");
        AssertPrivateMapping(new PrivateReadOnlyCollection([1, 2]), "[1,2]");
        AssertPrivateMapping(new PrivateTuple(1), """{"Item1":1}""");

        static void AssertPrivateMapping<T>(T value, string json)
        {
            Assert.AreEqual(json, Write(CreateSerializer(includePrivate: false), value));

            var serializer = CreateSerializer(includePrivate: true);
            Assert.ThrowsExactly<NotSupportedException>(() => Write(serializer, value), typeof(T).ToString());
            Assert.ThrowsExactly<NotSupportedException>(() => Read<T>(serializer, json), typeof(T).ToString());
        }
    }

    [TestMethod]
    public void Indexers_WithMapping()
    {
        foreach (var includePrivate in new[] { false, true })
        {
            var serializer = CreateSerializer(includePrivate);

            // NB: Indexers have no single value, so they are ignored.
            var json = Write(serializer, new EntityWithIndexer { Value = 1 });
            Assert.AreEqual("""{"value":1}""", json);
            Assert.AreEqual(1, Read<EntityWithIndexer>(serializer, json).Value);
            Assert.AreEqual(1, Read<EntityWithIndexer>(serializer, """{"indexer":2,"value":1}""").Value);

            json = Write(serializer, new ListWithIndexer { 1, 2 });
            Assert.AreEqual("[1,2]", json);
            CollectionAssert.AreEqual(new[] { 1, 2 }, Read<ListWithIndexer>(serializer, json));
        }
    }

    [TestMethod]
    public void Expressions_SpecialCharacters()
    {
        // NB: Expressions are parsed and printed by Nuqleon.Json, which has to support the same strings.
        var text = new string([.. Enumerable.Range(0, 0xA1).Select(i => (char)i)]) + "\u2028\U0001F600";

        var serializer = DataSerializer.Create(new BonsaiExpressionSerializer(
            _ => value => JsonExpression.String((string)value),
            _ => json => ((JsonConstantExpression)json).Value,
            new Version(0, 9)));

        var json = Write<Expression>(serializer, Expression.Constant(text));
        Assert.AreEqual(text, ((ConstantExpression)Read<Expression>(serializer, json)).Value);

        json = json.Replace("\U0001F600", "\\uD83D\\uDE00", StringComparison.Ordinal);
        Assert.AreEqual(text, ((ConstantExpression)Read<Expression>(serializer, json)).Value);
    }

    [TestMethod]
    public void Utf8JsonReader_KeepsStringsThatLookLikeDates()
    {
        const string date = "2014-07-18T12:34:04Z";

        var serializer = (JsonDataSerializer)DataSerializer.Create();

        Assert.AreEqual(date, ReadUtf8<object>($"\"{date}\""));
        Assert.AreEqual(date, ReadUtf8<object[]>($"[\"{date}\"]")[0]);
        Assert.AreEqual(date, ReadUtf8<Dictionary<string, object>>($$"""{"a":"{{date}}"}""")["a"]);
        Assert.AreEqual(date, ReadUtf8<UntypedEntity>($$"""{"value":"{{date}}"}""").Value);
        Assert.AreEqual(42L, ReadUtf8<object>("42"));

        // NB: This does not affect members declared as a date, or other ways to read.
        var expected = new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc);
        Assert.AreEqual(expected, ReadUtf8<DateTime>($"\"{date}\""));
        Assert.AreEqual(expected, Read<UntypedEntity>(serializer, $$"""{"value":"{{date}}"}""").Value);
        Assert.AreEqual(expected, serializer.DeserializeFrom<object>(new StringReader($"\"{date}\"")));

        T ReadUtf8<T>(string json)
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            var result = serializer.DeserializeFrom<T>(ref reader);

            reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            Assert.IsInstanceOfType<T>(serializer.DeserializeFrom(ref reader, typeof(T)));

            return result;
        }
    }

    [TestMethod]
    public void Streams_Lengths()
    {
        var serializer = DataSerializer.Create();

        // NB: These are around the sizes of the buffers for reading.
        foreach (var length in new[] { 1, 15, 16, 127, 128, 1023, 1024, 1025, 16 * 1024, (64 * 1024) - 1, 64 * 1024, (64 * 1024) + 1, 200_000 })
        {
            foreach (var bom in new[] { "", "\uFEFF" })
            {
                var text = new string('x', Math.Max(0, length - bom.Length - 2));
                var bytes = Encoding.UTF8.GetBytes($"{bom}\"{text}\"");

                foreach (var stream in GetStreams(bytes))
                {
                    Assert.AreEqual(text, serializer.Deserialize<string>(stream), $"{length} {stream}");
                    Assert.IsTrue(stream.CanRead);
                    Assert.AreEqual(-1, stream.ReadByte());
                }
            }
        }
    }

    [TestMethod]
    public void Streams_LargeValue()
    {
        var serializer = DataSerializer.Create();

        var value = Enumerable.Range(0, 2_000).Select(i => new LargeEntity
        {
            Number = i / 8.0,
            Decimal = i * 1.10m,
            Date = new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc).AddTicks(i),
            Text = $"\u2603 \U0001F600 \"{i}\"",
            Untyped = i % 2 == 0 ? i : "text " + i.ToString(CultureInfo.InvariantCulture),
            Values = new ReadOnlyCollection<int?>([i, null]),
            Map = new Dictionary<string, object> { ["a"] = 1.0, ["b"] = null },
            Next = new LargeEntity { Number = double.NaN },
        }).ToList();

        var json = Write(serializer, value);
        Assert.IsGreaterThan(256 * 1024, json.Length);

        foreach (var stream in GetStreams(Encoding.UTF8.GetBytes("\uFEFF" + json)))
        {
            Assert.AreEqual(json, Write(serializer, serializer.Deserialize<List<LargeEntity>>(stream)), stream.ToString());
            Assert.IsTrue(stream.CanRead);
        }

        foreach (var stream in GetStreams(Encoding.UTF8.GetBytes(json[..^1])))
        {
            Assert.ThrowsExactly<DataSerializerException>(() => serializer.Deserialize<List<LargeEntity>>(stream), stream.ToString());
        }

#if SYSTEM_TEXT_JSON
        foreach (var stream in GetStreams(Encoding.UTF8.GetBytes(json + " 1")))
        {
            Assert.ThrowsExactly<DataSerializerException>(() => serializer.Deserialize<List<LargeEntity>>(stream), stream.ToString());
        }
#endif
    }

    [TestMethod]
    public void Streams_LargeValue_ReadsIncrementally()
    {
        // NB: The text of a large value should not be in memory as a whole, in addition to the value.
        var bytes = Encoding.UTF8.GetBytes("[" + string.Join(",", Enumerable.Repeat("""{"value":1}""", 20_000)) + "]");

        foreach (var canSeek in new[] { false, true })
        {
            CountedEntity.Count = 0;

            var countAtEnd = 0;
            var stream = new ChunkedStream(bytes, 4096, canSeek) { OnLastRead = () => countAtEnd = CountedEntity.Count };

            Assert.HasCount(20_000, DataSerializer.Create().Deserialize<List<CountedEntity>>(stream));
            Assert.IsGreaterThan(10_000, countAtEnd);
        }
    }

    [TestMethod]
    public void Streams_Empty()
    {
        var serializer = DataSerializer.Create();

        foreach (var bom in new[] { "", "\uFEFF" })
        {
            foreach (var length in new[] { 0, 1, 1024, 5_000, 100_000 })
            {
                var space = bom + new string(' ', length);

                foreach (var stream in GetStreams(Encoding.UTF8.GetBytes(space)))
                {
                    Assert.IsNull(serializer.Deserialize<Person>(stream));
                }

                foreach (var stream in GetStreams(Encoding.UTF8.GetBytes(space)))
                {
                    Assert.ThrowsExactly<DataSerializerException>(() => serializer.Deserialize<int>(stream));
                }

                foreach (var stream in GetStreams(Encoding.UTF8.GetBytes(space + "42" + new string('\n', length))))
                {
                    Assert.AreEqual(42, serializer.Deserialize<int>(stream));
                }
            }
        }
    }

#pragma warning disable 618 // Deprecated
    private static DataSerializer CreateSerializer(bool includePrivate) => DataSerializer.Create(_ => null, _ => null, includePrivate);
#pragma warning restore 618

    private static string Write<T>(DataSerializer serializer, T value)
    {
        // NB: Start after the first byte, like in a checkpoint, so there is no byte order mark.
        var stream = new MemoryStream();
        stream.WriteByte(0);
        serializer.Serialize(value, stream);
        return Encoding.UTF8.GetString(stream.ToArray(), 1, (int)stream.Length - 1);
    }

    private static T Read<T>(DataSerializer serializer, string json) => serializer.Deserialize<T>(new MemoryStream(Encoding.UTF8.GetBytes(json)));

    private static IEnumerable<Stream> GetStreams(byte[] bytes)
    {
        yield return new MemoryStream(bytes);
        yield return new MemoryStream([0, .. bytes]) { Position = 1 };
        yield return new ChunkedStream(bytes, int.MaxValue, canSeek: false);
        yield return new ChunkedStream(bytes, 1, canSeek: false);
        yield return new ChunkedStream(bytes, 4095, canSeek: true);
    }

    /// <summary>
    /// A stream that returns a limited number of bytes at a time.
    /// </summary>
    private sealed class ChunkedStream(byte[] bytes, int chunkSize, bool canSeek) : MemoryStream(bytes)
    {
        public Action OnLastRead { get; init; }

        public override bool CanSeek => canSeek;

        public override long Length => canSeek ? base.Length : throw new NotSupportedException();

        public override int Read(byte[] buffer, int offset, int count)
        {
            var read = base.Read(buffer, offset, Math.Min(count, chunkSize));

            if (read > 0 && base.Position == base.Length)
            {
                OnLastRead?.Invoke();
            }

            return read;
        }

        public override string ToString() => $"{chunkSize} {canSeek}";
    }

#pragma warning disable IDE0051 // Remove unused private member (private members with a mapping are the point of these types)
    private class PrivateList : List<int>
    {
        [Mapping("private")]
        private int Private { get; set; }
    }

    private sealed class DerivedPrivateList : PrivateList;

    private sealed class PrivateDictionary : Dictionary<string, int>
    {
        [Mapping("private")]
        private int Private { get; set; }
    }

    private sealed class PrivateReadOnlyCollection(IList<int> values) : ReadOnlyCollection<int>(values)
    {
        [Mapping("private")]
        private int Private { get; set; }
    }

    private sealed class PrivateTuple(int item1) : Tuple<int>(item1)
    {
        [Mapping("private")]
        private int Private { get; set; }
    }
#pragma warning restore IDE0051

    private sealed class EntityWithIndexer
    {
        [Mapping("value")]
        public int Value { get; set; }

        [Mapping("indexer")]
        public int this[int index]
        {
            get => index;
            set => Value = value;
        }
    }

    private sealed class ListWithIndexer : List<int>
    {
        [Mapping("indexer")]
        public int this[string index] => index.Length;
    }

    private sealed class UntypedEntity
    {
        [Mapping("value")]
        public object Value { get; set; }
    }

    private sealed class CountedEntity
    {
        public CountedEntity() => Count++;

        public static int Count { get; set; }

        [Mapping("value")]
        public int Value { get; set; }
    }

    private sealed class LargeEntity
    {
        [Mapping("number")]
        public double Number { get; set; }

        [Mapping("decimal")]
        public decimal Decimal { get; set; }

        [Mapping("date")]
        public DateTime Date { get; set; }

        [Mapping("text")]
        public string Text { get; set; }

        [Mapping("untyped")]
        public object Untyped { get; set; }

        [Mapping("values")]
        public ReadOnlyCollection<int?> Values { get; set; }

        [Mapping("map")]
        public Dictionary<string, object> Map { get; set; }

        [Mapping("next")]
        public LargeEntity Next { get; set; }
    }
}
