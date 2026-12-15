using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.EntityFrameworkCore
{
#nullable disable
	// Code without nullable annotations, as in older EF apps: every reference reads as never null.
	public class LegacyOrder
	{
		public int Id { get; set; }
		public int? ShipmentId { get; set; }
		public LegacyShipment Shipment { get; set; }
		public int CustomerId { get; set; }
		public LegacyCustomer Customer { get; set; }
	}

	public class LegacyShipment
	{
		public int Id { get; set; }
		public DateTime ShippedAt { get; set; }
	}

	public class LegacyCustomer
	{
		public int Id { get; set; }
		public string Name { get; set; }
		public DateTime Since { get; set; }
	}

	public class LegacyContext(DbContextOptions<LegacyContext> options) : DbContext(options)
	{
		public DbSet<LegacyOrder> Orders { get; set; }
	}
#nullable restore

	public sealed class LegacyConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<LegacyOrder>([new(nameof(LegacyOrder.Id))])
			.Store((LegacyContext c) => c, StorePreset.FromServices, s => s
				.AddSource("Orders", c => c.Orders));
	}

	/// <summary>
	/// Decision 102: an optional navigation in the model reads as possibly null, annotated or not, so a value behind it is
	/// nullable instead of failing to materialize.
	/// </summary>
	public sealed class OptionalNavigationTests : IDisposable
	{
		private readonly SqliteConnection _connection = new("Data Source=:memory:");
		private readonly DbContextOptions<LegacyContext> _options;

		public OptionalNavigationTests()
		{
			_connection.Open();
			_options = new DbContextOptionsBuilder<LegacyContext>().UseSqlite(_connection).Options;
			using var context = new LegacyContext(_options);
			context.Database.EnsureCreated();
			var customer = new LegacyCustomer { Name = "Ana", Since = new(2020, 1, 1) };
			context.Orders.AddRange(
				new LegacyOrder { Customer = customer },
				new LegacyOrder { Customer = customer, Shipment = new LegacyShipment { ShippedAt = new(2026, 3, 1) } });
			context.SaveChanges();
		}

		public void Dispose() => _connection.Dispose();

		private async Task<TablePage> Table(QueryPreset? preset, params string[] columns)
		{
			var shaper = new ServiceCollection().AddSingleton(new StorePreset(preset ?? new QueryPreset())).AddQueryShaper<LegacyConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			using var context = new LegacyContext(_options);
			var request = JsonSerializer.Deserialize<TableRequest>(
				$$"""{ "dataSource": { "source": "Orders" }, "columns": [{{string.Join(", ", columns.Select(c => JsonSerializer.Serialize(c)))}}], "order": [{ "column": 0 }] }""",
				new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
			return await shaper.WithContext(context).TableAsync(request);
		}

		private QueryPreset Mapped()
		{
			using var context = new LegacyContext(_options);
			return new QueryPreset().MappedOnly(context.Model);
		}

		[Fact]
		public async Task WithoutTheModel_TheColumnIsDeclaredNotNull_ThoughItReadsNull()
		{
			var page = await Table(null, "Id", "Shipment.ShippedAt");

			Assert.Equal(typeof(DateTime), page.Columns[1].Type);
			Assert.Null(page.Rows[0][1]);
		}

		[Fact]
		public async Task WithTheModel_ItsNullable_AndReadsNull()
		{
			var page = await Table(Mapped(), "Id", "Shipment.ShippedAt");

			Assert.Equal(typeof(DateTime?), page.Columns[1].Type);
			Assert.Equal([null, new DateTime(2026, 3, 1)], page.Rows.Select(r => r[1]));
		}

		[Fact]
		public async Task ARequiredNavigation_StaysNotNull()
		{
			var page = await Table(Mapped(), "Id", "Customer.Since");

			Assert.Equal(typeof(DateTime), page.Columns[1].Type);
		}
	}
}
