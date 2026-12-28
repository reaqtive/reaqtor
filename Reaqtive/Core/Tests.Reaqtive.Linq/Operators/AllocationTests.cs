// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using Reaqtive;

namespace Test.Reaqtive.Operators;

/// <summary>
/// Checks that operators that were measured as free of allocations for each event stay that way.
/// </summary>
[TestClass]
public class AllocationTests
{
    [TestMethod]
    public void Where_OnNext_DoesNotAllocate() => OnNext_DoesNotAllocate(source => source.Where(x => x > 0), expected: 1);

    [TestMethod]
    public void Where_OnNext_Filtered_DoesNotAllocate() => OnNext_DoesNotAllocate(source => source.Where(x => x < 0), expected: 0);

    [TestMethod]
    public void Select_OnNext_DoesNotAllocate() => OnNext_DoesNotAllocate(source => source.Select(x => x + 1), expected: 2);

    private static void OnNext_DoesNotAllocate(Func<ISubscribable<int>, ISubscribable<int>> query, int expected)
    {
        var source = new SimpleSubject<int>();

        var received = 0;

        using var subscription = query(source).Subscribe(Observer.Create<int>(x => received += x));

        SubscriptionInitializeVisitor.Subscribe(subscription);
        SubscriptionInitializeVisitor.Start(subscription);

        source.OnNext(1);

        Assert.AreEqual(expected, received);

        AllocationAssert.DoesNotAllocate(() => source.OnNext(1));
    }
}
