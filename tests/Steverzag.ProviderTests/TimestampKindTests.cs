using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	public sealed class Stamp
	{
		public int Id { get; set; }

		public DateTime Utc { get; set; }

		public DateTime Plain { get; set; }

		public DateTime? MaybePlain { get; set; }

		public DateTime Day { get; set; }
	}

	public sealed class StampContext(DbContextOptions<StampContext> options) : DbContext(options)
	{
		public DbSet<Stamp> Stamps => Set<Stamp>();

		protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Stamp>(stamp =>
		{
			stamp.ToTable("Stamps_N35").Property(s => s.Id).ValueGeneratedNever();
			stamp.Property(s => s.Plain).HasColumnType("timestamp without time zone");
			stamp.Property(s => s.MaybePlain).HasColumnType("timestamp(3)");
			stamp.Property(s => s.Day).HasColumnType("date");
		});
	}

	/// <summary>Finding N35: each column type of PostgreSQL gets a value of the kind it takes, read from the model.</summary>
	public sealed class TimestampKindTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
	{
		[Fact]
		public async Task EveryColumnType_TakesEveryForm()
		{
			await using var moments = fixture.CreateContext();
			await using var context = new StampContext(new DbContextOptionsBuilder<StampContext>().UseNpgsql(moments.Database.GetConnectionString()).Options);
			await context.Database.ExecuteSqlRawAsync("""
				CREATE TABLE IF NOT EXISTS "Stamps_N35" ("Id" int, "Utc" timestamptz, "Plain" timestamp, "MaybePlain" timestamp(3), "Day" date);
				TRUNCATE "Stamps_N35";
				INSERT INTO "Stamps_N35" VALUES (1, '2026-01-01T00:00:00Z', '2026-01-01', '2026-01-01', '2026-01-01'), (2, '2025-01-01T00:00:00Z', '2025-01-01', NULL, '2025-01-01');
				""");
			var shaper = new ServiceCollection().AddQueryShaper<Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.NoConfiguration>(o => o.QueryPreset = PostgreSqlPresets.Default.MappedOnly(context.Model))
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

			foreach (var field in new[] { "Utc", "Plain", "MaybePlain", "Day", "Plain.Date", "Utc.Date" })
			{
				foreach (var form in new[] { "2026-01-01", "2026-01-01T00:00:00Z", "2026-01-01T02:00:00+02:00" })
				{
					var page = await shaper.TableAsync(context.Stamps, new TableRequest { Columns = ["Id"], Filters = [new ConditionNode { Field = field, Condition = FilterCondition.Equals, Value = form }] });
					Assert.True(page.TotalCount == 1, $"{field} = {form}: {page.TotalCount} rows");
				}
			}
		}
	}
}
