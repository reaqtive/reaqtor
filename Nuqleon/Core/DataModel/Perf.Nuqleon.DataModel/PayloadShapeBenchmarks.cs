// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

//
// The cost of the JSON serializer of the data model, by the shape of the data. The question is which shapes
// are expensive to write and to read, in time and in memory.
//
// SerializationBenchmarks compares serializers for ordinary entity types. The shapes here take other paths
// through the JSON serializer, or show how a cost grows:
//
//   - Int32: almost no data, so this is the fixed cost of a call;
//   - Dictionary: the values have the static type Object, so their types are only known at run time;
//   - Tuple and Anonymous: types without a default constructor;
//   - LargeString (64K characters) and LargeArray (10,000 numbers): much data in few objects.
//
// CreateAndSerialize makes a new serializer for each call, as SerializationHelpers in Reaqtor.Hosting.Shared
// does. The process is warm, so this shows what a serializer keeps for itself, and not the first use of a
// type: see ProcessFirstUseBenchmarks for that.
//
// The output stream is used again and has its final size, so its buffer is not part of the results.
//

using BenchmarkDotNet.Attributes;

using Nuqleon.DataModel.Serialization.Json;

namespace Perf.Nuqleon.DataModel;

public enum PayloadShape
{
    Int32,
    Dictionary,
    Tuple,
    Anonymous,
    LargeString,
    LargeArray,
}

public class PayloadShapeBenchmarks
{
    private Operations _operations;

    [ParamsAllValues]
    public PayloadShape Shape { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _operations = Shape switch
        {
            PayloadShape.Int32 => Create(42),
            PayloadShape.Dictionary => Create(Enumerable.Range(0, 20).ToDictionary(i => "key" + i, i => i % 2 == 0 ? (object)(long)i : "value" + i)),
            PayloadShape.Tuple => Create(Tuple.Create(42, "Bart", 0.25, true)),
            PayloadShape.Anonymous => Create(new { Id = 42, Name = "Bart", Weight = 0.25, Active = true }),
            PayloadShape.LargeString => Create(new string('x', 64 * 1024)),
            PayloadShape.LargeArray => Create(Enumerable.Range(0, 10_000).ToArray()),
            _ => throw new NotSupportedException($"There is no payload of shape '{Shape}'."),
        };

        _operations.Verify();
    }

    [GlobalCleanup]
    public void Cleanup() => _operations.Dispose();

    [BenchmarkCategory("Serialize"), Benchmark(Baseline = true)]
    public long Serialize() => _operations.Serialize();

    [BenchmarkCategory("Serialize"), Benchmark]
    public long CreateAndSerialize() => _operations.CreateAndSerialize();

    [BenchmarkCategory("Deserialize"), Benchmark(Baseline = true)]
    public long Deserialize() => _operations.Deserialize();

    private static Operations<T> Create<T>(T value) => new(value);

    /// <summary>
    /// Hides the type of the payload, because an anonymous type can't be a type argument of the benchmark class.
    /// </summary>
    private abstract class Operations : IDisposable
    {
        public abstract long Serialize();

        public abstract long CreateAndSerialize();

        /// <returns>The number of bytes read. Returning the data would box an <see cref="int"/>.</returns>
        public abstract long Deserialize();

        public abstract void Verify();

        public abstract void Dispose();
    }

    private sealed class Operations<T>(T value) : Operations
    {
        private readonly DataSerializer _serializer = DataSerializer.Create();
        private readonly MemoryStream _output = new();
        private MemoryStream _input;
        private T _result;

        public override long Serialize() => Serialize(_serializer, value);

        public override long CreateAndSerialize() => Serialize(DataSerializer.Create(), value);

        public override long Deserialize()
        {
            _input.Position = 0;

            _result = _serializer.Deserialize<T>(_input);

            return _input.Position;
        }

        public override void Verify()
        {
            Serialize();
            var expected = _output.ToArray();
            _input = new MemoryStream(expected);

            Check(_input.Length > 1, "the length of the output");

            Deserialize();
            Serialize(_serializer, _result);
            Check(_output.ToArray().AsSpan().SequenceEqual(expected), "the output after a round trip");

            CreateAndSerialize();
            Check(_output.ToArray().AsSpan().SequenceEqual(expected), "the output of a new serializer");
        }

        public override void Dispose()
        {
            _output.Dispose();
            _input?.Dispose();
        }

        private long Serialize(DataSerializer serializer, T data)
        {
            _output.SetLength(0);

            serializer.Serialize(data, _output);

            return _output.Length;
        }

        private static void Check(bool equal, string what)
        {
            if (!equal)
            {
                throw new InvalidOperationException($"The payload of type '{typeof(T)}' differs in {what}.");
            }
        }
    }
}
