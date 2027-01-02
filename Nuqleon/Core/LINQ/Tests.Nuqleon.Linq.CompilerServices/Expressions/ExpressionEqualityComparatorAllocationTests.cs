// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Linq.CompilerServices;
using System.Linq.Expressions;

namespace Tests.System.Linq.CompilerServices;

/// <summary>
/// Checks that a comparator that is used again does not allocate, as it was measured not to.
/// </summary>
[TestClass]
public class ExpressionEqualityComparatorAllocationTests
{
    [TestMethod]
    public void ExpressionEqualityComparator_Equals_Reused_DoesNotAllocate()
    {
        var comparator = new ExpressionEqualityComparator();

        var x = CreateQuery();
        var y = CreateQuery();

        Assert.AreNotSame(x, y);
        Assert.IsTrue(comparator.Equals(x, y));

        AllocationAssert.DoesNotAllocate(() =>
        {
            comparator.Clear();
            comparator.Equals(x, y);
        });
    }

    [TestMethod]
    public void ExpressionEqualityComparator_GetHashCode_Reused_DoesNotAllocate()
    {
        var comparator = new ExpressionEqualityComparator();

        var x = CreateQuery();

        AllocationAssert.DoesNotAllocate(() =>
        {
            comparator.Clear();
            comparator.GetHashCode(x);
        });
    }

    /// <summary>
    /// Creates a query with nested lambda expressions, member accesses, calls and constants.
    /// </summary>
    private static Expression<Func<IEnumerable<string>, IEnumerable<int>>> CreateQuery() => xs => xs.Where(x => x.Length > 1 && x != "foo").Select(x => x.Length * 2 + 1);
}
