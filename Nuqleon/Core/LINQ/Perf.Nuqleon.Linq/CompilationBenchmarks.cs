// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// CachedLambdaCompiler against LambdaExpression.Compile.
//
// Questions: how much does a cache hit save, what does a miss add to a plain compilation, and how do both
// change with the number of operators in a query? The cached compiler moves the constants out of the
// expression, hashes the result, and compares it with the cache entry, so a hit is not free.
//
//   - "Hit" is the warm case. The cache holds the delegate for an expression with the same shape but other
//     constants, as when many subscriptions use the same query with different arguments.
//   - "Miss" is the cold case. Each invocation clears the cache first, so the expression is never there and
//     the cache does not grow. The time to clear a cache that holds a few entries is included.
//
// Outlining is off, as in the default policy of the Reaqtor query engine, so an expression has one cache
// entry. The "Outlined" benchmarks use the default of the library instead, which compiles and caches each
// nested lambda expression separately. Operators of the same kind have the same shape, so even an outlined
// miss finds the nested lambda expressions of the third and later operators in the cache.
//
// Compile returns before the new code is JIT-compiled. "CompileAndInvoke" adds one use of the delegate, which
// forces that, and is the fairer comparison. This matters most for an outlined miss, which JIT-compiles all
// its code before it returns, when the other benchmarks still have most of theirs to do.
//

using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

namespace Perf.Nuqleon.Linq;

public class CompilationBenchmarks
{
    private readonly Reading[] _readings = [new Reading { Sensor = "input", Value = 1 }];

    private readonly SimpleCompiledDelegateCache _warmCache = new();
    private readonly SimpleCompiledDelegateCache _warmOutlinedCache = new();
    private readonly SimpleCompiledDelegateCache _coldCache = new();

    private Expression<Func<IEnumerable<Reading>, IEnumerable<Reading>>> _expression;

    [Params(1, 10)]
    public int Operators { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _expression = Trees.Create(Operators, seed: 1);

        var sameShape = Trees.Create(Operators, seed: 1000);

        sameShape.Compile(_warmCache, outliningEnabled: false);
        sameShape.Compile(_warmOutlinedCache, outliningEnabled: true);

        var entries = _warmCache.Count;
        var outlinedEntries = _warmOutlinedCache.Count;

        if (entries != 1 || outlinedEntries <= 1)
        {
            throw new InvalidOperationException($"Expected one cache entry, and more with outlining, but found {entries} and {outlinedEntries}.");
        }

        var expected = Invoke(Expression_Compile());

        //
        // Twice, as every invocation has to be a hit or a miss, and not only the first.
        //
        for (var i = 0; i < 2; i++)
        {
            Check(nameof(Cached_Hit), Cached_Hit(), expected);
            CheckCount(nameof(Cached_Hit), _warmCache, entries);

            Check(nameof(Cached_Hit_Outlined), Cached_Hit_Outlined(), expected);
            CheckCount(nameof(Cached_Hit_Outlined), _warmOutlinedCache, outlinedEntries);

            CheckMiss(nameof(Cached_Miss), Cached_Miss, expected, entries);
            CheckMiss(nameof(Cached_Miss_Outlined), Cached_Miss_Outlined, expected, outlinedEntries);
        }
    }

    private void CheckMiss(string benchmark, Func<Func<IEnumerable<Reading>, IEnumerable<Reading>>> compile, double expected, int entries)
    {
        //
        // The other expression would still be there if the benchmark did not clear the cache. After that, the
        // cache is empty, so the lookup has to miss.
        //
        Trees.Create(Operators + 1, seed: 1).Compile(_coldCache, outliningEnabled: false);

        Check(benchmark, compile(), expected);
        CheckCount(benchmark, _coldCache, entries);
    }

    private void Check(string benchmark, Func<IEnumerable<Reading>, IEnumerable<Reading>> compiled, double expected)
    {
        if (Invoke(compiled) != expected)
        {
            throw new InvalidOperationException($"{benchmark} did not give a delegate with the expected result.");
        }
    }

    private static void CheckCount(string benchmark, SimpleCompiledDelegateCache cache, int expected)
    {
        if (cache.Count != expected)
        {
            throw new InvalidOperationException($"{benchmark} left {cache.Count} entries in the cache instead of {expected}.");
        }
    }

    private double Invoke(Func<IEnumerable<Reading>, IEnumerable<Reading>> compiled) => compiled(_readings).Single().Value;

    [BenchmarkCategory("Compile"), Benchmark(Baseline = true)]
    public Func<IEnumerable<Reading>, IEnumerable<Reading>> Expression_Compile() => _expression.Compile();

    [BenchmarkCategory("Compile"), Benchmark]
    public Func<IEnumerable<Reading>, IEnumerable<Reading>> Cached_Hit() => _expression.Compile(_warmCache, outliningEnabled: false);

    [BenchmarkCategory("Compile"), Benchmark]
    public Func<IEnumerable<Reading>, IEnumerable<Reading>> Cached_Miss()
    {
        _coldCache.Clear();

        return _expression.Compile(_coldCache, outliningEnabled: false);
    }

    [BenchmarkCategory("Compile"), Benchmark]
    public Func<IEnumerable<Reading>, IEnumerable<Reading>> Cached_Hit_Outlined() => _expression.Compile(_warmOutlinedCache, outliningEnabled: true);

    [BenchmarkCategory("Compile"), Benchmark]
    public Func<IEnumerable<Reading>, IEnumerable<Reading>> Cached_Miss_Outlined()
    {
        _coldCache.Clear();

        return _expression.Compile(_coldCache, outliningEnabled: true);
    }

    [BenchmarkCategory("CompileAndInvoke"), Benchmark(Baseline = true)]
    public double Expression_CompileAndInvoke() => Invoke(Expression_Compile());

    [BenchmarkCategory("CompileAndInvoke"), Benchmark]
    public double Cached_Hit_AndInvoke() => Invoke(Cached_Hit());

    [BenchmarkCategory("CompileAndInvoke"), Benchmark]
    public double Cached_Miss_AndInvoke() => Invoke(Cached_Miss());

    [BenchmarkCategory("CompileAndInvoke"), Benchmark]
    public double Cached_Hit_Outlined_AndInvoke() => Invoke(Cached_Hit_Outlined());

    [BenchmarkCategory("CompileAndInvoke"), Benchmark]
    public double Cached_Miss_Outlined_AndInvoke() => Invoke(Cached_Miss_Outlined());
}
