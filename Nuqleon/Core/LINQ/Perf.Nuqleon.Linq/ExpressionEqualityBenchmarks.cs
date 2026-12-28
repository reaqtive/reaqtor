// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// Structural comparison and hashing of expression trees, which every lookup in a compiled delegate cache
// needs. There is no cache here, so there is no cold case.
//
// Questions: how do both grow with the number of operators in a query, does a difference that is found
// early make the comparison cheap, and what does it cost that ExpressionEqualityComparer creates a new
// comparator for each call?
//
//   - "Comparer" is ExpressionEqualityComparer, which the caches use.
//   - "ReusedComparator" is one ExpressionEqualityComparator, cleared after each use.
//   - "Equals_Different" compares trees that differ in the constants of the innermost call, which the
//     comparison visits first.
//

using System.Linq.CompilerServices;
using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

namespace Perf.Nuqleon.Linq;

public class ExpressionEqualityBenchmarks
{
    private readonly ExpressionEqualityComparer _comparer = new();
    private readonly ExpressionEqualityComparator _comparator = new();

    private Expression _expression;
    private Expression _equal;
    private Expression _different;

    [Params(1, 10, 100)]
    public int Operators { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _expression = Trees.Create(Operators, seed: 1);
        _equal = Trees.Create(Operators, seed: 1);
        _different = Trees.Create(Operators, seed: 1, innermostSeed: 1000);

        if (!Comparer_Equals() || !ReusedComparator_Equals() || Comparer_Equals_Different())
        {
            throw new InvalidOperationException("The comparison of the expressions did not give the expected result.");
        }

        var hashCode = _comparer.GetHashCode(_equal);

        if (Comparer_GetHashCode() != hashCode || ReusedComparator_GetHashCode() != hashCode || _comparer.GetHashCode(_different) == hashCode)
        {
            throw new InvalidOperationException("The hash codes of the expressions are not as expected.");
        }
    }

    [BenchmarkCategory("Equals"), Benchmark(Baseline = true)]
    public bool Comparer_Equals() => _comparer.Equals(_expression, _equal);

    [BenchmarkCategory("Equals"), Benchmark]
    public bool ReusedComparator_Equals()
    {
        var result = _comparator.Equals(_expression, _equal);

        _comparator.Clear();

        return result;
    }

    [BenchmarkCategory("Equals"), Benchmark]
    public bool Comparer_Equals_Different() => _comparer.Equals(_expression, _different);

    [BenchmarkCategory("GetHashCode"), Benchmark(Baseline = true)]
    public int Comparer_GetHashCode() => _comparer.GetHashCode(_expression);

    [BenchmarkCategory("GetHashCode"), Benchmark]
    public int ReusedComparator_GetHashCode()
    {
        var result = _comparator.GetHashCode(_expression);

        _comparator.Clear();

        return result;
    }
}
