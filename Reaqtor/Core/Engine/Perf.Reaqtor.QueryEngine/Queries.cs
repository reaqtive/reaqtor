// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Linq.CompilerServices;
using System.Linq.Expressions;

using Reaqtive;

using Reaqtor;
using Reaqtor.QueryEngine;

namespace Perf.Reaqtor.QueryEngine;

/// <summary>
/// One subscription in an engine, with the channel that feeds it and the sink that receives its results.
/// </summary>
internal sealed record Query(Uri Uri, Expression Expression, EventChannel<int> Channel, EventSink<int> Sink)
{
    public Task CreateAsync(CheckpointingQueryEngine engine) =>
        engine.ServiceProvider.CreateSubscriptionAsync(Uri, Expression, state: null, CancellationToken.None);

    public Task DeleteAsync(CheckpointingQueryEngine engine) =>
        engine.ServiceProvider.DeleteSubscriptionAsync(Uri, CancellationToken.None);
}

/// <summary>The operator that creates the inner sequences of a query.</summary>
public enum HigherOrderOperator
{
    Window,
    GroupBy,
}

/// <summary>
/// Creates the subscriptions that the benchmarks use. Those from <see cref="Create"/> all have this form, and pass on every event:
/// <code>source.Where(x => x != unique).Select(x => x + c1 - c2 ...).Scan(0, (sum, x) => sum + x).Subscribe(sink)</code>
/// </summary>
/// <remarks>
/// The expressions are in the form that a client library sends to an engine: operators are unbound
/// parameters, whose names are URIs, and their arguments are packed in a tuple. No client library is
/// involved, so none of its work is measured.
/// </remarks>
internal static class Queries
{
    public const string SynchronousSource = "perf://source/synchronous";
    public const string ScheduledSource = "perf://source/scheduled";
    public const string Where = "perf://operator/where";
    public const string Select = "perf://operator/select";
    public const string Scan = "perf://operator/scan";
    public const string Sink = "perf://observer/sink";

    public const string Window = "perf://operator/window";
    public const string GroupBy = "perf://operator/groupby";
    public const string SelectMany = "perf://operator/selectmany";
    public const string Sum = "perf://operator/sum";

    /// <summary>The number of groups that a query with GroupBy has.</summary>
    public const int Groups = 10;

    /// <summary>The number of events in a window. This is more than the number of events that open every group.</summary>
    public const int WindowSize = 2 * Groups;

    private const string Subscribe = "rx://observable/subscribe";

    /// <summary>The number of additions and subtractions in the selector.</summary>
    private const int SelectorOperations = 8;

    /// <summary>The number of queries that <see cref="Create"/> can make different by more than their constants.</summary>
    public const int MaxShapes = 1 << SelectorOperations;

    /// <param name="name">The name of the channel and the sink.</param>
    /// <param name="index">Selects the constants. No two indexes give the same expression.</param>
    /// <param name="shape">
    /// Selects the operations in the selector. Queries of the same shape differ in their constants only,
    /// so they share a compiled delegate and a template. All shapes have the same size.
    /// </param>
    /// <param name="source">The URI of the source.</param>
    public static Query Create(string name, int index, int shape = 0, string source = SynchronousSource)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(shape, MaxShapes);

        var events = Invoke<IReactiveQbservable<int>>(source, Expression.Constant(name));
        var filtered = Invoke<IReactiveQbservable<int>>(Where, events, Expression.Quote(Predicate(index)));
        var projected = Invoke<IReactiveQbservable<int>>(Select, filtered, Expression.Quote(Selector(shape)));
        Expression<Func<int, int, int>> accumulator = (sum, x) => sum + x;
        var accumulated = Invoke<IReactiveQbservable<int>>(Scan, projected, Expression.Constant(0), Expression.Quote(accumulator));
        return CreateSubscription(name, accumulated);
    }

    /// <summary>
    /// Creates a subscription that has inner subscriptions, in one of these forms:
    /// <code>source.Window(WindowSize).SelectMany(window => window.Sum()).Subscribe(sink)</code>
    /// <code>source.GroupBy(x => x % Groups).SelectMany(group => group).Subscribe(sink)</code>
    /// </summary>
    public static Query CreateHigherOrder(string name, HigherOrderOperator @operator)
    {
        var events = Invoke<IReactiveQbservable<int>>(SynchronousSource, Expression.Constant(name));

        if (@operator == HigherOrderOperator.Window)
        {
            var window = Expression.Parameter(typeof(IReactiveQbservable<int>), "window");
            var sum = Expression.Lambda<Func<IReactiveQbservable<int>, IReactiveQbservable<int>>>(Invoke<IReactiveQbservable<int>>(Sum, window), window);
            var windows = Invoke<IReactiveQbservable<IReactiveQbservable<int>>>(Window, events, Expression.Constant(WindowSize));

            return CreateSubscription(name, Invoke<IReactiveQbservable<int>>(SelectMany, windows, Expression.Quote(sum)));
        }

        Expression<Func<int, int>> key = x => x % Groups;
        Expression<Func<IReactiveGroupedQbservable<int, int>, IReactiveQbservable<int>>> merge = group => group;
        var groups = Invoke<IReactiveQbservable<IReactiveGroupedQbservable<int, int>>>(GroupBy, events, Expression.Quote(key));

        return CreateSubscription(name, Invoke<IReactiveQbservable<int>>(SelectMany, groups, Expression.Quote(merge)));
    }

    private static Query CreateSubscription(string name, Expression observable)
    {
        var sink = Invoke<IReactiveQbserver<int>>(Sink, Expression.Constant(name));

        //
        // A process can use the same name more than once, for example with an in-process toolchain.
        //
        var results = EventSink<int>.Get(name);
        results.Reset();

        return new Query(
            new Uri("perf://subscription/" + name),
            Invoke<IReactiveQubscription>(Subscribe, observable, sink),
            EventChannel<int>.Get(name),
            results);
    }

    public static Query[] CreateMany(string prefix, int count, int shapes = 1, string source = SynchronousSource) =>
        [.. Enumerable.Range(0, count).Select(i => Create(prefix + i.ToString(CultureInfo.InvariantCulture), i, i % shapes, source))];

    /// <summary>
    /// The result of the selector for an event, and so what one event adds to the sum.
    /// </summary>
    public static int Project(int value, int shape) => Selector(shape).Compile()(value);

    //
    // The events are not negative, so the predicate always holds.
    //

    private static Expression<Func<int, bool>> Predicate(int index)
    {
        var x = Expression.Parameter(typeof(int), "x");

        return Expression.Lambda<Func<int, bool>>(Expression.NotEqual(x, Expression.Constant(-1 - index)), x);
    }

    private static Expression<Func<int, int>> Selector(int shape)
    {
        var x = Expression.Parameter(typeof(int), "x");

        Expression body = x;

        for (var i = 0; i < SelectorOperations; i++)
        {
            var constant = Expression.Constant(i + 1);

            body = (shape & (1 << i)) == 0 ? Expression.Add(body, constant) : Expression.Subtract(body, constant);
        }

        return Expression.Lambda<Func<int, int>>(body, x);
    }

    private static InvocationExpression Invoke<TResult>(string uri, params Expression[] arguments)
    {
        var tuple = ExpressionTupletizer.Pack(arguments);
        var function = Expression.Parameter(typeof(Func<,>).MakeGenericType(tuple.Type, typeof(TResult)), uri);

        return Expression.Invoke(function, tuple);
    }
}
