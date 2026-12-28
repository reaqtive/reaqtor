// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Globalization;
using System.Text.Json.Serialization;

using Nuqleon.DataModel;

namespace Perf.Nuqleon.DataModel;

/// <summary>
/// Creates the objects that the benchmarks serialize. The values are fixed, so every run and every
/// serializer handles the same data.
/// </summary>
/// <remarks>
/// The types are data model entities. Both data model serializers write the mapping URI of a property and
/// not its name, so System.Text.Json is told to use the same names.
/// </remarks>
internal static class Payloads
{
    private const int LinesPerOrder = 3;
    private const int OrdersPerBatch = 100;

    public static T Create<T>() => (T)(typeof(T) switch
    {
        var t when t == typeof(Person) => (object)new Person { Name = "Bart", Age = 21 },
        var t when t == typeof(Order) => CreateOrder(1),
        var t when t == typeof(OrderBatch) => new OrderBatch { Orders = [.. Enumerable.Range(1, OrdersPerBatch).Select(CreateOrder)] },
        _ => throw new NotSupportedException($"There is no payload of type '{typeof(T)}'."),
    });

    private static Order CreateOrder(int id)
    {
        var suffix = id.ToString(CultureInfo.InvariantCulture);

        return new Order
        {
            Id = 1_000_000L + id,
            Created = new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(id),
            Paid = id % 2 == 0,
            Reference = id % 3 == 0 ? null : "REF-" + suffix,
            Customer = new Customer { Name = "Customer " + suffix, City = "London" },
            Tags = ["priority", "export", "tag-" + suffix],
            Lines =
            [
                .. Enumerable.Range(1, LinesPerOrder).Select(line => new OrderLine
                {
                    Sku = "SKU-" + suffix + "-" + line.ToString(CultureInfo.InvariantCulture),
                    Quantity = line,
                    Price = 12.5m * line,
                    Weight = line == 1 ? null : 0.25 * line,
                }),
            ],
        };
    }
}

/// <summary>The small payload: a flat object with two members.</summary>
public class Person
{
    [Mapping("perf://person/name"), JsonPropertyName("perf://person/name")]
    public string Name { get; set; }

    [Mapping("perf://person/age"), JsonPropertyName("perf://person/age")]
    public int Age { get; set; }
}

/// <summary>The nested payload: objects within objects, and lists of strings and objects.</summary>
public class Order
{
    [Mapping("perf://order/id"), JsonPropertyName("perf://order/id")]
    public long Id { get; set; }

    [Mapping("perf://order/created"), JsonPropertyName("perf://order/created")]
    public DateTime Created { get; set; }

    [Mapping("perf://order/paid"), JsonPropertyName("perf://order/paid")]
    public bool Paid { get; set; }

    [Mapping("perf://order/reference"), JsonPropertyName("perf://order/reference")]
    public string Reference { get; set; }

    [Mapping("perf://order/customer"), JsonPropertyName("perf://order/customer")]
    public Customer Customer { get; set; }

    [Mapping("perf://order/tags"), JsonPropertyName("perf://order/tags")]
    public string[] Tags { get; set; }

    [Mapping("perf://order/lines"), JsonPropertyName("perf://order/lines")]
    public List<OrderLine> Lines { get; set; }
}

public class Customer
{
    [Mapping("perf://customer/name"), JsonPropertyName("perf://customer/name")]
    public string Name { get; set; }

    [Mapping("perf://customer/city"), JsonPropertyName("perf://customer/city")]
    public string City { get; set; }
}

public class OrderLine
{
    [Mapping("perf://line/sku"), JsonPropertyName("perf://line/sku")]
    public string Sku { get; set; }

    [Mapping("perf://line/quantity"), JsonPropertyName("perf://line/quantity")]
    public int Quantity { get; set; }

    [Mapping("perf://line/price"), JsonPropertyName("perf://line/price")]
    public decimal Price { get; set; }

    [Mapping("perf://line/weight"), JsonPropertyName("perf://line/weight")]
    public double? Weight { get; set; }
}

/// <summary>The large payload: many instances of the nested payload.</summary>
public class OrderBatch
{
    [Mapping("perf://batch/orders"), JsonPropertyName("perf://batch/orders")]
    public List<Order> Orders { get; set; }
}
