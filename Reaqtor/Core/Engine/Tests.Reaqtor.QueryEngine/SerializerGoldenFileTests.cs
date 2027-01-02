// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.Expressions;

using Nuqleon.DataModel;

using Reaqtive;
using Reaqtive.Expressions;

using Reaqtor.QueryEngine;
using Reaqtor.Reactive.Expressions;

namespace Tests.Reaqtor.QueryEngine;

/// <summary>
/// Pins the bytes written by the query engine's serializer, for each version of the format.
/// </summary>
[TestClass]
public class SerializerGoldenFileTests
{
    private const string FileName = "Serializer.txt";

    /// <summary>
    /// The cases for which older versions, which used Newtonsoft.Json, wrote something else.
    /// </summary>
    private const string OldFileName = "Serializer.Old.txt";

    [TestMethod]
    public void GoldenFile_Write()
    {
        GoldenFile.AssertMatches(FileName, GetCases().Select(c => KeyValuePair.Create(c.Name, c.Write())), ignoreAssemblyVersions: true);
    }

    [TestMethod]
    public void GoldenFile_Read()
    {
        var golden = GoldenFile.Read(FileName);
        var old = GoldenFile.Read(OldFileName);

        foreach (var c in GetCases())
        {
            // NB: Writing the value again shows that reading did not lose anything. Do not compare with the golden file
            //     itself, because it can contain the assembly versions of another target framework.
            Assert.AreEqual(c.Write(), c.ReadAndWrite(golden[c.Name]), c.Name);

            if (old.TryGetValue(c.Name, out var oldText))
            {
                Assert.AreNotEqual(golden[c.Name], oldText, $"{c.Name} is no longer different. Remove it from {OldFileName}.");
                Assert.AreEqual(c.Write(), c.ReadAndWrite(oldText), c.Name);
            }
        }
    }

    private static IEnumerable<Case> GetCases()
    {
        foreach (var version in new[] { SerializerVersioning.v1, SerializerVersioning.v2 })
        {
            var serializer = new Serializer(DefaultExpressionPolicy.Instance, version);

            foreach (var c in GetCases(serializer, "v" + version.Major + " "))
            {
                yield return c;
            }
        }
    }

