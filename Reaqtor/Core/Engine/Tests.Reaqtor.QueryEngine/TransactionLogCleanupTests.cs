// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Collections;
using System.Globalization;

using Reaqtor;
using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;

namespace Tests.Reaqtor.QueryEngine;

/// <summary>
/// Tests for the cleanup of the transaction log, which runs in the background after a checkpoint.
/// </summary>
[TestClass]
public class TransactionLogCleanupTests : PhysicalTimeEngineTest
{
    private const string MetadataTable = "TxMetadata";
    private const string LatestKey = "Latest";
    private const string ActiveCountKey = "ActiveCount";
    private const string HeldCountKey = "HeldCount";

    private static readonly Uri s_sub1 = new("test://sub1");
    private static readonly Uri s_sub2 = new("test://sub2");
    private static readonly Uri s_sub3 = new("test://sub3");

#pragma warning disable IDE0060 // Remove unused parameter (MSTest)
    [ClassInitialize]
    public static void ClassSetup(TestContext ignored) => PhysicalTimeEngineTest.ClassSetup();
#pragma warning restore IDE0060 // Remove unused parameter

    [ClassCleanup]
    public static void ClassTeardown() => PhysicalTimeEngineTest.ClassCleanup();

    [TestInitialize]
    public void TestSetup() => base.Setup();

    [TestCleanup]
    public void TestTeardown() => base.Cleanup();

    [TestMethod]
    public async Task Recover_AfterCleanupOverlapsNextCheckpoint_KeepsLoggedOperations()
    {
        var kvs = new SlowCleanupStore();

        InMemoryStateStore state;

        await using (var qe1 = CreateQueryEngine(kvs))
        {
            var deleted = await SubscribeAsync(qe1, s_sub1);

            using var hold = kvs.HoldNextCleanup();
            state = Checkpoint(qe1);

            // These operations are in the transaction log only.
            await SubscribeAsync(qe1, s_sub2);
            await deleted.DisposeAsync(CancellationToken.None);

            using var writer = new FailingStateWriter();
            var checkpoint = qe1.CheckpointAsync(writer);

            // Give the checkpoint the opportunity to take its snapshot while the cleanup is still running.
            await Task.WhenAny(writer.CommitStarted, Task.Delay(TimeSpan.FromMilliseconds(250)));

            await kvs.ReleaseCleanupAsync().WaitAsync(Timeout);

            writer.Fail();
            await Assert.ThrowsExactlyAsync<IOException>(() => checkpoint.WaitAsync(Timeout));

            Crash();
        }

        await using var qe2 = CreateQueryEngine(kvs);

        Recover(qe2, state);

        Assert.IsTrue(qe2.ReactiveService.Subscriptions.ContainsKey(s_sub2), "The created subscription is lost.");
        Assert.IsFalse(qe2.ReactiveService.Subscriptions.ContainsKey(s_sub1), "The deleted subscription is back.");
    }

    [TestMethod]
    public async Task Checkpoint_WhileCleanupIsRunning_DoesNotPauseEngine()
    {
        var kvs = new SlowCleanupStore();

        await using var qe = CreateQueryEngine(kvs);

        await SubscribeAsync(qe, s_sub1);

        using var hold = kvs.HoldNextCleanup();
        Checkpoint(qe);

        var paused = false;
        qe.SchedulerPausing += (o, e) => paused = true;

        await SubscribeAsync(qe, s_sub2);

        using var writer = new InMemoryStateWriter(new InMemoryStateStore("next"), CheckpointKind.Full);
        var checkpoint = qe.CheckpointAsync(writer);

        // This waits forever if the checkpoint has the lock for create and delete operations.
        await SubscribeAsync(qe, s_sub3).WaitAsync(Timeout);

        Assert.IsFalse(checkpoint.IsCompleted);
        Assert.IsFalse(paused);

        await kvs.ReleaseCleanupAsync().WaitAsync(Timeout);
        await checkpoint.WaitAsync(Timeout);

        Assert.IsTrue(paused);
    }

