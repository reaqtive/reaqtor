// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.Expressions;

using Nuqleon.DataModel;
using Nuqleon.DataModel.Serialization.Json;

using Reaqtor.Hosting.Shared.Serialization;

namespace Tests.Microsoft.Hosting.Shared.Serialization;

[TestClass]
public class SerializationHelpersTests
{
    [TestMethod]
    public void SerializationHelpers_ArgumentChecks()
    {
        var serializationHelpers = new SerializationHelpers();
        var ex = Assert.ThrowsExactly<ArgumentNullException>(() => serializationHelpers.Serialize(default(object), null));
        Assert.AreEqual("stream", ex.ParamName);
        var ex2 = Assert.ThrowsExactly<ArgumentNullException>(() => serializationHelpers.Deserialize<object>(null));
        Assert.AreEqual("stream", ex2.ParamName);
    }

    [TestMethod]
    public void SerializationHelpers_ReusesDataSerializer()
    {
        var helpers = new RecordingHelpers();

        var json = helpers.Serialize<Expression>(Expression.Constant(1));
        _ = helpers.Deserialize<Expression>(json);
        _ = helpers.Serialize<Expression>(Expression.Constant(2));

        Assert.HasCount(3, helpers.ExpressionSerializers);
        Assert.HasCount(3, helpers.ExpressionSerializers.Distinct().ToList());

        Assert.HasCount(3, helpers.DataSerializers);
        Assert.HasCount(1, helpers.DataSerializers.Distinct().ToList());

        // An expression serializer does not keep the data serializer after the call.
        Assert.IsTrue(helpers.ExpressionSerializers.All(e => RecordingHelpers.GetDataSerializer(e) == null));
    }

    [TestMethod]
    public void SerializationHelpers_NestedCall()
    {
        var helpers = new RecordingHelpers();
        var nested = default(string);

        helpers.OnLift = () =>
        {
            helpers.OnLift = null;
            nested = helpers.Serialize<Expression>(Expression.Constant(2));
        };

        var json = helpers.Serialize<Expression>(Expression.Constant(new Entity { Name = "Bart" }));

        Assert.AreEqual(2, ((ConstantExpression)helpers.Deserialize<Expression>(nested)).Value);
        Assert.AreEqual("Bart", ((Entity)((ConstantExpression)helpers.Deserialize<Expression>(json)).Value).Name);

        // The nested call uses another data serializer, because the first one is in use.
        Assert.AreNotSame(helpers.DataSerializers[0], helpers.DataSerializers[1]);
    }

    [TestMethod]
    public void SerializationHelpers_WorksAfterFailure()
    {
        var helpers = new RecordingHelpers { OnLift = () => throw new InvalidOperationException("Test") };

        var ex = Assert.ThrowsExactly<InvalidOperationException>(() => helpers.Serialize<Expression>(Expression.Constant(1)));
        Assert.AreEqual("Test", ex.Message);

        Assert.ThrowsExactly<DataSerializerException>(() => helpers.Deserialize<Entity>("{"));

        helpers.OnLift = null;

        Assert.AreEqual(1, ((ConstantExpression)helpers.Deserialize<Expression>(helpers.Serialize<Expression>(Expression.Constant(1)))).Value);
    }

    [TestMethod]
    public void SerializationHelpers_ExpressionSerializerOutsideOfCall()
    {
        var helpers = new RecordingHelpers();

        _ = helpers.Serialize(1);

        // Constants need a data serializer, and there is none from a call to the helpers.
        var serializer = helpers.ExpressionSerializers.Single();

        var json = serializer.Serialize(serializer.Lift(Expression.Constant(new Entity { Name = "Bart" })));
        var result = (ConstantExpression)serializer.Reduce(serializer.Deserialize(json));

        Assert.AreEqual("Bart", ((Entity)result.Value).Name);
    }

    [TestMethod]
    public void SerializationHelpers_KeepsStringsThatLookLikeDates()
    {
        const string date = "2014-07-18T12:34:04Z";

        foreach (var helpers in new[] { new SerializationHelpers(), new ClientSerializationHelpers() })
        {
            Assert.AreEqual(date, Roundtrip(Expression.Constant(date, typeof(object))));

            var dictionary = (Dictionary<string, object>)Roundtrip(Expression.Constant(new Dictionary<string, object> { ["a"] = date }));
            Assert.AreEqual(date, dictionary["a"]);

            object Roundtrip(Expression expression) => ((ConstantExpression)helpers.Deserialize<Expression>(helpers.Serialize(expression))).Value;
        }
    }

    [TestMethod]
    public void SerializationHelpers_Concurrent()
    {
        foreach (var helpers in new[] { new SerializationHelpers(), new SerializationHelpers([new ReactiveResourceConverter()]) })
        {
            Parallel.For(0, 1000, new ParallelOptions { MaxDegreeOfParallelism = 8 }, i =>
            {
                // NB: A lambda that captures a variable does not work, because the closure is not a data model type.
                var x = Expression.Parameter(typeof(int), "x");
                var value = new Entity { Name = "e" + i, Filter = Expression.Lambda<Func<int, bool>>(Expression.GreaterThan(x, Expression.Constant(i)), x) };

                var expression = (ConstantExpression)helpers.Deserialize<Expression>(helpers.Serialize<Expression>(Expression.Constant(value)));
                var result = (Entity)expression.Value;

                Assert.AreEqual(value.Name, result.Name);

                var filter = result.Filter.Compile();
                Assert.IsTrue(filter(i + 1));
                Assert.IsFalse(filter(i));
            });
        }
    }

    private sealed class RecordingHelpers() : SerializationHelpers([new ReactiveResourceConverter()])
    {
        public List<JsonDataSerializer> DataSerializers { get; } = [];

        public List<IExpressionSerializer> ExpressionSerializers { get; } = [];

        public Action OnLift { get; set; }

        public static JsonDataSerializer GetDataSerializer(IExpressionSerializer expressionSerializer) => ((ExpressionSerializer)expressionSerializer).DataSerializer;

        protected override IExpressionSerializer CreateExpressionSerializer()
        {
            var expressionSerializer = new ExpressionSerializer(this);
            ExpressionSerializers.Add(expressionSerializer);
            return expressionSerializer;
        }

        private sealed class ExpressionSerializer(RecordingHelpers parent) : SerializationHelpersExpressionSerializer(parent)
        {
            public override ExpressionSlim Lift(Expression expression)
            {
                parent.DataSerializers.Add(DataSerializer);
                parent.OnLift?.Invoke();
                return base.Lift(expression);
            }

            public override Expression Reduce(ExpressionSlim expression)
            {
                parent.DataSerializers.Add(DataSerializer);
                return base.Reduce(expression);
            }
        }
    }

    public class Entity
    {
        [Mapping("name")]
        public string Name { get; set; }

        [Mapping("filter")]
        public Expression<Func<int, bool>> Filter { get; set; }
    }
}
