// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.CompilerServices;
using System.Linq.Expressions;
using System.Linq.Expressions.Bonsai.Serialization;
using System.Memory;

using Json = Nuqleon.Json.Expressions;

namespace Perf.Nuqleon.Linq;

/// <summary>
/// A Bonsai serializer that uses <see cref="ObjectSerializer"/> for the constants.
/// </summary>
/// <remarks>
/// Memoization is on, with an unbounded cache, because that is how the Reaqtor query engine configures its
/// serializer (see DefaultExpressionPolicy). It keeps the delegates that convert the constants of a type,
/// so it grows only with the number of constant types. Without it, every constant asks for its delegate again.
/// </remarks>
internal sealed class ConstantSerializer : BonsaiExpressionSerializer
{
    private static readonly ObjectSerializer s_objectSerializer = new();

    public ConstantSerializer()
        : this(Memoizer.Create(ConcurrentMemoizationCacheFactory.Unbounded))
    {
    }

    private ConstantSerializer(IMemoizer memoizer)
        : base(BonsaiVersion.Default, liftMemoizer: memoizer, reduceMemoizer: memoizer)
    {
    }

    protected override Func<object, Json.Expression> GetConstantSerializer(Type type) => s_objectSerializer.GetSerializer(type);

    protected override Func<Json.Expression, object> GetConstantDeserializer(Type type) => s_objectSerializer.GetDeserializer(type);

    /// <summary>Throws if a benchmark did not preserve the expression.</summary>
    public static void Check(string benchmark, Expression expected, Expression actual)
    {
        if (!new ExpressionEqualityComparer().Equals(expected, actual))
        {
            throw new InvalidOperationException($"{benchmark} did not preserve the expression.");
        }
    }
}
