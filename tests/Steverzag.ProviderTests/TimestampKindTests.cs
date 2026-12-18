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

		public DateTimeOffset Offset { get; set; }

		public DateTimeOffset? MaybeOffset { get; set; }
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

	/// <summary>Findings N35, N37, N41 and N42: each column type of PostgreSQL gets a value of the kind it takes, read from the model, also next to a <see cref="DateTimeOffset"/>'s clock time.</summary>
	public sealed class TimestampKindTests(PostgreSqlFixture fixture) : IClassFixture<PostgreSqlFixture>
	{
		private static async Task<StampContext> Stamps(MomentContext moments, string zone = "UTC")
		{
			var context = new StampContext(new DbContextOptionsBuilder<StampContext>().UseNpgsql($"{moments.Database.GetConnectionString()};Timezone={zone}").Options);
			await context.Database.ExecuteSqlRawAsync("""
				DROP TABLE IF EXISTS "Stamps_N35";
				CREATE TABLE "Stamps_N35" ("Id" int, "Utc" timestamptz, "Plain" timestamp, "MaybePlain" timestamp(3), "Day" date, "Offset" timestamptz, "MaybeOffset" timestamptz);
				INSERT INTO "Stamps_N35" VALUES (1, '2026-01-01T00:00:00Z', '2026-01-01', '2026-01-01', '2026-01-01', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z'), (2, '2025-01-01T00:00:00Z', '2025-01-01', NULL, '2025-01-01', '2025-01-01T00:00:00Z', '2025-01-01T00:00:00Z'), (3, '2026-01-02T03:00:00Z', '2026-01-02T03:00:00', '2026-01-02T03:00:00', '2026-01-02', '2026-01-02T03:00:00Z', '2026-01-02T03:00:00Z');
				""");
			return context;
		}

		private static IQueryShaper Shaper(StampContext context)
			=> new ServiceCollection().AddQueryShaper<Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.NoConfiguration>(o => o.QueryPreset = PostgreSqlPresets.Default.MappedOnly(context.Model))
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		/// <summary>Finding N41: no row is skipped or failed on in a session that isn't in UTC.</summary>
		[Theory]
		[InlineData("Offset.UtcDateTime")]
		[InlineData("Offset.DateTime")]
		[InlineData("MaybeOffset.DateTime")]
		[InlineData("MaybeOffset.DateTime|AddDays(0)")]
		[InlineData("If(Id > 1, Offset.DateTime, Utc)")]
		[InlineData("If(Id > 1, Offset.DateTime, Plain)")]
		public async Task ACursor_WalksEveryRow_InAnotherTimeZone(string field)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var ids = new List<object?>();
			string? after = null;
			do
			{
				var page = await shaper.CursorTableAsync(context.Stamps, new TableRequest { Columns = ["Id"], Order = [new TableOrder(field)], Page = new PageRequest(Size: 1) { After = after } });
				ids.AddRange(page.Rows.Select(r => r[0]));
				after = page.NextCursor;
			}
			while (after is not null && ids.Count < 9);

			Assert.Equal([2, 1, 3], ids);
		}

		/// <summary>Finding N42: a column or a key of a date read from a <see cref="DateTimeOffset"/> is its moment, in UTC, in a session that isn't in UTC.</summary>
		[Theory]
		[InlineData("Offset.DateTime", false)]
		[InlineData("Offset.UtcDateTime", false)]
		[InlineData("MaybeOffset.DateTime", false)]
		[InlineData("MaybeOffset.DateTime|AddDays(0)", false)]
		[InlineData("MaybeOffset.DateTime|Coalesce(MaybeOffset.DateTime)", false)]
		[InlineData("If(Id > 1, Offset.DateTime, Utc)", false)]
		[InlineData("Max(Offset.DateTime)", true)]
		[InlineData("Min(MaybeOffset.DateTime)", true)]
		public async Task AColumnAndAKey_ShowTheMoment_InAnotherTimeZone(string field, bool aggregate)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			DateTime[] expected = [new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc), new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc), new(2026, 1, 2, 3, 0, 0, DateTimeKind.Utc)];

			var columns = await shaper.TableAsync(context.Stamps, aggregate
				? new TableRequest { GroupBy = ["Id"], Columns = [field], Order = [new TableOrder("Id")] }
				: new TableRequest { Columns = ["Id", field], Order = [new TableOrder("Id")] });
			Assert.Equal(expected, columns.Rows.Select(r => Assert.IsType<DateTime>(r[1])));
			Assert.All(columns.Rows, r => Assert.Equal(DateTimeKind.Utc, ((DateTime)r[1]!).Kind));

			if (!aggregate)
			{
				var keys = await shaper.TableAsync(context.Stamps, new TableRequest { GroupBy = [field], Columns = ["Count()"] });
				Assert.Equal(expected.Order(), keys.Rows.Select(r => Assert.IsType<DateTime>(r[0])).Order());
				Assert.All(keys.Rows, r => Assert.Equal(DateTimeKind.Utc, ((DateTime)r[0]!).Kind));
			}
		}

		[Fact]
		public async Task EveryColumnType_TakesEveryForm()
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments);
			var shaper = Shaper(context);

			foreach (var field in new[] { "Utc", "Plain", "MaybePlain", "Day", "Plain.Date", "Utc.Date", "Offset.DateTime",
				"If(Id > 1, Offset.DateTime, Utc)", "If(Id > 1, Offset.DateTime, Plain)", "MaybePlain|Coalesce(Offset.DateTime)" })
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
