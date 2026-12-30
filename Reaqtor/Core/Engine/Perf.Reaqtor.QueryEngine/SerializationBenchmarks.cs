// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of writing and reading the values that the engine saves. The questions are:
//
//   - Which values make a checkpoint or a transaction log entry expensive? For each subscription, the engine
//     writes a definition (the expression and the URI) and the state of its operators (mostly small values).
//     Compare Expression with Uri and Int32, in the time and in the memory allocated.
//   - What does the older format cost? Compare FormatVersion. Version 1 writes every value as JSON, and is the
//     one that SerializationPolicy.Default uses. Version 2 writes simple values in binary, and expressions as
//     binary strings that hold the same Bonsai text.
//   - What does a constant of a data model type add to an expression? The data serializer writes it, and the
//     result becomes part of the Bonsai text. Compare ExpressionWithData with Expression: they are the same,
//     except that the selector of ExpressionWithData adds a member of an entity.
//   - What does each value cost when the state of an operator has many of them? Compare ManyInt32, which is per
//     value, with Int32. The difference is the cost of a stream that already has data in it.
//
// The serializer is the one that the engine uses, from the same public policy, and it is warm. The expression
// is that of a subscription in the other benchmarks of this project. The stream is reused, so it does not
// allocate. A checkpoint also writes headers and copies streams to its store, which are not included here:
// see CheckpointBenchmarks.
//

using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

using Nuqleon.DataModel;

using Reaqtive.Expressions;

using Reaqtor.QueryEngine;

namespace Perf.Reaqtor.QueryEngine;

public class SerializationBenchmarks
{
    private const int Number = 123_456;
    private const int ManyCount = 1_000;

    private readonly MemoryStream _output = new();

    private ISerializer _serializer;
    private Query _query;
    private Expression _queryWithData;

    private MemoryStream _expression;
    private MemoryStream _expressionWithData;
    private MemoryStream _uri;
    private MemoryStream _int32;
    private MemoryStream _manyInt32;

    [Params(1, 2)]
    public int FormatVersion { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _serializer = new SerializationPolicy(DefaultExpressionPolicy.Instance, new Version(FormatVersion, 0, 0, 0)).GetSerializer();
        _query = Queries.Create("serialization", index: 0);

        _queryWithData = new AddOffset().Visit(_query.Expression);

        _expression = Save(Write_Expression);
        _expressionWithData = Save(Write_ExpressionWithData);
        _uri = Save(Write_Uri);
        _int32 = Save(Write_Int32);
        _manyInt32 = Save(Write_ManyInt32);

        //
        // The operators are unbound parameters, so no comparer finds the two expressions equal. Compare the text,
        // and what a second round trip writes.
        //
        Check.Equal(_query.Expression.ToString(), Read_Expression().ToString(), "expression after a round trip");
        Write(Read_Expression());
        Check.Equal(true, _expression.ToArray().AsSpan().SequenceEqual(_output.ToArray()), "equality of the output after a round trip");
        Write(Read_ExpressionWithData());
        Check.Equal(true, _expressionWithData.ToArray().AsSpan().SequenceEqual(_output.ToArray()), "equality of the output with data after a round trip");
        Check.Equal(true, _expressionWithData.Length > _expression.Length, "presence of data in the expression");
        Check.Equal(_query.Uri, Read_Uri(), "URI after a round trip");
        Check.Equal(Number, Read_Int32(), "number after a round trip");
        Check.Equal((long)Number * ManyCount, Read_ManyInt32(), "sum of the numbers after a round trip");
    }

    [BenchmarkCategory("Write"), Benchmark(Baseline = true)]
    public long Write_Expression() => Write(_query.Expression);

    [BenchmarkCategory("Write"), Benchmark]
    public long Write_ExpressionWithData() => Write(_queryWithData);

    [BenchmarkCategory("Write"), Benchmark]
    public long Write_Uri() => Write(_query.Uri);

    [BenchmarkCategory("Write"), Benchmark]
    public long Write_Int32() => Write(Number);

    [BenchmarkCategory("Write"), Benchmark(OperationsPerInvoke = ManyCount)]
    public long Write_ManyInt32()
    {
        _output.SetLength(0);

        for (var i = 0; i < ManyCount; i++)
        {
            _serializer.Serialize(Number, _output);
        }

        return _output.Length;
    }

    [BenchmarkCategory("Read"), Benchmark(Baseline = true)]
    public Expression Read_Expression() => Read<Expression>(_expression);

    [BenchmarkCategory("Read"), Benchmark]
    public Expression Read_ExpressionWithData() => Read<Expression>(_expressionWithData);

    [BenchmarkCategory("Read"), Benchmark]
    public Uri Read_Uri() => Read<Uri>(_uri);

    [BenchmarkCategory("Read"), Benchmark]
    public int Read_Int32() => Read<int>(_int32);

    [BenchmarkCategory("Read"), Benchmark(OperationsPerInvoke = ManyCount)]
    public long Read_ManyInt32()
    {
        _manyInt32.Position = 0;

        var sum = 0L;

        for (var i = 0; i < ManyCount; i++)
        {
            sum += _serializer.Deserialize<int>(_manyInt32);
        }

        return sum;
    }

    private long Write<T>(T value)
    {
        _output.SetLength(0);

        _serializer.Serialize(value, _output);

        return _output.Length;
    }

    private T Read<T>(MemoryStream input)
    {
        input.Position = 0;

        return _serializer.Deserialize<T>(input);
    }

    private MemoryStream Save(Func<long> write)
    {
        write();

        return new MemoryStream(_output.ToArray());
    }

    /// <summary>
    /// Makes the selector add a member of an entity to its result.
    /// </summary>
    private sealed class AddOffset : ExpressionVisitor
    {
        private static readonly Expression s_offset = Expression.Property(Expression.Constant(new Offset { Name = "calibration", Value = 5 }), nameof(Offset.Value));

        protected override Expression VisitLambda<T>(Expression<T> node) =>
            node is Expression<Func<int, int>> selector
                ? Expression.Lambda<Func<int, int>>(Expression.Add(selector.Body, s_offset), selector.Parameters)
                : base.VisitLambda(node);
    }
}

public class Offset
{
    [Mapping("perf://offset/name")]
    public string Name { get; set; }

    [Mapping("perf://offset/value")]
    public int Value { get; set; }
}