    [TestMethod]
    public async Task Checkpoint_WhileCleanupIsRunning_CanBeCanceled()
    {
        var kvs = new SlowCleanupStore();

        await using var qe = CreateQueryEngine(kvs);

        await SubscribeAsync(qe, s_sub1);

        using var hold = kvs.HoldNextCleanup();
        Checkpoint(qe);

        using var cancel = new CancellationTokenSource();
        using var writer = new InMemoryStateWriter(new InMemoryStateStore("next"), CheckpointKind.Full);
        var checkpoint = qe.CheckpointAsync(writer, cancel.Token);

        await cancel.CancelAsync();
        await Assert.ThrowsAsync<OperationCanceledException>(() => checkpoint.WaitAsync(Timeout));

        await kvs.ReleaseCleanupAsync().WaitAsync(Timeout);

        // The engine can still make checkpoints.
        Checkpoint(qe);
    }

    [TestMethod]
    public async Task Checkpoint_WhileCleanupIsRunning_EndsWhenEngineIsUnloaded()
    {
        var kvs = new SlowCleanupStore();

        await using var qe = CreateQueryEngine(kvs);

        await SubscribeAsync(qe, s_sub1);

        using var hold = kvs.HoldNextCleanup();
        Checkpoint(qe);

        using var writer = new InMemoryStateWriter(new InMemoryStateStore("next"), CheckpointKind.Full);
        var checkpoint = qe.CheckpointAsync(writer);

        Assert.IsFalse(checkpoint.IsCompleted);

        // The cleanup is still running, so only the unload can end the wait.
        await qe.UnloadAsync().WaitAsync(Timeout);

        var ex = await Assert.ThrowsExactlyAsync<EngineUnloadedException>(() => checkpoint.WaitAsync(Timeout));
        Assert.IsInstanceOfType<OperationCanceledException>(ex.InnerException);
    }

    [TestMethod]
    public async Task Recover_FromStoreWithTooLowHeldCount_KeepsLoggedOperations()
    {
        var kvs = new SlowCleanupStore();

        InMemoryStateStore state;

        await using (var qe1 = CreateQueryEngine(kvs))
        {
            await SubscribeAsync(qe1, s_sub1);
            state = Checkpoint(qe1);

            await SubscribeAsync(qe1, s_sub2);

            using var writer = new FailingStateWriter();
            writer.Fail();
            await Assert.ThrowsExactlyAsync<IOException>(() => qe1.CheckpointAsync(writer));

            Crash();
        }

        Assert.AreEqual((3, 2, 2), (kvs.GetMetadata(LatestKey), kvs.GetMetadata(ActiveCountKey), kvs.GetMetadata(HeldCountKey)));

        // Earlier versions could leave the store like this.
        await kvs.SetMetadataAsync(HeldCountKey, 1);

        await using var qe2 = CreateQueryEngine(kvs);

        Recover(qe2, state);

        Assert.IsTrue(qe2.ReactiveService.Subscriptions.ContainsKey(s_sub1));
        Assert.IsTrue(qe2.ReactiveService.Subscriptions.ContainsKey(s_sub2), "The created subscription is lost.");
    }

    private static async Task<IAsyncReactiveQubscription> SubscribeAsync(CheckpointingQueryEngine engine, Uri uri)
    {
        var ctx = new TupletizingClientContext(engine.ServiceProvider);

        var source = ctx.GetObservable<string, int>(MockObservableUri)(uri.Host);
        var sink = ctx.GetObserver<string, int>(MockObserverUri)(uri.Host);

        return await source.SubscribeAsync(sink, uri, null, CancellationToken.None);
    }

    /// <summary>
    /// State writer whose commit fails when the test says so.
    /// </summary>
    private sealed class FailingStateWriter : IStateWriter
    {
        private readonly TaskCompletionSource _commitStarted = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _fail = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Task CommitStarted => _commitStarted.Task;

        public CheckpointKind CheckpointKind => CheckpointKind.Full;

        public void Fail() => _fail.TrySetResult();

        public async Task CommitAsync(CancellationToken token, IProgress<int> progress)
        {
            _commitStarted.TrySetResult();

            await _fail.Task.WaitAsync(token);

            throw new IOException("The state store is not available.");
        }

        public void DeleteItem(string category, string key)
        {
        }

        public Stream GetItemWriter(string category, string key) => new MemoryStream();

        public void Rollback()
        {
        }