    private static IEnumerable<Case> GetCases(Serializer serializer, string prefix)
    {
        Case Create<T>(string name, T value) => new(prefix + name, () => Write(serializer, value), text => Write(serializer, Read<T>(serializer, text)));

        yield return Create("bool", true);
        yield return Create("char", 'c');
        yield return Create("int", 42);
        yield return Create("long", long.MinValue);
        yield return Create("double", 1.0);
        yield return Create("decimal", 4.95m);
        yield return Create("int? null", default(int?));
        yield return Create("string", "a\"\\\r\n\u00E9");
        yield return Create("string null", default(string));
        yield return Create("Uri", new Uri("test://foo/bar?baz=42"));
        yield return Create("Guid", Guid.Parse("0195cf68-14fc-491a-b4a8-9ded5419a386"));
        yield return Create("DateTime", new DateTime(2014, 7, 18, 12, 34, 4, DateTimeKind.Utc));
        yield return Create("DateTimeOffset", new DateTimeOffset(1983, 2, 11, 12, 34, 56, TimeSpan.FromHours(8)));
        yield return Create("TimeSpan", new TimeSpan(1, 2, 3, 4, 5));
        yield return Create("List<int>", new List<int> { 1, 2, 3 });
        yield return Create("HashSet<string>", new HashSet<string> { "b", "a" });
        yield return Create("Dictionary<string, object>", new Dictionary<string, object> { ["foo"] = 42L, ["bar"] = "qux" });
        yield return Create("entity", new Entity { Name = "Bart", Score = 1.0 });
        yield return Create<object>("object entity", new Entity { Name = "Bart", Score = 1.0 });

        foreach (var value in new object[]
        {
            true, 'c', (byte)1, (sbyte)-1, (short)-1, (ushort)1, 42, 42U, 42L, 42UL, 3.14F, 1.0, 3.14, 4.95m, "a\"\\\r\n\u00E9",
            new DateTime(1983, 2, 11, 12, 34, 56), new DateTimeOffset(1983, 2, 11, 12, 34, 56, TimeSpan.FromHours(8)), new TimeSpan(1, 2, 3, 4, 5),
            Guid.Parse("0195cf68-14fc-491a-b4a8-9ded5419a386"), new Uri("test://foo"), new[] { 1, 2 }, new Entity { Name = "Bart", Score = 1.0 },
        })
        {
            yield return Create<Expression>($"constant {value.GetType().Name} {(value is string ? "" : value is IFormattable f ? f.ToString(null, System.Globalization.CultureInfo.InvariantCulture) : "")}".TrimEnd(), Expression.Constant(value));
        }

        foreach (var (name, value) in new (string, Expression)[]
        {
            ("anonymous type", Expression.Constant(new { a = 1, b = "x", c = new { d = 1.0 } })),
            ("tuple", Expression.Constant(Tuple.Create(1, "x"))),
            ("enum", Expression.Constant(DayOfWeek.Friday)),
            ("int? null", Expression.Constant(null, typeof(int?))),
            ("int? 1", Expression.Constant(1, typeof(int?))),
            ("object int", Expression.Constant(1, typeof(object))),
            ("object double", Expression.Constant(1.0, typeof(object))),
            ("NaN", Expression.Constant(double.NaN)),
            ("small double", Expression.Constant(0.0001)),
            ("string non-ASCII", Expression.Constant("h\u00E9llo <&'> \u2603 \U0001F600 \u00A0 \u2028")),
            ("Type", Expression.Constant(typeof(int), typeof(Type))),
            ("CultureInfo", Expression.Constant(System.Globalization.CultureInfo.GetCultureInfo("en-GB"))),
            ("int[,]", Expression.Constant(new[,] { { 1, 2 }, { 3, 4 } })),
            ("List<Entity>", Expression.Constant(new List<Entity> { new() { Name = "Bart", Score = 1.0 }, null })),
            ("Dictionary<string, object>", Expression.Constant(new Dictionary<string, object> { ["a"] = 1, ["b"] = 1.0, ["c"] = "x", ["d"] = new[] { 1 } })),
            ("entity with expression", Expression.Constant(new EntityWithExpression { Value = x => x + 1 })),
            ("quoted subscribable", Expression.Constant(new QuotedSubscribable<int>(Subscribable.Empty<int>(), ((Expression<Func<ISubscribable<int>>>)(() => Subscribable.Empty<int>())).Body), typeof(ISubscribable<int>))),
            ("nested expression non-ASCII", Expression.Constant(Expression.Constant("h\u00E9llo \u0001 \u00A0 \U0001F600"), typeof(Expression))),
        })
        {
            yield return Create("constant " + name, value);
        }

        yield return Create<Expression>("constant null", Expression.Constant(null, typeof(string)));
        yield return Create<Expression>("lambda", (Expression<Func<int, string>>)(x => !(x > 0) ? ((long)x + 10).ToString() : "\\\t\r\n\f\b\"foo\""));
        yield return Create<Expression>("lambda anonymous type", (Expression<Func<int, int>>)(x => new { a = x, b = "x" }.a));
        yield return Create("quoted subscribable", new QuotedSubscribable<int>(Subscribable.Empty<int>(), ((Expression<Func<ISubscribable<int>>>)(() => Subscribable.Empty<int>())).Body));
    }

    private static string Write<T>(Serializer serializer, T value)
    {
        var stream = new MemoryStream();
        serializer.Serialize(value, stream);
        return GoldenFile.Encode(stream.ToArray());
    }

    private static T Read<T>(Serializer serializer, string text) => serializer.Deserialize<T>(new MemoryStream(GoldenFile.Decode(text)));

    private sealed record Case(string Name, Func<string> Write, Func<string, string> ReadAndWrite);

    public class EntityWithExpression
    {
        [Mapping("value")]
        public Expression<Func<int, int>> Value { get; set; }
    }

    public class Entity
    {
        [Mapping("name")]
        public string Name { get; set; }

        [Mapping("score")]
        public double Score { get; set; }
    }
}
