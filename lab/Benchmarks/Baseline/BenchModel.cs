using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;

namespace ExpDataWorker.Benchmark.Baseline
{
	public enum OrderStatus { Pending, Paid, Shipped, Cancelled }

	public sealed class Customer
	{
		public int Id { get; set; }
		public string Name { get; set; } = "";
		public string? Email { get; set; }
		public string Country { get; set; } = "";
	}

	public sealed class OrderLine
	{
		public int Id { get; set; }
		public string Sku { get; set; } = "";
		public int Quantity { get; set; }
		public decimal UnitPrice { get; set; }
	}

	public sealed class Order
	{
		public int Id { get; set; }
		public string Number { get; set; } = "";
		public string? Notes { get; set; }
		public OrderStatus Status { get; set; }
		public decimal Total { get; set; }
		public decimal? Discount { get; set; }
		public int Year { get; set; }
		public int Quarter { get; set; }
		public DateTime CreatedAt { get; set; }
		public DateOnly? ShippedOn { get; set; }
		public List<string> Tags { get; set; } = [];
		public int CustomerId { get; set; }
		public Customer Customer { get; set; } = null!;
		public List<OrderLine> Lines { get; set; } = [];
	}

	public sealed record BenchContext(IQueryable<Order> Orders, IReadOnlyDictionary<string, RowSet> Sets);

	public sealed class BenchConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Order>([new(nameof(Order.Id))])
			.ConfigureSearch<Order>([nameof(Order.Number), nameof(Order.Notes)])
			.Store((BenchContext c) => c, new QueryPreset(), s => s
				.AddSource("Orders", c => c.Orders))
			.AddRowSets((BenchContext c, string key, CancellationToken _) => ValueTask.FromResult(c.Sets.GetValueOrDefault(key)));
	}

	public static class BenchData
	{
		public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static readonly string[] Countries = ["ES", "US", "DE", "FR", "MX", "AR"];
		private static readonly string[][] TagSets = [[], ["new"], ["sale"], ["new", "gift"], ["vip", "sale"]];

		public static List<Order> Orders(int count)
		{
			var customers = Enumerable.Range(1, Math.Max(1, count / 10))
				.Select(i => new Customer { Id = i, Name = $"Customer {i}", Email = i % 4 == 0 ? null : $"c{i}@example.com", Country = Countries[i % Countries.Length] })
				.ToArray();
			var start = new DateTime(2024, 1, 1);
			return [.. Enumerable.Range(1, count).Select(i =>
			{
				var customer = customers[i % customers.Length];
				var created = start.AddHours(i * 7);
				var lines = Enumerable.Range(1, 1 + i % 4)
					.Select(l => new OrderLine { Id = i * 10 + l, Sku = $"SKU-{(i + l) % 50:000}", Quantity = 1 + (i + l) % 5, UnitPrice = 5m + (i * l) % 95 })
					.ToList();
				return new Order
				{
					Id = i,
					Number = $"SO-{i:000000}",
					Notes = i % 3 == 0 ? $"phone order {i}" : null,
					Status = (OrderStatus)(i % 4),
					Total = lines.Sum(l => l.Quantity * l.UnitPrice),
					Discount = i % 5 == 0 ? 2.5m : null,
					Year = created.Year,
					Quarter = (created.Month - 1) / 3 + 1,
					CreatedAt = created,
					ShippedOn = i % 4 == 2 ? DateOnly.FromDateTime(created.AddDays(2)) : null,
					Tags = [.. TagSets[i % TagSets.Length]],
					CustomerId = customer.Id,
					Customer = customer,
					Lines = lines,
				};
			})];
		}

		public static RowSet Budgets(int count) => new(
			["Country", "Year", "Budget"],
			[.. Enumerable.Range(0, count).Select(i => new string?[] { Countries[i % Countries.Length], (2024 + i / Countries.Length % 3).ToString(), (1000 + i * 37 % 900).ToString() })]);

		public static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<BenchConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		public static QueryRequest Query(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		public static TableRequest Table(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;
	}

	public static class BenchRequests
	{
		public const string SimpleQuery = """
			{ "filters": [ { "field": "Total", "condition": "GreaterThan", "value": 100 } ], "page": { "index": 1, "size": 20 } }
			""";

		public const string FullQuery = """
			{
			  "search": "phone",
			  "filters": [
			    { "field": "Total", "condition": "GreaterThan", "value": 100 },
			    { "field": "Status", "condition": "In", "value": ["Paid", "Shipped"] },
			    { "connector": "Or", "filters": [
			        { "field": "CreatedAt", "condition": "GreaterThanOrEqual", "value": "2024-06-01" },
			        { "field": "Tags", "condition": "ContainsAny", "value": ["new", "sale"] },
			        { "field": "Customer.Country", "condition": "Equals", "value": "ES" } ] }
			  ],
			  "order": [ { "field": "CreatedAt", "direction": "Descending" }, { "field": "Customer.Name" } ],
			  "page": { "index": 2, "size": 20 }
			}
			""";

		public const string GroupedTable = """
			{
			  "groupBy": ["Customer.Country", "Year"],
			  "columns": ["Count()", "Sum(Total)", "Average(Lines|Count())"],
			  "filters": [ { "field": "Status", "condition": "NotEquals", "value": "Cancelled" } ],
			  "order": [ { "column": 3, "direction": "Descending" } ],
			  "page": { "index": 1, "size": 50 }
			}
			""";

		public const string ComputedTable = """
			{
			  "columns": ["Number", "Customer.Name", "Total|Round(1)", "(Total - Discount|Coalesce(0)) * 1.21", "Lines|Count()", "Status"],
			  "page": { "index": 1, "size": 50 }
			}
			""";

		public const string InMemoryTable = """
			{
			  "columns": ["Id", "Total", "Total|Previous()", "((Total - Total|Previous()) / Total|Previous() * 100)|Round(1)", "Total|Next(2)"],
			  "page": { "index": 3, "size": 50 }
			}
			""";

		public const string RowSetTable = """
			{
			  "dataSource": { "rowSet": "budgets" },
			  "groupBy": ["Country"],
			  "columns": ["Sum(Budget|ParseInt())"],
			  "order": [ { "column": 1, "direction": "Descending" } ],
			  "page": { "index": 1, "size": 50 }
			}
			""";

		public const string BlendTable = """
			{
			  "dataSource": { "blend": [
			    { "as": "o", "dataSource": { "source": "Orders" }, "groupBy": ["Country", "Year"],
			      "columns": { "Country": "Customer.Country", "Year": "Year", "Revenue": "Sum(Total)" } },
			    { "as": "b", "kind": "left", "on": [["o.Country", "b.Country"], ["o.Year", "b.Year"]], "dataSource": { "rowSet": "budgets" },
			      "groupBy": ["Country", "Year"],
			      "columns": { "Country": "Country", "Year": "Year|ParseInt()", "Budget": "Sum(Budget|ParseInt())" } }
			  ] },
			  "columns": ["o.Country", "o.Year", "o.Revenue", "b.Budget", "o.Revenue - b.Budget"],
			  "page": { "index": 1, "size": 50 }
			}
			""";
	}
}
