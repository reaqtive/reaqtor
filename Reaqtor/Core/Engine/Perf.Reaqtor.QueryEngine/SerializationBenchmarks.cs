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
//
// The serializer is the one that the engine uses, from the same public policy, and it is warm. The expression
// is that of a subscription in the other benchmarks of this project. The stream is reused, so it does not
// allocate. A checkpoint also writes headers and copies streams to its store, which are not included here:
// see CheckpointBenchmarks.
//

using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

using Reaqtive.Expressions;

using Reaqtor.QueryEngine;

namespace Perf.Reaqtor.QueryEngine;

public class SerializationBenchmarks
{
    private const int Number = 123_456;

    private readonly MemoryStream _output = new();

    private ISerializer _serializer;
    private Query _query;

    private MemoryStream _expression;
    private MemoryStream _uri;
    private MemoryStream _int32;

    [Params(1, 2)]
    public int FormatVersion { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _serializer = new SerializationPolicy(DefaultExpressionPolicy.Instance, new Version(FormatVersion, 0, 0, 0)).GetSerializer();
        _query = Queries.Create("serialization", index: 0);

        _expression = Save(Write_Expression);
        _uri = Save(Write_Uri);
        _int32 = Save(Write_Int32);

        //
        // The operators are unbound parameters, so no comparer finds the two expressions equal. Compare the text,
        // and what a second round trip writes.
        //
        Check.Equal(_query.Expression.ToString(), Read_Expression().ToString(), "expression after a round trip");
        Write(Read_Expression());
        Check.Equal(true, _expression.ToArray().AsSpan().SequenceEqual(_output.ToArray()), "equality of the output after a round trip");
        Check.Equal(_query.Uri, Read_Uri(), "URI after a round trip");
        Check.Equal(Number, Read_Int32(), "number after a round trip");
    }

    [BenchmarkCategory("Write"), Benchmark(Baseline = true)]
    public long Write_Expression() => Write(_query.Expression);

    [BenchmarkCategory("Write"), Benchmark]
    public long Write_Uri() => Write(_query.Uri);

    [BenchmarkCategory("Write"), Benchmark]
    public long Write_Int32() => Write(Number);

    [BenchmarkCategory("Read"), Benchmark(Baseline = true)]
    public Expression Read_Expression() => Read<Expression>(_expression);

    [BenchmarkCategory("Read"), Benchmark]
    public Uri Read_Uri() => Read<Uri>(_uri);

    [BenchmarkCategory("Read"), Benchmark]
    public int Read_Int32() => Read<int>(_int32);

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
}
