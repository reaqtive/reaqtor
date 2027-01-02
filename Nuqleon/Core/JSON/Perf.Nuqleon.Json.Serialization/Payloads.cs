// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT License.
// See the LICENSE file in the project root for more information.

using System.Globalization;

namespace Perf.Nuqleon.Json.Serialization;

/// <summary>
/// Creates the objects that the benchmarks serialize. The values are fixed, so every run and every
/// serializer handles the same data.
/// </summary>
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

    /// <summary>
    /// Returns the JSON text of the value that <see cref="Create{T}"/> returns, without using a serializer.
    /// </summary>
    public static string CreateJson<T>() => typeof(T) switch
    {
        var t when t == typeof(Person) => /*lang=json,strict*/ """{"Name":"Bart","Age":21}""",
        var t when t == typeof(Order) =>
            """{"Id":1000001,"Paid":false,"Reference":"REF-1","Customer":""" +
            """{"Name":"Customer 1","Address":{"Street":"1 High Street","City":"London","PostalCode":"N1 1"}},"Tags":""" +
            """["priority","export","tag-1"],"Lines":[""" +
            """{"Sku":"SKU-1-1","Quantity":1,"Price":12.5,"Weight":null},""" +
            """{"Sku":"SKU-1-2","Quantity":2,"Price":25.0,"Weight":0.5},""" +
            """{"Sku":"SKU-1-3","Quantity":3,"Price":37.5,"Weight":0.75}]}""",
        _ => throw new NotSupportedException($"There is no JSON text of type '{typeof(T)}'."),
    };

    private static Order CreateOrder(int id)
    {
        var suffix = id.ToString(CultureInfo.InvariantCulture);

        return new Order
        {
            Id = 1_000_000L + id,
            Paid = id % 2 == 0,
            Reference = id % 3 == 0 ? null : "REF-" + suffix,
            Customer = new Customer
            {
                Name = "Customer " + suffix,
                Address = new Address { Street = suffix + " High Street", City = "London", PostalCode = "N1 " + suffix },
            },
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
    public string Name { get; set; }
    public int Age { get; set; }
}

/// <summary>The nested payload: objects within objects, and lists of strings and objects.</summary>
public class Order
{
    public long Id { get; set; }
    public bool Paid { get; set; }
    public string Reference { get; set; }
    public Customer Customer { get; set; }
    public string[] Tags { get; set; }
    public List<OrderLine> Lines { get; set; }
}

public class Customer
{
    public string Name { get; set; }
    public Address Address { get; set; }
}

public class Address
{
    public string Street { get; set; }
    public string City { get; set; }
    public string PostalCode { get; set; }
}

public class OrderLine
{
    public string Sku { get; set; }
    public int Quantity { get; set; }
    public decimal Price { get; set; }
    public double? Weight { get; set; }
}

/// <summary>The large payload: many instances of the nested payload.</summary>
public class OrderBatch
{
    public List<Order> Orders { get; set; }
}
