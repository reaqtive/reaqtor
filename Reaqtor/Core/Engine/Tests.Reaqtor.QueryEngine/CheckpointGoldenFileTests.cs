// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Xml.Linq;

using Nuqleon.DataModel;

using Reaqtive.Expressions;

using Reaqtor.QueryEngine;
using Reaqtor.QueryEngine.KeyValueStore.InMemory;
using Reaqtor.QueryEngine.Mocks;

namespace Tests.Reaqtor.QueryEngine;

/// <summary>
/// Pins a complete checkpoint and transaction log, and checks that an engine can recover from the stored files.
/// </summary>
[TestClass]
public class CheckpointGoldenFileTests : PhysicalTimeEngineTest
{
    private static readonly Uri s_streamFactory = new("rx://subject/create");
    private static readonly Uri s_numbers = new("str:/numbers");
    private static readonly Uri s_readings = new("str:/readings");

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
    [DataRow(1)]
    [DataRow(2)]
    public async Task GoldenFile_Checkpoint_WriteAsync(int version)
    {
        var qe = CreateQueryEngine(version, new InMemoryKeyValueStore());

        await CreateSubscriptionsAsync(qe);
        SendFirstEvents(qe);

        GoldenFile.AssertMatches($"Checkpoint.v{version}.txt", GetEntries(Checkpoint(qe)), ignoreAssemblyVersions: true);

        RemoveQueryEngine(qe);
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(1, 2)]
    [DataRow(2, 1)]
    [DataRow(2, 2)]
    public void GoldenFile_Checkpoint_Read(int fileVersion, int engineVersion)
    {
        var store = new InMemoryStateStore("golden");

        foreach (var entry in GoldenFile.Read($"Checkpoint.v{fileVersion}.txt"))
        {
            var i = entry.Key.IndexOf(' ', StringComparison.Ordinal);
            store.AddOrUpdateItem(entry.Key[..i], entry.Key[(i + 1)..], GoldenFile.Decode(entry.Value));
        }

        // NB: The file says which version to read, whatever version the engine uses for writing.
        var qe = CreateQueryEngine(engineVersion, new InMemoryKeyValueStore());

        Recover(qe, store);

        // NB: These results depend on the events before the checkpoint, so they show that the operator state was loaded.
        Send(qe, s_numbers, 3, 4, 5);
        AssertValues("take", 3);
        AssertValues("distinct", 4, 5);

        Send(qe, s_readings, new Reading { Sensor = "a", Value = 1.0 }, new Reading { Sensor = "b", Value = 2.5 });
        AssertValues("readings", "b");

        CompleteNumbers(qe, expectedSum: 18);

        RemoveQueryEngine(qe);
    }

    [TestMethod]
    [DataRow(1)]
    [DataRow(2)]
    public async Task GoldenFile_TransactionLog_WriteAsync(int version)
    {
        var log = new InMemoryKeyValueStore();
        var qe = CreateQueryEngine(version, log);

        await CreateSubscriptionsAsync(qe);

        var stream = new MemoryStream();
        log.Save(stream);
        stream.Position = 0;

        GoldenFile.AssertMatches(
            $"TransactionLog.v{version}.txt",
            XDocument.Load(stream).Root.Elements("Entry").Select(e => KeyValuePair.Create(e.Attribute("Name").Value, GoldenFile.Encode(Convert.FromBase64String(e.Value)))),
            ignoreAssemblyVersions: true);

        RemoveQueryEngine(qe);
    }

    [TestMethod]
    [DataRow(1, 1)]
    [DataRow(1, 2)]
    [DataRow(2, 1)]
    [DataRow(2, 2)]
    public void GoldenFile_TransactionLog_Read(int fileVersion, int engineVersion)
    {
        var document = new XDocument(new XElement("Store",
            GoldenFile.Read($"TransactionLog.v{fileVersion}.txt").Select(entry => new XElement("Entry",
                new XAttribute("Name", entry.Key),
                new XCData(Convert.ToBase64String(GoldenFile.Decode(entry.Value)))))));

        var stream = new MemoryStream();
        document.Save(stream);
        stream.Position = 0;

        // NB: The file says which version to read, whatever version the engine uses for writing.
        var qe = CreateQueryEngine(engineVersion, InMemoryKeyValueStore.Load(stream));

        Recover(qe, new InMemoryStateStore("empty"));

        SendFirstEvents(qe);

        CompleteNumbers(qe, expectedSum: 6);

        RemoveQueryEngine(qe);
    }

