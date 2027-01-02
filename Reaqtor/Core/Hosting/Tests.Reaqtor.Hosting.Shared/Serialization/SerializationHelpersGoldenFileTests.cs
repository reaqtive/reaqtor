// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.Expressions;

using Nuqleon.DataModel;

using Reaqtor.Hosting.Shared.Serialization;

namespace Tests.Microsoft.Hosting.Shared.Serialization;

/// <summary>
/// Pins the bytes that clients and services exchange.
/// </summary>
[TestClass]
public class SerializationHelpersGoldenFileTests
{
    private const string FileName = "SerializationHelpers.txt";

    /// <summary>
    /// The cases for which older versions, which used Newtonsoft.Json, wrote something else.
    /// </summary>
    private const string OldFileName = "SerializationHelpers.Old.txt";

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
        foreach (var c in GetCases(new SerializationHelpers(), "default "))
        {
            yield return c;
        }

        // NB: This changes entity types to structural types, so the result of reading has other types. Writing it gives the
        //     same text.
        var client = new ClientSerializationHelpers();

        foreach (var (name, expression) in GetExpressions())
        {
            yield return new Case("client " + name, () => Write(client, expression), text =>
            {
                var result = Read<Expression>(client, text);

                if (name == "constant anonymous type")
                {
                    // NB: The type of the result is not an anonymous type, so writing it gives another description of the type.
                    AssertAnonymousValue(((ConstantExpression)result).Value);
                    return Write(client, expression);
                }

                return Write(client, result);
            });
        }

        static void AssertAnonymousValue(object value)
        {
            var type = value.GetType();

            Assert.HasCount(2, type.GetProperties());
            Assert.AreEqual(1, type.GetProperty("a").GetValue(value));
            Assert.AreEqual("x", type.GetProperty("b").GetValue(value));
        }
    }

    private static IEnumerable<Case> GetCases(SerializationHelpers helpers, string prefix)
    {
        Case Create<T>(string name, T value) => new(prefix + name, () => Write(helpers, value), text => Write(helpers, Read<T>(helpers, text)));

        yield return Create("int", 42);
        yield return Create("double", 1.0);
        yield return Create("string", "a\"\\\r\n\u00E9");
        yield return Create("string null", default(string));
        yield return Create("Uri", new Uri("test://foo/bar?baz=42"));
        yield return Create("List<int>", new List<int> { 1, 2, 3 });
        yield return Create("entity", CreateEntity());
        yield return Create<object>("object entity", CreateEntity());
        yield return Create("entity with expression", new EntityWithExpression { Value = x => x + 1 });

        foreach (var (name, expression) in GetExpressions())
        {
            yield return Create(name, expression);
        }
    }

    private static IEnumerable<(string Name, Expression Expression)> GetExpressions()
    {
        foreach (var value in new object[]
        {
            true, 'c', (byte)1, (sbyte)-1, (short)-1, (ushort)1, 42, 42U, 42L, 42UL, 3.14F, 1.0, 4.95m, "a\"\\\r\n\u00E9",
            new DateTime(1983, 2, 11, 12, 34, 56), new DateTimeOffset(1983, 2, 11, 12, 34, 56, TimeSpan.FromHours(8)), new TimeSpan(1, 2, 3, 4, 5),
            Guid.Parse("0195cf68-14fc-491a-b4a8-9ded5419a386"), new Uri("test://foo"), new[] { 1, 2 }, CreateEntity(),
        })
        {
            yield return ("constant " + value.GetType().Name, Expression.Constant(value));
        }

        yield return ("constant null", Expression.Constant(null, typeof(string)));
        yield return ("constant int? null", Expression.Constant(null, typeof(int?)));
        yield return ("constant int? 1", Expression.Constant(1, typeof(int?)));
        yield return ("constant object double", Expression.Constant(1.0, typeof(object)));
        yield return ("constant enum", Expression.Constant(DayOfWeek.Friday));
        yield return ("constant NaN", Expression.Constant(double.NaN));
        yield return ("constant string non-ASCII", Expression.Constant("h\u00E9llo <&'> \u2603 \U0001F600 \u00A0 \u2028"));
        yield return ("constant tuple", Expression.Constant(Tuple.Create(1, "x")));
        yield return ("constant anonymous type", Expression.Constant(new { a = 1, b = "x" }));
        yield return ("constant List<Entity>", Expression.Constant(new List<Entity> { CreateEntity(), null }));
        yield return ("constant IEnumerable<int>", Expression.Constant(new[] { 1, 2 }, typeof(IEnumerable<int>)));
        yield return ("constant entity with expression", Expression.Constant(new EntityWithExpression { Value = x => x + 1 }));
        yield return ("lambda", (Expression<Func<int, string>>)(x => !(x > 0) ? ((long)x + 10).ToString() : "\\\t\r\n\f\b\"foo\""));
        yield return ("lambda entity", (Expression<Func<Entity, bool>>)(e => e.Name == "Bart" && e.Score > 0.5));
    }

    private static Entity CreateEntity() => new() { Name = "Bart", Score = 1.0 };

    private static string Write<T>(SerializationHelpers helpers, T value) => GoldenFile.Encode(helpers.ToBytes(value));

    private static T Read<T>(SerializationHelpers helpers, string text) => helpers.Deserialize<T>(GoldenFile.Decode(text));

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
