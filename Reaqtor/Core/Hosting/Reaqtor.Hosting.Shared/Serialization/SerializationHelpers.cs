// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.Expressions;
using System.Linq.Expressions.Bonsai.Serialization;
using System.Memory;

using Nuqleon.DataModel.Serialization.Json;

using JsonExpression = Nuqleon.Json.Expressions.Expression;

namespace Reaqtor.Hosting.Shared.Serialization;

/// <summary>
/// Helper class to serialize and deserialize expressions and data model-
/// compliant objects.
/// </summary>
/// <remarks>
/// Creating a data serializer is expensive, because it builds metadata for each type it uses. Data serializers are
/// therefore kept for reuse. Expression serializers have state, such as the types of an expression, so each call to
/// serialize or deserialize an object uses a new one.
/// </remarks>
public class SerializationHelpers
{
    /// <summary>
    /// Pool of data serializers without data converters, shared by all instances.
    /// </summary>
    private static readonly ObjectPool<Session> s_sessions = CreateSessionPool([]);

    /// <summary>
    /// Pool of data serializers that use the data converters of this instance.
    /// </summary>
    private readonly ObjectPool<Session> _sessions;

    /// <summary>
    /// The data converters to use while deserializing.
    /// </summary>
    private readonly DataConverter[] _dataConverters;

    /// <summary>
    /// Initializes a new instance of the <see cref="SerializationHelpers"/> class
    /// to serialize and deserialize expressions and data model-compliant objects.
    /// </summary>
    public SerializationHelpers()
        : this([])
    {
    }

    /// <summary>
    /// Initializes a new instance of the <see cref="SerializationHelpers"/> class
    /// to serialize and deserialize expressions and data model-compliant objects.
    /// </summary>
    /// <param name="dataConverters">The data converters to use while deserializing.</param>
    public SerializationHelpers(DataConverter[] dataConverters)
    {
        _dataConverters = dataConverters;
        _sessions = dataConverters is null or { Length: 0 } ? s_sessions : CreateSessionPool(dataConverters);
    }

    /// <summary>
    /// Serializes the specified object. If the object contains expression
    /// trees, Bonsai representation is used to serialize those.
    /// </summary>
    /// <typeparam name="T">Type of the object that gets serialized.</typeparam>
    /// <param name="value">Object to serialize.</param>
    /// <param name="stream">The stream to serialize to.</param>
    /// <remarks>The use of a generic type parameter allows for "typed nulls".</remarks>
    public void Serialize<T>(T value, Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var session = Enter();

        try
        {
            session.DataSerializer.Serialize<T>(value, stream);
        }
        finally
        {
            Exit(session);
        }
    }

    /// <summary>
    /// Deserializes the specified serialization payload to an instance of
    /// the specified type.
    /// </summary>
    /// <typeparam name="T">Type of the deserialized object.</typeparam>
    /// <param name="stream">Serialized representation of the object.</param>
    /// <returns>
    /// Instance of the specified type resulting from deserializing the
    /// payload.
    /// </returns>
    /// <remarks>
    /// It is possible to deserialize an object to a different CLR type than
    /// the one that was used during serialization, as long as it has the
    /// same data model projection.
    /// </remarks>
    /// <exception cref="Nuqleon.DataModel.Serialization.Json.DataSerializerException">
    /// if a JsonException was thrown during deserialization of <c>json</c></exception>
    public T Deserialize<T>(Stream stream)
    {
        ArgumentNullException.ThrowIfNull(stream);

        var session = Enter();

        try
        {
            return session.DataSerializer.Deserialize<T>(stream);
        }
        finally
        {
            Exit(session);
        }
    }

    /// <summary>
    /// Creates an expression serializer.
    /// </summary>
    /// <returns>An expression serializer.</returns>
    /// <remarks>
    /// This gets called for each call to serialize or deserialize an object.
    /// </remarks>
    protected virtual IExpressionSerializer CreateExpressionSerializer()
    {
        return new SerializationHelpersExpressionSerializer(this);
    }

    private static ObjectPool<Session> CreateSessionPool(DataConverter[] dataConverters) => new(() => new Session(dataConverters));

    private Session Enter()
    {
        var expressionSerializer = CreateExpressionSerializer();

        ArgumentNullException.ThrowIfNull(expressionSerializer);

        var session = _sessions.Allocate();

        session.Enter(expressionSerializer);

        return session;
    }

    private void Exit(Session session)
    {
        session.Exit();

        _sessions.Free(session);
    }

    /// <summary>
    /// A data serializer, and the expression serializer of the call that uses it. Only one call at a time uses a session.
    /// </summary>
    private sealed class Session : IExpressionSerializer
    {
        private IExpressionSerializer _expressionSerializer;
        private JsonDataSerializer _previousDataSerializer;