        public void Dispose()
        {
        }
    }

    /// <summary>
    /// Key/value store that can delay the commit of a transaction log cleanup.
    /// </summary>
    private sealed class SlowCleanupStore : IKeyValueStore
    {
        private readonly InMemoryKeyValueStore _store = new();
        private Cleanup _next;
        private Cleanup _held;

        /// <summary>
        /// Delays the next cleanup until <see cref="ReleaseCleanupAsync"/> is called or the result is disposed. A test
        /// has to dispose the result before the engine, because the engine waits for the cleanup.
        /// </summary>
        public IDisposable HoldNextCleanup() => _next = _held = new Cleanup();

        public Task ReleaseCleanupAsync()
        {
            _held.Release.TrySetResult();

            return _held.Finished.Task;
        }

        public int GetMetadata(string key)
        {
            using var transaction = _store.CreateTransaction();
            using var reader = new BinaryReader(new MemoryStream(transaction[MetadataTable, key]));

            return int.Parse(reader.ReadString(), CultureInfo.InvariantCulture);
        }

        public async Task SetMetadataAsync(string key, int value)
        {
            var stream = new MemoryStream();

            using (var writer = new BinaryWriter(stream))
            {
                writer.Write(value.ToString(CultureInfo.InvariantCulture));
            }

            using var transaction = _store.CreateTransaction();
            transaction.Update(MetadataTable, key, stream.ToArray());
            await transaction.CommitAsync(CancellationToken.None);
        }

        public IKeyValueStoreTransaction CreateTransaction() => new Transaction(this, _store.CreateTransaction());

        public IKeyValueTable<string, byte[]> GetTable(string name) => new Table(name);

        private sealed class Cleanup : IDisposable
        {
            public TaskCompletionSource Release { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

            public void Dispose() => Release.TrySetResult();
        }

        private sealed class Transaction(SlowCleanupStore parent, IKeyValueStoreTransaction transaction) : IKeyValueStoreTransaction
        {
            private bool _updatesHeldCount;
            private bool _updatesLatest;

            public byte[] this[string tableName, string key] => transaction[tableName, key];

            public void Add(string tableName, string key, byte[] value) => transaction.Add(tableName, key, value);

            public bool Contains(string tableName, string key) => transaction.Contains(tableName, key);

            public void Update(string tableName, string key, byte[] value)
            {
                _updatesHeldCount |= tableName == MetadataTable && key == HeldCountKey;
                _updatesLatest |= tableName == MetadataTable && key == LatestKey;

                transaction.Update(tableName, key, value);
            }

            public void Remove(string tableName, string key) => transaction.Remove(tableName, key);

            public IEnumerator<KeyValuePair<string, byte[]>> GetEnumerator(string tableName) => transaction.GetEnumerator(tableName);

            public async Task CommitAsync(CancellationToken token)
            {
                // Only a cleanup changes the held count without starting a new log.
                var cleanup = _updatesHeldCount && !_updatesLatest ? Interlocked.Exchange(ref parent._next, null) : null;

                if (cleanup == null)
                {
                    await transaction.CommitAsync(token);
                    return;
                }

                await cleanup.Release.Task;
                await transaction.CommitAsync(token);
                cleanup.Finished.TrySetResult();
            }

            public void Rollback() => transaction.Rollback();

            public void Dispose() => transaction.Dispose();
        }

        private sealed class Table(string name) : IKeyValueTable<string, byte[]>
        {
            public ITransactedKeyValueTable<string, byte[]> Enter(IKeyValueStoreTransaction transaction) => new TransactedTable(name, transaction);
        }

        private sealed class TransactedTable(string name, IKeyValueStoreTransaction transaction) : ITransactedKeyValueTable<string, byte[]>
        {
            public byte[] this[string key] => transaction[name, key];

            public void Add(string key, byte[] value) => transaction.Add(name, key, value);

            public bool Contains(string key) => transaction.Contains(name, key);

            public void Update(string key, byte[] value) => transaction.Update(name, key, value);

            public void Remove(string key) => transaction.Remove(name, key);

            public IEnumerator<KeyValuePair<string, byte[]>> GetEnumerator() => transaction.GetEnumerator(name);

            IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
        }
    }
}
