// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.Expressions;
using System.Reflection;

namespace Perf.Nuqleon.Linq;

/// <summary>
/// Creates the expression trees that the benchmarks use: a query with a chain of operators, each of which
/// has a nested lambda expression, member accesses, a call and constants.
/// </summary>
/// <remarks>
/// The trees are built with the expression factory methods. A C# lambda expression would capture the
/// loop variables in a closure object instead of giving constants.
/// </remarks>
internal static class Trees
{
    private static readonly MethodInfo s_where = MethodOf(readings => readings.Where(reading => true));
    private static readonly MethodInfo s_select = MethodOf(readings => readings.Select(reading => reading));

    private static readonly PropertyInfo s_sensor = typeof(Reading).GetProperty(nameof(Reading.Sensor));
    private static readonly PropertyInfo s_value = typeof(Reading).GetProperty(nameof(Reading.Value));

    /// <summary>
    /// Creates a query in which <c>Where</c> and <c>Select</c> alternate.
    /// </summary>
    /// <param name="operators">The number of operators.</param>
    /// <param name="seed">
    /// Determines the constants. Trees with different seeds have the same shape but different constants.
    /// </param>
    /// <param name="innermostSeed">
    /// Determines the constants of the first operator, which is the innermost call. The default is <paramref name="seed"/>.
    /// </param>
    public static Expression<Func<IEnumerable<Reading>, IEnumerable<Reading>>> Create(int operators, int seed, int? innermostSeed = null)
    {
        var readings = Expression.Parameter(typeof(IEnumerable<Reading>), "readings");

        Expression body = readings;

        for (var i = 0; i < operators; i++)
        {
            var value = (i == 0 ? innermostSeed ?? seed : seed) + i;

            body = i % 2 == 0
                ? Expression.Call(s_where, body, CreatePredicate(value))
                : Expression.Call(s_select, body, CreateSelector(value));
        }

        return Expression.Lambda<Func<IEnumerable<Reading>, IEnumerable<Reading>>>(body, readings);
    }

    /// <summary>
    /// Creates <c>reading => reading.Value > -value &amp;&amp; reading.Sensor != "sensor-value"</c>. It accepts
    /// every reading that has a positive value and another name.
    /// </summary>
    private static Expression<Func<Reading, bool>> CreatePredicate(int value)
    {
        var reading = Expression.Parameter(typeof(Reading), "reading");

        return Expression.Lambda<Func<Reading, bool>>(
            Expression.AndAlso(
                Expression.GreaterThan(Expression.Property(reading, s_value), Expression.Constant(-(double)value)),
                Expression.NotEqual(Expression.Property(reading, s_sensor), Expression.Constant(FormattableString.Invariant($"sensor-{value}")))),
            reading);
    }

    /// <summary>
    /// Creates <c>reading => new Reading { Sensor = reading.Sensor, Value = reading.Value * 1.5 + value }</c>.
    /// </summary>
    private static Expression<Func<Reading, Reading>> CreateSelector(int value)
    {
        var reading = Expression.Parameter(typeof(Reading), "reading");

        return Expression.Lambda<Func<Reading, Reading>>(
            Expression.MemberInit(
                Expression.New(typeof(Reading)),
                Expression.Bind(s_sensor, Expression.Property(reading, s_sensor)),
                Expression.Bind(
                    s_value,
                    Expression.Add(
                        Expression.Multiply(Expression.Property(reading, s_value), Expression.Constant(1.5)),
                        Expression.Constant((double)value)))),
            reading);
    }

    private static MethodInfo MethodOf(Expression<Func<IEnumerable<Reading>, IEnumerable<Reading>>> call) => ((MethodCallExpression)call.Body).Method;
}

public class Reading
{
    public string Sensor { get; set; }
    public double Value { get; set; }
}
