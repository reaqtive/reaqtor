// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.CompilerServices;
using System.Linq.Expressions;
using System.Memory;
using System.Reflection;

using Nuqleon.DataModel;

using Reaqtive;
using Reaqtive.Expressions;

using Reaqtor.QueryEngine;
using Reaqtor.Reactive.Expressions;

namespace Tests.Reaqtor.QueryEngine;

[TestClass]
public class SerializerTests
{
    [TestMethod]
    public void Serializer_Arguments()
    {
        var ex = Assert.ThrowsExactly<ArgumentNullException>(() => _ = new Serializer(null, new Version()));
        Assert.AreEqual("expressionPolicy", ex.ParamName);
        var ex2 = Assert.ThrowsExactly<ArgumentNullException>(() => _ = new Serializer(DefaultExpressionPolicy.Instance, null));
        Assert.AreEqual("version", ex2.ParamName);
    }

    [TestMethod]
    public void Serializer_UntypedRoundtrips()
    {
        var testCases = new object[]
        {
            null,
            true,
            false,
            byte.MaxValue,
            char.MaxValue,
            double.MinValue,
            short.MinValue,
            int.MinValue,
            long.MinValue,
            sbyte.MinValue,
            float.MinValue,
            ushort.MaxValue,
            uint.MaxValue,
            (ulong)long.MaxValue, // Note, Newtonsoft.Json does not support ulong values greater than this
            "\r\n\t\b\"The quick brown fox...\\\"",
            decimal.MaxValue,
            Guid.NewGuid(),
            TimeSpan.FromTicks(50),
            new DateTime(100),
            new DateTimeOffset(100, TimeSpan.Zero),
            new Uri("bar://foo/qux?baz=42"),
        };

        foreach (var testCase in testCases)
        {
            AssertRoundtrip(testCase);
        }
    }

    [TestMethod]
    public void Serializer_TypedRoundtrips()
    {
        AssertRoundtrip(Expression.Parameter(typeof(ISubscribable<int>), "foo"), new ExpressionEqualityComparer(() => new Comparator()));
        AssertRoundtrip<int?>(null);
        AssertRoundtrip<int?>(42);

        AssertRoundtrip<byte>(42);
        AssertRoundtrip<sbyte>(42);
        AssertRoundtrip<short>(42);
        AssertRoundtrip<ushort>(42);
        AssertRoundtrip<int>(42);
        AssertRoundtrip<uint>(42U);
        AssertRoundtrip<long>(42L);
        AssertRoundtrip<ulong>(42UL);
        AssertRoundtrip<float>(3.14F);
        AssertRoundtrip<double>(3.14D);
        AssertRoundtrip<decimal>(4.95M);
        AssertRoundtrip<bool>(true);
        AssertRoundtrip<char>('c');
        AssertRoundtrip<DateTime>(new DateTime(1983, 2, 11, 12, 34, 56));
        AssertRoundtrip<DateTimeOffset>(new DateTimeOffset(1983, 2, 11, 12, 34, 56, TimeSpan.FromHours(8)));
        AssertRoundtrip<TimeSpan>(new TimeSpan(1, 2, 3, 4, 5));
        AssertRoundtrip<Guid>(Guid.NewGuid());
        AssertRoundtrip<string>("bar");
        AssertRoundtrip<string>(null);
        AssertRoundtrip(new Uri("http://example.com"));
        AssertRoundtrip<Uri>(null);
    }

    [TestMethod]
    public void Serializer_TypedRoundtrips_ConstantExpression()
    {
        foreach (var o in new object[]
        {
            (byte)42,
            (sbyte)42,
            (short)42,
            (ushort)42,
            42,
            42U,
            42L,
            42UL,
            3.14F,
            3.14D,
            4.95M,
            true,
            'c',
            new DateTime(1983, 2, 11, 12, 34, 56),
            new DateTimeOffset(1983, 2, 11, 12, 34, 56, TimeSpan.FromHours(8)),
            new TimeSpan(1, 2, 3, 4, 5),
            Guid.NewGuid(),
            "bar",
            new Uri("http://example.com"),
        })
        {
            AssertRoundtrip(Expression.Constant(o), new ExpressionEqualityComparer());
        }
    }

