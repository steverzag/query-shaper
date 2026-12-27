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

		public List<Mark> Marks { get; set; } = [];
	}

	public sealed class Mark
	{
		public int Id { get; set; }

		public int StampId { get; set; }

		public DateTimeOffset? At { get; set; }
	}

	public sealed class StampContext(DbContextOptions<StampContext> options) : DbContext(options)
	{
		public DbSet<Stamp> Stamps => Set<Stamp>();

		protected override void OnModelCreating(ModelBuilder modelBuilder) => modelBuilder.Entity<Stamp>(stamp =>
		{
			modelBuilder.Entity<Mark>().ToTable("Marks_N35").Property(m => m.Id).ValueGeneratedNever();
			stamp.HasMany(s => s.Marks).WithOne().HasForeignKey(m => m.StampId);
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
				DROP TABLE IF EXISTS "Marks_N35";
				CREATE TABLE "Marks_N35" ("Id" int, "StampId" int, "At" timestamptz);
				INSERT INTO "Marks_N35" VALUES (1, 1, '2025-06-15T19:30:00Z'), (2, 1, '2025-06-14T03:00:00Z'), (3, 1, NULL), (4, 3, '2025-12-31T23:59:59Z');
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

		/// <summary>Demo finding B: an aggregate or a <c>First()</c> of a clock time isn't read again in the session's time zone.</summary>
		[Theory]
		[InlineData("Marks|Max(At.DateTime)|ToDateOnly()")]
		[InlineData("Marks|Min(At.DateTime)|ToTimeOnly()")]
		[InlineData("Marks|Max(At.Date)|ToDateOnly()")]
		[InlineData("Marks|Max(At.UtcDateTime)|ToTimeOnly()")]
		[InlineData("Marks|OrderBy(Id)|Select(At.DateTime)|First()|ToTimeOnly()")]
		[InlineData("Marks|OrderBy(Id)|First()|At.DateTime|ToDateOnly()")]
		[InlineData("Marks|OrderByDescending(Id)|Where(At != null)|Select(At.DateTime|AddHours(5))|First()|ToDateOnly()")]
		[InlineData("Marks|Max(At.DateTime)|AddHours(5)|ToDateOnly()")]
		[InlineData("Marks|Max(At.DateTime)|DiffHours(Offset.DateTime)")]
		[InlineData("Offset.DateTime|DiffDays(Marks|Min(At.DateTime))")]
		[InlineData("Marks|Max(At.DateTime)|DiffHours(DateTime(\"2025-06-15T00:00:00\"))")]
		[InlineData("Marks|Count((At.DateTime|ToDateOnly()) == DateOnly(\"2025-06-15\"))")]
		[InlineData("Offset.DateTime|DiffDays(Offset.UtcDateTime)")]
		[InlineData("MaybeOffset.DateTime|Coalesce(Offset.UtcDateTime)|ToDateOnly()")]
		[InlineData("MaybeOffset.DateTime|In(Offset.UtcDateTime)")]
		[InlineData("Offset.Date|ToDateOnly()")]
		[InlineData("Offset.Date|DiffDays(Offset.DateTime)")]
		[InlineData("Offset.DateTime|DiffHours(Plain)")]
		public async Task ADateFromAClockTime_IsTheOneInMemory_InAnyTimeZone(string selector)
		{
			await using var moments = fixture.CreateContext();
			foreach (var zone in new[] { "UTC", "America/Mexico_City" })
			{
				await using var context = await Stamps(moments, zone);
				var shaper = Shaper(context);
				var memory = context.Stamps.Include(s => s.Marks).AsNoTracking().ToList().AsQueryable();
				foreach (var request in new[]
				{
					new TableRequest { Columns = ["Id", selector], Order = [new TableOrder("Id")] },
					new TableRequest { Columns = ["Id"], Order = [new TableOrder(selector)] },
				})
					Assert.Equal(Text(shaper.Table(memory, request)), Text(await shaper.TableAsync(context.Stamps, request)));
			}
		}

		[Theory]
		[InlineData("Max(MaybeOffset.DateTime)|ToDateOnly()")]
		[InlineData("Min(Offset.DateTime)|ToTimeOnly()")]
		[InlineData("Max(Offset.DateTime)|DiffHours(Min(Offset.UtcDateTime))")]
		public async Task AGroupsDate_FromAClockTime_IsTheOneInMemory_InAnyTimeZone(string column)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var request = new TableRequest { GroupBy = ["Id"], Columns = [column], Order = [new TableOrder("Id")] };

			Assert.Equal(Text(shaper.Table(context.Stamps.AsNoTracking().ToList().AsQueryable(), request)), Text(await shaper.TableAsync(context.Stamps, request)));
		}

		/// <summary>Demo finding A: Npgsql refuses to compare the two, and an operator can't be rewritten.</summary>
		[Theory]
		[InlineData("Offset.DateTime == Offset.UtcDateTime")]
		[InlineData("Offset.DateTime < MaybeOffset.UtcDateTime")]
		public async Task ComparingBothClocks_IsARequestError_ThatSaysWhatToWrite(string condition)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments);
			var filter = new TableRequest { Columns = ["Id"], Filters = [new ConditionNode { Field = condition, Condition = FilterCondition.Equals, Value = true }] };

			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(context).TableAsync(context.Stamps, filter));

			Assert.Contains("Use 'UtcDateTime' in both places", error.Detail);
			Assert.Contains($"'{condition}' at filters[0].field", error.Detail);
		}

		// Sorted: PostgreSQL puts the nulls last.
		private static IEnumerable<string> Text(TablePage page) => page.Rows.Select(r => System.Text.Json.JsonSerializer.Serialize(r)).Order(StringComparer.Ordinal);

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