        public Session(DataConverter[] dataConverters)
        {
            DataSerializer = new JsonDataSerializer(this, includePrivate: false, dataConverters);
        }

        public JsonDataSerializer DataSerializer { get; }

        public void Enter(IExpressionSerializer expressionSerializer)
        {
            _expressionSerializer = expressionSerializer;

            if (expressionSerializer is SerializationHelpersExpressionSerializer helpersExpressionSerializer)
            {
                _previousDataSerializer = helpersExpressionSerializer.DataSerializer;
                helpersExpressionSerializer.DataSerializer = DataSerializer;
            }
        }

        public void Exit()
        {
            // NB: The expression serializer can outlive the call, so it should not keep using the data serializer.
            if (_expressionSerializer is SerializationHelpersExpressionSerializer helpersExpressionSerializer)
            {
                helpersExpressionSerializer.DataSerializer = _previousDataSerializer;
            }

            _expressionSerializer = null;
            _previousDataSerializer = null;
        }

        ExpressionSlim IExpressionSerializer.Lift(Expression expression) => _expressionSerializer.Lift(expression);

        Expression IExpressionSerializer.Reduce(ExpressionSlim expression) => _expressionSerializer.Reduce(expression);

        string IExpressionSerializer.Serialize(ExpressionSlim expression) => _expressionSerializer.Serialize(expression);

        ExpressionSlim IExpressionSerializer.Deserialize(string expression) => _expressionSerializer.Deserialize(expression);
    }

    /// <summary>
    /// Simple expression serializer class using data serialization hooks.
    /// </summary>
    protected class SerializationHelpersExpressionSerializer : BonsaiExpressionSerializer
    {
        private readonly SerializationHelpers _parent;

        /// <summary>
        /// Instantiate the expression serializer.
        /// </summary>
        /// <param name="parent">The parent serialization helpers.</param>
        public SerializationHelpersExpressionSerializer(SerializationHelpers parent)
        {
            _parent = parent;
        }

        /// <summary>
        /// The data serializer used to serialize constants.
        /// </summary>
        internal JsonDataSerializer DataSerializer { get; set; }

        private ExpressionToExpressionSlimConverter Lifter => field ??= CreateLifter();

        private ExpressionSlimToExpressionConverter Reducer => field ??= CreateReducer();

        /// <summary>
        /// Method to reduce a slim expression to an expression.
        /// </summary>
        /// <param name="expression">A slim expression.</param>
        /// <returns>The expression represented by the slim expression.</returns>
        public override Expression Reduce(ExpressionSlim expression)
        {
            return Reducer.Visit(expression);
        }

        /// <summary>
        /// Method to lift an expression to a slim expression.
        /// </summary>
        /// <param name="expression">An expression.</param>
        /// <returns>A slim representation of the expression.</returns>
        public override ExpressionSlim Lift(Expression expression)
        {
            return Lifter.Visit(expression);
        }

        /// <summary>
        /// Creates the expression to expression slim lifter for the serializer instance.
        /// </summary>
        /// <returns>An expression to expression slim lifter.</returns>
        /// <remarks>
        /// This function should be called at most once.
        /// </remarks>
        protected virtual ExpressionToExpressionSlimConverter CreateLifter()
        {
            return new ExpressionToExpressionSlimConverter();
        }

        /// <summary>
        /// Creates the expression slim to expression reducer for the serializer instance.
        /// </summary>
        /// <returns>An expression slim to expression reducer.</returns>
        /// <remarks>
        /// This function should be called at most once.
        /// </remarks>
        protected virtual ExpressionSlimToExpressionConverter CreateReducer()
        {
            return new ExpressionSlimToExpressionConverter();
        }

        /// <summary>
        /// Gets a delegate that can be used to deserialize constant values.
        /// </summary>
        /// <param name="type">The constant value type.</param>
        /// <returns>A delegate to deserialize constant values.</returns>
        protected sealed override Func<JsonExpression, object> GetConstantDeserializer(Type type)
        {
            EnsureSerializer();
            return json => JsonConstantSerializer.Deserialize(DataSerializer, json, type);
        }

        /// <summary>
        /// Gets a delegate that can be used to serialize constant values.
        /// </summary>
        /// <param name="type">The constant value type.</param>
        /// <returns>A delegate to serialize constant values.</returns>
        protected sealed override Func<object, JsonExpression> GetConstantSerializer(Type type)
        {
            EnsureSerializer();
            return value => JsonConstantSerializer.Serialize(DataSerializer, value);
        }

        private void EnsureSerializer()
        {
            DataSerializer ??= new JsonDataSerializer(this, includePrivate: false, _parent._dataConverters);
        }
    }
}