    private CheckpointingQueryEngine CreateQueryEngine(int version, IKeyValueStore log)
    {
        return CreateQueryEngine("qe:/golden", GetScheduler(), new SerializationPolicy(DefaultExpressionPolicy.Instance, new Version(version, 0, 0, 0)), keyValueStore: log);
    }

    private static async Task CreateSubscriptionsAsync(CheckpointingQueryEngine qe)
    {
        // NB: Only operations through the client API are written to the transaction log.
        var ctx = GetQueryEngineAsyncReactiveService(qe);

        await ctx.GetStreamFactory<int, int>(s_streamFactory).CreateAsync(s_numbers, null, CancellationToken.None);
        await ctx.GetStreamFactory<Reading, Reading>(s_streamFactory).CreateAsync(s_readings, null, CancellationToken.None);

        var numbers = ctx.GetObservable<int>(s_numbers);
        var readings = ctx.GetObservable<Reading>(s_readings);

        await numbers.Where(x => x > 0).Take(4).SubscribeAsync(ctx.GetObserver<string, int>(MockObserverUri)("take"), new Uri("sub:/take"), null, CancellationToken.None);
        await numbers.DistinctUntilChanged(x => x).SubscribeAsync(ctx.GetObserver<string, int>(MockObserverUri)("distinct"), new Uri("sub:/distinct"), null, CancellationToken.None);
        await numbers.Sum().SubscribeAsync(ctx.GetObserver<string, int>(MockObserverUri)("sum"), new Uri("sub:/sum"), null, CancellationToken.None);
        await readings.DistinctUntilChanged(r => r.Value).Select(r => r.Sensor).SubscribeAsync(ctx.GetObserver<string, string>(MockObserverUri)("readings"), new Uri("sub:/readings"), null, CancellationToken.None);
    }

    private static void SendFirstEvents(CheckpointingQueryEngine qe)
    {
        Send(qe, s_numbers, 1, 2, 3);
        AssertValues("take", 1, 2, 3);
        AssertValues("distinct", 1, 2, 3);

        Send(qe, s_readings, new Reading { Sensor = "a", Value = 1.0 });
        AssertValues("readings", "a");
    }

    private static void CompleteNumbers(CheckpointingQueryEngine qe, int expectedSum)
    {
        Complete<int>(qe, s_numbers);
        AssertValues("sum", expectedSum);
    }

    private static void Send<T>(CheckpointingQueryEngine qe, Uri stream, params T[] values)
    {
        var observer = GetQueryEngineReactiveService(qe).GetObserver<T>(stream).Synchronize(qe.Scheduler);

        foreach (var value in values)
        {
            observer.OnNext(value);
        }
    }

    private static void Complete<T>(CheckpointingQueryEngine qe, Uri stream) => GetQueryEngineReactiveService(qe).GetObserver<T>(stream).Synchronize(qe.Scheduler).OnCompleted();

    private static void AssertValues<T>(string observer, params T[] expected)
    {
        var actual = MockObserver.Get<T>(observer);

        Assert.IsNotNull(actual, observer);
        Assert.IsTrue(actual.WaitForCount(expected.Length, Timeout), observer);
        CollectionAssert.AreEqual(expected, actual.Values.ToArray(), observer);
    }

    private static IEnumerable<KeyValuePair<string, string>> GetEntries(InMemoryStateStore store)
    {
        foreach (var category in store.GetCategories().Order(StringComparer.Ordinal))
        {
            store.TryGetItemKeys(category, out var keys);

            foreach (var key in keys.Order(StringComparer.Ordinal))
            {
                store.TryGetItem(category, key, out var value);

                yield return KeyValuePair.Create(category + " " + key, GoldenFile.Encode(value));
            }
        }
    }

    public class Reading
    {
        [Mapping("sensor")]
        public string Sensor { get; set; }

        [Mapping("value")]
        public double Value { get; set; }
    }
}