    [TestMethod]
    public void Serializer_ConstantExpression_KeepsValue()
    {
        // NB: Expressions with these constants could not be saved or loaded, or lost digits, when using Newtonsoft.Json.
        foreach (var o in new object[]
        {
            1e20,
            double.MaxValue,
            double.Epsilon,
            float.MaxValue,
            ulong.MaxValue,
        })
        {
            AssertRoundtrip(Expression.Constant(o), new ExpressionEqualityComparer());
        }

        // NB: Version 1 still uses Newtonsoft.Json for the JSON around the constant, which reads this as a double.
        AssertRoundtrip(Expression.Constant(0.1234567890123456789012345678M), new ExpressionEqualityComparer(), SerializerVersioning.v2);

        foreach (var version in new[] { SerializerVersioning.v1, SerializerVersioning.v2 })
        {
            var bytes = new byte[] { 0, 1, 2, 254, 255 };
            var result = Roundtrip(Expression.Constant(bytes), new Serializer(DefaultExpressionPolicy.Instance, version));
            CollectionAssert.AreEqual(bytes, (byte[])result.Value);
        }
    }

    [TestMethod]
    public void Serializer_ConstantExpression_Nested_SpecialCharacters()
    {
        var text = new string([.. Enumerable.Range(0, 0xA1).Select(i => (char)i)]) + "\u2028\U0001F600";

        foreach (var version in new[] { SerializerVersioning.v1, SerializerVersioning.v2 })
        {
            // NB: The nested expression is part of the JSON for the constant, where characters can be escaped in other ways.
            var nested = Expression.Constant(Expression.Constant(text), typeof(Expression));
            var result = Roundtrip(nested, new Serializer(DefaultExpressionPolicy.Instance, version));
            Assert.AreEqual(text, ((ConstantExpression)result.Value).Value);
        }
    }

    [TestMethod]
    public void Serializer_ConstantExpression_KeepsStringsThatLookLikeDates()
    {
        const string date = "2014-07-18T12:34:04Z";

        foreach (var version in new[] { SerializerVersioning.v1, SerializerVersioning.v2 })
        {
            var serializer = new Serializer(DefaultExpressionPolicy.Instance, version);

            Assert.AreEqual(date, Roundtrip(Expression.Constant(date, typeof(object)), serializer).Value);

            var dictionary = (Dictionary<string, object>)Roundtrip(Expression.Constant(new Dictionary<string, object> { ["a"] = date }), serializer).Value;
            Assert.AreEqual(date, dictionary["a"]);

            var entity = (UntypedEntity)Roundtrip(Expression.Constant(new UntypedEntity { Value = date }), serializer).Value;
            Assert.AreEqual(date, entity.Value);
        }
    }

    [TestMethod]
    public void Serializer_ConstantExpression_Large()
    {
        // NB: This exceeds the size of the buffers that are reused.
        var text = new string('x', 200_000);

        for (var i = 0; i < 3; i++)
        {
            AssertRoundtrip(Expression.Constant(text), new ExpressionEqualityComparer());
            AssertRoundtrip(Expression.Constant(i), new ExpressionEqualityComparer());
        }
    }

    [TestMethod]
    public void Serializer_ConstantExpression_Unsupported()
    {
        var serializer = new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v2);

