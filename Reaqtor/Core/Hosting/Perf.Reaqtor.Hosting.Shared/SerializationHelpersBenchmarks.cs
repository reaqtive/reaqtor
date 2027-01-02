// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of sending data and expressions between a client and a service, with the serializer that the
// hosting library gives to both. The questions are:
//
//   - How much more does an expression cost than data? Compare Expression with Data.
//   - What do constants of a data model type add to an expression? Each one goes from the JSON of the data
//     serializer to the JSON of the expression serializer. Compare ExpressionWithData with Expression: they
//     are the same, except that ExpressionWithData compares with members of a captured entity.
//
// SerializationHelpers creates a new data serializer for each call, so that is part of every result. The
// process is warm. The output stream is used again, so its buffer is not part of the results.
//

using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

using Nuqleon.DataModel;
using Nuqleon.DataModel.TypeSystem;

using Reaqtor.Hosting.Shared.Serialization;

namespace Perf.Reaqtor.Hosting.Shared;

public class SerializationHelpersBenchmarks
{
    private readonly SerializationHelpers _helpers = new();
    private readonly MemoryStream _output = new();

    private readonly Reading _data = new() { Sensor = "sensor-1", Value = 21.5, Tags = ["indoor", "floor-2"] };
    private Expression _expression;
    private Expression _expressionWithData;

    private MemoryStream _dataInput;
    private MemoryStream _expressionInput;
    private MemoryStream _expressionWithDataInput;

    [GlobalSetup]
    public void Setup()
    {
        _expression = CreateFilter(Expression.Constant(_data.Sensor), Expression.Constant(_data.Value));

        var limit = Expression.Constant(_data);
        _expressionWithData = CreateFilter(Expression.Property(limit, nameof(Reading.Sensor)), Expression.Property(limit, nameof(Reading.Value)));

        _dataInput = Save(Serialize_Data);
        _expressionInput = Save(Serialize_Expression);
        _expressionWithDataInput = Save(Serialize_ExpressionWithData);

        Check(DataTypeObjectEqualityComparer.Default.Equals(_data, Deserialize_Data()), "data");

        foreach (var expression in new[] { Deserialize_Expression(), Deserialize_ExpressionWithData() })
        {
            var filter = ((Expression<Func<Reading, bool>>)expression).Compile();

            Check(filter(new Reading { Sensor = _data.Sensor, Value = 22 }), "filter that must match");
            Check(!filter(new Reading { Sensor = _data.Sensor, Value = 21 }), "filter that must not match");
        }
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _output.Dispose();
        _dataInput?.Dispose();
        _expressionInput?.Dispose();
        _expressionWithDataInput?.Dispose();
    }

    [BenchmarkCategory("Serialize"), Benchmark(Baseline = true)]
    public long Serialize_Data() => Serialize(_data);

    [BenchmarkCategory("Serialize"), Benchmark]
    public long Serialize_Expression() => Serialize(_expression);

    [BenchmarkCategory("Serialize"), Benchmark]
    public long Serialize_ExpressionWithData() => Serialize(_expressionWithData);

    [BenchmarkCategory("Deserialize"), Benchmark(Baseline = true)]
    public Reading Deserialize_Data() => Deserialize<Reading>(_dataInput);

    [BenchmarkCategory("Deserialize"), Benchmark]
    public Expression Deserialize_Expression() => Deserialize<Expression>(_expressionInput);

    [BenchmarkCategory("Deserialize"), Benchmark]
    public Expression Deserialize_ExpressionWithData() => Deserialize<Expression>(_expressionWithDataInput);

    private static Expression<Func<Reading, bool>> CreateFilter(Expression sensor, Expression value)
    {
        var reading = Expression.Parameter(typeof(Reading), "reading");

        return Expression.Lambda<Func<Reading, bool>>(
            Expression.AndAlso(
                Expression.Equal(Expression.Property(reading, nameof(Reading.Sensor)), sensor),
                Expression.GreaterThan(Expression.Property(reading, nameof(Reading.Value)), value)),
            reading);
    }

    private long Serialize<T>(T value)
    {
        _output.SetLength(0);

        _helpers.Serialize(value, _output);

        return _output.Length;
    }

    private T Deserialize<T>(MemoryStream input)
    {
        input.Position = 0;

        return _helpers.Deserialize<T>(input);
    }

    private MemoryStream Save(Func<long> serialize)
    {
        serialize();

        return new MemoryStream(_output.ToArray());
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"A round trip did not preserve the {what}.");
        }
    }
}

public class Reading
{
    [Mapping("perf://reading/sensor")]
    public string Sensor { get; set; }

    [Mapping("perf://reading/value")]
    public double Value { get; set; }

    [Mapping("perf://reading/tags")]
    public string[] Tags { get; set; }
}
