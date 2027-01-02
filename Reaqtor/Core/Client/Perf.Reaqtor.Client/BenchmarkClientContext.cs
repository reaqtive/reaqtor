// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.CompilerServices;
using System.Linq.Expressions;
using System.Reflection;

using Reaqtor;

namespace Perf.Reaqtor.Client;

/// <summary>
/// A client that can only create subscriptions.
/// </summary>
internal sealed class BenchmarkClientContext : ReactiveClientContext
{
    public BenchmarkClientContext(IReactiveClientServiceProvider provider)
        : this(new TupletizingExpressionServices(), provider)
    {
    }

    private BenchmarkClientContext(ReactiveExpressionServices expressionServices, IReactiveClientServiceProvider provider)
        : base(expressionServices, new ReactiveClientProxy(provider, expressionServices), definitionProxy: null, metadataProxy: null)
    {
    }

    private sealed class TupletizingExpressionServices() : ReactiveExpressionServices(typeof(IReactiveClientProxy))
    {
        public override Expression Normalize(Expression expression) => new InvocationTupletizer().Visit(base.Normalize(expression));
    }

    /// <summary>
    /// Turns f(x, y) into f((x, y)) if f is a free variable, and so stands for a resource. The hosts in the samples
    /// do the same.
    /// </summary>
    private sealed class InvocationTupletizer : ScopedExpressionVisitor<ParameterExpression>
    {
        protected override Expression VisitInvocation(InvocationExpression node)
        {
            var function = Visit(node.Expression);
            var arguments = Visit(node.Arguments);

            if (function is ParameterExpression resource && arguments.Count > 0 && !TryLookup(resource, out _))
            {
                var tuple = ExpressionTupletizer.Pack(arguments);

                return Expression.Invoke(Expression.Parameter(Expression.GetDelegateType(tuple.Type, node.Type), resource.Name), tuple);
            }

            return node.Update(function, arguments);
        }

        protected override ParameterExpression GetState(ParameterExpression parameter) => parameter;
    }
}

/// <summary>
/// Stands in for the connection to the service, and keeps the last expression that the client sent.
/// </summary>
internal sealed class ExpressionReceiver : IReactiveClientServiceProvider
{
    public Expression Expression { get; private set; }

    public Task CreateSubscriptionAsync(Uri subscriptionUri, Expression subscription, object state, CancellationToken token)
    {
        Expression = subscription;

        return Task.CompletedTask;
    }

    public Task DeleteSubscriptionAsync(Uri subscriptionUri, CancellationToken token) => throw new NotSupportedException();

    public Task CreateStreamAsync(Uri streamUri, Expression stream, object state, CancellationToken token) => throw new NotSupportedException();

    public Task DeleteStreamAsync(Uri streamUri, CancellationToken token) => throw new NotSupportedException();

    public Task<IAsyncReactiveObserver<T>> GetObserverAsync<T>(Uri observerUri, CancellationToken token) => throw new NotSupportedException();
}

/// <summary>
/// The operators as a client library declares them. The attribute gives the URI that replaces the method.
/// </summary>
internal static class Operators
{
    [KnownResource("perf://operator/where")]
    public static IAsyncReactiveQbservable<T> Where<T>(this IAsyncReactiveQbservable<T> source, Expression<Func<T, bool>> predicate) =>
        source.Provider.CreateQbservable<T>(
            Expression.Call(
                ((MethodInfo)MethodBase.GetCurrentMethod()).MakeGenericMethod(typeof(T)),
                source.Expression,
                predicate));

    [KnownResource("perf://operator/select")]
    public static IAsyncReactiveQbservable<R> Select<T, R>(this IAsyncReactiveQbservable<T> source, Expression<Func<T, R>> selector) =>
        source.Provider.CreateQbservable<R>(
            Expression.Call(
                ((MethodInfo)MethodBase.GetCurrentMethod()).MakeGenericMethod(typeof(T), typeof(R)),
                source.Expression,
                selector));
}