        for (var i = 0; i < 100; i++)
        {
            // NB: The first element gets written before the exception. It should not end up in the next constant.
            var constant = Expression.Constant(new object[] { 1, new InvalidOperationException("Oops") });
            Assert.ThrowsExactly<NotSupportedException>(() => serializer.Serialize<Expression>(constant, new MemoryStream()));

            Assert.AreEqual(42, Roundtrip(Expression.Constant(42), serializer).Value);
        }
    }

    [TestMethod]
    public void Serializer_ConstantExpression_Concurrency()
    {
        var serializer = new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v2);

        // NB: The constant holds an expression with a constant, so buffers are used while another one is in use.
        Parallel.For(0, 1000, i =>
        {
            var constant = Expression.Constant(new SerializerGoldenFileTests.EntityWithExpression { Value = Expression.Lambda<Func<int, int>>(Expression.Constant(i), Expression.Parameter(typeof(int), "x")) });
            var result = (SerializerGoldenFileTests.EntityWithExpression)Roundtrip(constant, serializer).Value;
            Assert.AreEqual(i, ((ConstantExpression)result.Value.Body).Value);
        });
    }

    [TestMethod]
    public void Serializer_TypedRoundtrips_ConstantExpression_ControlCharacters()
    {
        var text = new string([.. Enumerable.Range(0, 0xA1).Select(i => (char)i)]);

        AssertRoundtrip(Expression.Constant(text), new ExpressionEqualityComparer());
    }

    [TestMethod]
    public void Serializer_DictionaryRoundtrips()
    {
        var input = new Dictionary<string, object> { { "foo", 42 } };

        var output = Roundtrip(input, new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v1));
        Assert.AreEqual((long)42, output["foo"]); // Note, Newtonsoft.Json will recover `42` as a long

        output = Roundtrip(input, new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v2));
        Assert.AreEqual(42, output["foo"]);

        output = (Dictionary<string, object>)Roundtrip((object)input, new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v1));
        Assert.AreEqual((long)42, output["foo"]); // Note, Newtonsoft.Json will recover `42` as a long

        output = (Dictionary<string, object>)Roundtrip((object)input, new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v2));
        Assert.AreEqual(42, output["foo"]);
    }

    [TestMethod]
    public void Serializer_Concurrency()
    {
        var testCases = new object[]
        {
            null,
            true,
            false,
            byte.MaxValue,
            char.MaxValue,
            double.MinValue,
            short.MinValue,
            int.MinValue,
            long.MinValue,
            sbyte.MinValue,
            float.MinValue,
            ushort.MaxValue,
            uint.MaxValue,
            (ulong)long.MaxValue, // Note, Newtonsoft.Json does not support ulong values greater than this
            "The quick brown fox...",
            decimal.MaxValue,
            Guid.NewGuid(),
            TimeSpan.FromTicks(50),
            new DateTime(100),
            new DateTimeOffset(100, TimeSpan.Zero),
        };

        var serializer = new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v2);
        Parallel.ForEach(
            Enumerable.Repeat(testCases, 10).SelectMany(x => x),
            testCase =>
            {
                var result = Roundtrip(testCase, serializer);
                Assert.IsTrue(
                    EqualityComparer<object>.Default.Equals(testCase, result),
                    string.Format("Expected: {0}\nActual: {1}", testCase, result));
            });
    }

    [TestMethod]
    public void Serializer_QubscribableRoundtrips()
    {
        var input = new QuotedSubscribable<int>(Subscribable.Empty<int>(), ((Expression<Func<ISubscribable<int>>>)(() => Subscribable.Empty<int>())).Body);

        var quotedResult = Roundtrip(input, new Serializer(DefaultExpressionPolicy.Instance, SerializerVersioning.v1));

        Assert.IsNotNull(quotedResult);
        Assert.AreEqual(input.Value.GetType(), quotedResult.Value.GetType());
    }

    [TestMethod]
    public void Serializer_Qubscribable_WithPolicy()
    {
        var input = new QuotedSubscribable<int>(Subscribable.Empty<int>(), ((Expression<Func<ISubscribable<int>>>)(() => Subscribable.Empty<int>())).Body);

        var policy = new TestPolicy();

        Assert.AreEqual(0, policy.ConstantHoisterCalls);
        Assert.AreEqual(0, policy.DelegateCacheCalls);
        Assert.AreEqual(0, policy.InMemoryCacheCalls);
        Assert.AreEqual(0, policy.OutlineCompilationCalls);
        Assert.AreEqual(0, policy.ReflectionProviderCalls);
        Assert.AreEqual(0, policy.ExpressionFactoryCalls);

        var quotedResult = Roundtrip(input, new Serializer(policy, SerializerVersioning.v1));

        Assert.AreEqual(1, policy.ConstantHoisterCalls);
        Assert.AreEqual(1, policy.DelegateCacheCalls);
        Assert.AreEqual(1, policy.InMemoryCacheCalls);
        Assert.AreEqual(1, policy.OutlineCompilationCalls);
        Assert.AreEqual(1, policy.ReflectionProviderCalls);
        Assert.AreEqual(1, policy.ExpressionFactoryCalls);

        Assert.IsNotNull(quotedResult);
        Assert.AreEqual(input.Value.GetType(), quotedResult.Value.GetType());
    }

    [TestMethod]
    public void Serializer_Expression_ManOrBoy()
    {
        var testCases = new Expression[]
        {
            (Expression<Func<int, string>>)(x => !(x > 0) ? ((long)x + 10).ToString() : "\\\t\r\n\f\b\"foo\""),
        };

        AssertRoundtrip(testCases[0], new ExpressionEqualityComparer());
    }

    private static void AssertRoundtrip<T>(T o)
    {
        AssertRoundtrip(o, EqualityComparer<T>.Default);
    }

    private static void AssertRoundtrip<T>(T o, IEqualityComparer<T> comparer)
    {
        AssertRoundtrip(o, comparer, SerializerVersioning.v1);
        AssertRoundtrip(o, comparer, SerializerVersioning.v2);
    }

    private static void AssertRoundtrip<T>(T o, IEqualityComparer<T> comparer, Version version)
    {
        var result = Roundtrip(o, new Serializer(DefaultExpressionPolicy.Instance, version));
        Assert.IsTrue(comparer.Equals(o, result), string.Format("Expected: {0}\nActual {1}", o, result));
    }

    private static T Roundtrip<T>(T o, Serializer serializer)
    {
        var stream = new MemoryStream();
        serializer.Serialize(o, stream);
        stream.Position = 0;
        return serializer.Deserialize<T>(stream);
    }

    private static void AssertRoundtrip(object o)
    {
        AssertRoundtrip(o, EqualityComparer<object>.Default);
    }

    private static void AssertRoundtrip(object o, IEqualityComparer<object> comparer)
    {
        AssertRoundtrip(o, comparer, SerializerVersioning.v1);
        AssertRoundtrip(o, comparer, SerializerVersioning.v2);
    }

    private static void AssertRoundtrip(object o, IEqualityComparer<object> comparer, Version version)
    {
        var result = Roundtrip(o, new Serializer(DefaultExpressionPolicy.Instance, version));
        Assert.IsTrue(comparer.Equals(o, result), string.Format("Expected: {0}\nActual {1}", o, result));
    }

    private static object Roundtrip(object o, Serializer serializer)
    {
        var stream = new MemoryStream();
        var type = o != null ? o.GetType() : typeof(object);
        serializer.Serialize(o, type, stream);
        stream.Position = 0;
        return serializer.Deserialize(type, stream);
    }

    public class UntypedEntity
    {
        [Mapping("value")]
        public object Value { get; set; }
    }

    private sealed class Comparator : ExpressionEqualityComparator
    {
        protected override bool EqualsGlobalParameter(ParameterExpression x, ParameterExpression y)
        {
            return x.Name == y.Name && Equals(x.Type, y.Type);
        }
    }

    private sealed class TestPolicy : IExpressionPolicy
    {
        public int OutlineCompilationCalls;
        public int DelegateCacheCalls;
        public int InMemoryCacheCalls;
        public int ConstantHoisterCalls;
        public int ReflectionProviderCalls;
        public int ExpressionFactoryCalls;
        public int LiftMemoizerCalls;
        public int ReduceMemoizerCalls;

        public ICompiledDelegateCache DelegateCache
        {
            get
            {
                DelegateCacheCalls++;
                return DefaultExpressionPolicy.Instance.DelegateCache;
            }
        }

        public ICache<Expression> InMemoryCache
        {
            get
            {
                InMemoryCacheCalls++;
                return DefaultExpressionPolicy.Instance.InMemoryCache;
            }
        }

        public IConstantHoister ConstantHoister
        {
            get
            {
                ConstantHoisterCalls++;
                return DefaultExpressionPolicy.Instance.ConstantHoister;
            }
        }


        public bool OutlineCompilation
        {
            get
            {
                OutlineCompilationCalls++;
                return DefaultExpressionPolicy.Instance.OutlineCompilation;
            }
        }

        public IReflectionProvider ReflectionProvider
        {
            get
            {
                ReflectionProviderCalls++;
                return DefaultExpressionPolicy.Instance.ReflectionProvider;
            }
        }

        public IExpressionFactory ExpressionFactory
        {
            get
            {
                ExpressionFactoryCalls++;
                return DefaultExpressionPolicy.Instance.ExpressionFactory;
            }
        }

        public IMemoizer LiftMemoizer
        {
            get
            {
                LiftMemoizerCalls++;
                return DefaultExpressionPolicy.Instance.LiftMemoizer;
            }
        }

        public IMemoizer ReduceMemoizer
        {
            get
            {
                ReduceMemoizerCalls++;
                return DefaultExpressionPolicy.Instance.ReduceMemoizer;
            }
        }
    }
}
