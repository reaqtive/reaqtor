// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// Serialization of slim expression trees to Bonsai text and back. BonsaiConversionBenchmarks measures the
// conversion between expression trees and slim trees, which comes before and after this.
//
// Questions: how does the cost grow with the number of operators in a query, and how much of it is JSON
// text? Bonsai goes through a tree of Nuqleon.Json expressions, so "Json_ToString" and "Json_Parse" are the
// parts of "Bonsai_Serialize" and "Bonsai_Deserialize" that write and read the text. The rest is the
// conversion between the slim tree and the JSON tree.
//
// Steady state: the setup has used the serializer. Memoization of the constant converters is on (see
// ConstantSerializer for the reason). Bonsai_Deserialize does not convert the constants. That happens
// later, in ToExpression.
//
// Bonsai_Serialize uses the same slim tree each time. Slim types and members keep their hash code after the
// first use, so its result leaves out the cost of hashing. Two benchmarks use a new slim tree each time, and
// include it:
//
//   - "Bonsai_LiftAndSerialize" goes from an expression tree to text, as when an engine saves a definition.
//   - "Bonsai_DeserializeAndReduce" goes from text to an expression tree, as when an engine recovers.
//

using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

using Json = Nuqleon.Json.Expressions;

namespace Perf.Nuqleon.Linq;

public class BonsaiSerializationBenchmarks
{
    private readonly ConstantSerializer _serializer = new();

    private Expression _expression;
    private ExpressionSlim _slim;
    private Json.Expression _json;
    private string _bonsai;

    [Params(1, 10, 100)]
    public int Operators { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _expression = Trees.Create(Operators, seed: 1);

        _slim = _serializer.Lift(_expression);
        _bonsai = _serializer.Serialize(_slim);
        _json = Json_Parse();

        ConstantSerializer.Check(nameof(Bonsai_Serialize), _expression, _serializer.Reduce(_serializer.Deserialize(Bonsai_Serialize())));
        ConstantSerializer.Check(nameof(Bonsai_Deserialize), _expression, _serializer.Reduce(Bonsai_Deserialize()));
        ConstantSerializer.Check(nameof(Json_ToString), _expression, _serializer.Reduce(_serializer.Deserialize(Json_ToString())));
        ConstantSerializer.Check(nameof(Bonsai_LiftAndSerialize), _expression, _serializer.Reduce(_serializer.Deserialize(Bonsai_LiftAndSerialize())));
        ConstantSerializer.Check(nameof(Bonsai_DeserializeAndReduce), _expression, Bonsai_DeserializeAndReduce());
    }

    [BenchmarkCategory("Serialize"), Benchmark(Baseline = true)]
    public string Bonsai_Serialize() => _serializer.Serialize(_slim);

    [BenchmarkCategory("Serialize"), Benchmark]
    public string Json_ToString() => _json.ToString();

    [BenchmarkCategory("Deserialize"), Benchmark(Baseline = true)]
    public ExpressionSlim Bonsai_Deserialize() => _serializer.Deserialize(_bonsai);

    [BenchmarkCategory("Deserialize"), Benchmark]
    public Json.Expression Json_Parse() => Json.Expression.Parse(_bonsai, ensureTopLevelObjectOrArray: false);

    [BenchmarkCategory("Serialize"), Benchmark]
    public string Bonsai_LiftAndSerialize() => _serializer.Serialize(_serializer.Lift(_expression));

    [BenchmarkCategory("Deserialize"), Benchmark]
    public Expression Bonsai_DeserializeAndReduce() => _serializer.Reduce(_serializer.Deserialize(_bonsai));
}
