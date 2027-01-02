// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// Conversion between expression trees and their slim (Bonsai) form, without any text.
//
// Questions: how does the cost grow with the number of operators in a query, and how much of it is the
// conversion of types and members, which a type space keeps?
//
//   - "NewTypeSpace" is what the ToExpressionSlim and ToExpression extension methods do. Each call starts
//     with an empty type space, so it converts every type and member that the tree uses once.
//   - "SharedTypeSpace" is the warm case. The setup has filled the type space, so every type and member is
//     found there. The benchmarks convert the same tree each time, so the type space does not grow.
//
// The process-wide cache that resolves type names to types is warm in every benchmark here.
//
// The slim tree comes from the deserializer, as it does when an engine recovers. Its constants are still
// JSON, so ToExpression also converts those, using the memoized delegates (see ConstantSerializer).
//
// ToExpression converts the same slim tree each time. Slim types and members keep their hash code after the
// first use, so these results leave out the cost of hashing, which an engine pays because it converts each
// tree once. "Bonsai_DeserializeAndReduce" in BonsaiSerializationBenchmarks uses a new slim tree each time.
//

using System.Linq.Expressions;
using System.Reflection;

using BenchmarkDotNet.Attributes;

namespace Perf.Nuqleon.Linq;

public class BonsaiConversionBenchmarks
{
    private readonly TypeSpace _typeSpace = new();
    private readonly InvertedTypeSpace _invertedTypeSpace = new();

    private Expression _expression;
    private ExpressionSlim _slim;

    [Params(1, 10, 100)]
    public int Operators { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        var serializer = new ConstantSerializer();

        _expression = Trees.Create(Operators, seed: 1);
        _slim = serializer.Deserialize(serializer.Serialize(_expression.ToExpressionSlim()));

        ConstantSerializer.Check(nameof(ToExpressionSlim_NewTypeSpace), _expression, ToExpressionSlim_NewTypeSpace().ToExpression());
        ConstantSerializer.Check(nameof(ToExpressionSlim_SharedTypeSpace), _expression, ToExpressionSlim_SharedTypeSpace().ToExpression());
        ConstantSerializer.Check(nameof(ToExpression_NewTypeSpace), _expression, ToExpression_NewTypeSpace());
        ConstantSerializer.Check(nameof(ToExpression_SharedTypeSpace), _expression, ToExpression_SharedTypeSpace());
    }

    [BenchmarkCategory("ToExpressionSlim"), Benchmark(Baseline = true)]
    public ExpressionSlim ToExpressionSlim_NewTypeSpace() => _expression.ToExpressionSlim();

    [BenchmarkCategory("ToExpressionSlim"), Benchmark]
    public ExpressionSlim ToExpressionSlim_SharedTypeSpace() => new ExpressionToExpressionSlimConverter(_typeSpace).Visit(_expression);

    [BenchmarkCategory("ToExpression"), Benchmark(Baseline = true)]
    public Expression ToExpression_NewTypeSpace() => _slim.ToExpression();

    [BenchmarkCategory("ToExpression"), Benchmark]
    public Expression ToExpression_SharedTypeSpace() => new ExpressionSlimToExpressionConverter(_invertedTypeSpace).Visit(_slim);
}
