// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The work on an expression between a user who writes a query and an engine that can compile it, by the
// number of operators in the query. The question is which step is expensive:
//
//   - Client_BuildQuery: the user's code calls the operators, which creates the expression tree;
//   - Client_Subscribe: the same, and SubscribeAsync, which normalizes the expression: it evaluates captured
//     variables, and replaces every operator and source with a parameter that has the name of its URI. It also
//     packs the arguments of each one in a tuple, which the library leaves to the host but the service needs;
//   - Service_ToSynchronous: the service replaces the asynchronous client types with those of an engine;
//   - Service_Bind: the service replaces the parameters with calls to an IReactive.
//
// The service steps use a new rewriter and a new binder each time, as a service does for each request. Both keep
// what they found in an expression, so using them again would skip some of the work.
//
// These run once for each request, not for each event. Serialization is not included: see
// SerializationHelpersBenchmarks in Perf.Reaqtor.Hosting.Shared. Nor is the compilation in the engine: see
// SubscriptionCreationBenchmarks in Perf.Reaqtor.QueryEngine.
//
// The client's service provider only keeps the expression, so there is no communication. The process is warm.
//

using System.Linq.Expressions;

using BenchmarkDotNet.Attributes;

using Reaqtor;
using Reaqtor.Service.Core;

namespace Perf.Reaqtor.Client;

public class ClientToServiceBenchmarks
{
    private static readonly Uri s_subscriptionUri = new("perf://subscription/1");
    private static readonly Dictionary<Type, Type> s_typeMap = [];

    private readonly ExpressionReceiver _receiver = new();

    private IAsyncReactiveQbservable<int> _source;
    private IAsyncReactiveQbserver<int> _sink;
    private Expression _received;
    private Expression _synchronous;

    /// <summary>The number of operators. Half of them are Where, and half are Select.</summary>
    [Params(2, 16)]
    public int Operators { get; set; }

    [GlobalSetup]
    public async Task Setup()
    {
        var context = new BenchmarkClientContext(_receiver);
        _source = context.GetObservable<int>(new Uri("perf://source"));
        _sink = context.GetObserver<int>(new Uri("perf://sink"));

        await Client_Subscribe().ConfigureAwait(false);
        _received = _receiver.Expression;
        _synchronous = Service_ToSynchronous();

        //
        // After normalization, every operator, the source and the sink are free variables. After binding, none are.
        //
        Check(Count(_received, IsResource) == Operators + 2, "normalized expression");
        Check(Count(_received, IsCapturedVariable) == 0, "value of the captured variables");
        Check(_synchronous.Type == typeof(IReactiveQubscription), "synchronous expression");
        Check(Count(Service_Bind(), IsResource) == 0, "bound expression");
    }

    [Benchmark]
    public IAsyncReactiveQbservable<int> Client_BuildQuery()
    {
        var query = _source;

        for (var i = 0; i < Operators / 2; i++)
        {
            var captured = i;

            query = query.Where(x => x > captured).Select(x => x + captured);
        }

        return query;
    }

    [Benchmark(Baseline = true)]
    public Task<IAsyncReactiveQubscription> Client_Subscribe() => Client_BuildQuery().SubscribeAsync(_sink, s_subscriptionUri, state: null, CancellationToken.None);

    [Benchmark]
    public Expression Service_ToSynchronous() => new AsyncToSyncRewriter(s_typeMap).Rewrite(_received);

    [Benchmark]
    public Expression Service_Bind() => new UriToReactiveBinder().BindSubscription(_synchronous, s_subscriptionUri, state: null);

    private static bool IsResource(Expression expression) =>
        expression is ParameterExpression { Name: { } name } && name.StartsWith("perf://", StringComparison.Ordinal);

    private static bool IsCapturedVariable(Expression expression) => expression is MemberExpression { Expression: ConstantExpression };

    private static int Count(Expression expression, Func<Expression, bool> predicate)
    {
        var counter = new Counter(predicate);
        counter.Visit(expression);

        return counter.Matches;
    }

    private static void Check(bool condition, string what)
    {
        if (!condition)
        {
            throw new InvalidOperationException($"The {what} is not as expected.");
        }
    }

    private sealed class Counter(Func<Expression, bool> predicate) : ExpressionVisitor
    {
        public int Matches { get; private set; }

        public override Expression Visit(Expression node)
        {
            if (node != null && predicate(node))
            {
                Matches++;
            }

            return base.Visit(node);
        }
    }
}
