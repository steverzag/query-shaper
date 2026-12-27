using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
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
				INSERT INTO "Marks_N35" VALUES (1, 1, '2025-06-15T19:30:00Z'), (2, 1, '2025-06-14T03:00:00Z'), (3, 1, NULL), (4, 3, '2025-12-31T23:59:59Z'), (5, 3, '2025-03-01T00:00:00Z');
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
		[InlineData("MaybeOffset.DateTime|Coalesce(MaybeOffset.UtcDateTime)|ToDateOnly()")]
		[InlineData("MaybeOffset.UtcDateTime|Coalesce(MaybeOffset.DateTime)|ToTimeOnly()")]
		[InlineData("Marks|Where(At != null)|Select(At.DateTime)|Max()|ToDateOnly()")]
		[InlineData("Marks|Select(At.DateTime)|Distinct()|Max()|ToDateOnly()")]
		[InlineData("Marks|Max(At.Date)|Coalesce(Offset.Date)|ToTimeOnly()")]
		[InlineData("Marks|Max(At.DateTime)|Coalesce(Offset.DateTime)|ToDateOnly()")]
		[InlineData("Offset.DateTime|AddMonths(1)|ToDateOnly()")]
		[InlineData("Offset.Date|AddMonths(1)|ToDateOnly()")]
		[InlineData("Offset.DateTime|AddYears(1)|ToTimeOnly()")]
		[InlineData("Offset.DateTime|AddMonths(1)|DiffDays(Offset.DateTime)")]
		[InlineData("Offset.DateTime|AddMonths(1)|DiffDays(Offset.UtcDateTime)")]
		[InlineData("Offset.DateTime|DiffMonths(Offset.DateTime)")]
		[InlineData("Marks|Max(At.DateTime|AddMonths(1))|ToDateOnly()")]
		[InlineData("Marks|Max(At.DateTime)|AddMonths(1)|ToDateOnly()")]
		[InlineData("Marks|Min(At.DateTime)|AddMonths(1)|ToDateOnly()")]
		[InlineData("Marks|Min(At.DateTime|AddMonths(1))|ToDateOnly()")]
		[InlineData("Marks|Count((At.DateTime|AddMonths(1)|ToDateOnly()) == DateOnly(\"2025-04-01\"))")]
		[InlineData("Marks|Count((At.Date|AddMonths(1)|ToDateOnly()) == DateOnly(\"2025-04-01\"))")]
		[InlineData("Marks|Min(At.DateTime|AddMonths(1))|DiffDays(Offset.DateTime)")]
		[InlineData("Marks|OrderBy(Id)|Select(At.DateTime|AddMonths(1))|First()|AddDays(1)|ToTimeOnly()")]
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

		/// <summary>The same moment as in memory, whether it's read with <c>Z</c> or not, and a <see cref="DateTime"/>, as the column's type says.</summary>
		[Theory]
		[InlineData("Marks|Max(At.Date)")]
		[InlineData("Marks|OrderBy(Id)|First()|At.Date")]
		[InlineData("Marks|OrderBy(Id)|Select(At.Date)|First()")]
		[InlineData("Marks|Max(At.Date)|Coalesce(Offset.Date)")]
		[InlineData("Marks|Max(At.DateTime)")]
		[InlineData("Marks|Max(At.DateTime)|Coalesce(Offset.UtcDateTime)")]
		[InlineData("Marks|OrderBy(Id)|Select(At.DateTime)|First()")]
		[InlineData("Offset.DateTime|AddMonths(1)")]
		[InlineData("Marks|Max(At.DateTime)|AddMonths(1)")]
		[InlineData("Marks|Min(At.DateTime)|AddMonths(1)")]
		[InlineData("Marks|OrderBy(Id)|Last()|At.DateTime|AddMonths(1)")]
		[InlineData("MaybeOffset.DateTime|Coalesce(Offset.DateTime)|AddMonths(1)")]
		[InlineData("If(Id > 1, MaybeOffset.DateTime, Offset.DateTime)|AddMonths(1)")]
		[InlineData("If(Id > 1, MaybeOffset.DateTime, Offset.UtcDateTime)|AddDays(1)|Coalesce(Offset.UtcDateTime)")]
		[InlineData("Marks|Max(At.DateTime|AddMonths(1))")]
		public async Task ADate_IsTheMomentInMemory_InAnyTimeZone(string selector)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var memory = context.Stamps.Include(s => s.Marks).AsNoTracking().ToList().AsQueryable();
			var request = new TableRequest { Columns = ["Id", selector], Order = [new TableOrder("Id")] };

			var expected = shaper.Table(memory, request).Rows.Select(r => (DateTime?)r[1]).ToList();
			Assert.Equal(expected, (await shaper.TableAsync(context.Stamps, request)).Rows.Select(r => (DateTime?)r[1]));

			var ordered = new TableRequest { Columns = ["Id"], Order = [new TableOrder(selector), new TableOrder("Id")] };
			Assert.Equal(Text(shaper.Table(memory, ordered)), Text(await shaper.TableAsync(context.Stamps, ordered)));
		}

		public static readonly TheoryData<string> LiteralComparisons =
		[
			"Utc >= DateTime(\"2025-06-15T19:30:00\")",
			"DateTime(\"2025-06-15T19:30:00Z\") < Utc",
			"Utc.Date == DateTime(\"2025-06-15\")",
			"(Utc|AddHours(1)) >= (DateTime(\"2025-06-15\")|AddDays(1))",
			"Utc|In(DateTime(\"2025-06-15T19:30:00\"), DateTime(\"2025-12-31T23:59:59\"))",
			"(Utc|DiffDays(DateTime(\"2025-06-15\"))) > 0",
			"If(Id > 1, Utc, DateTime(\"2025-06-15\")) >= DateTime(\"2025-06-15\")",
			"Plain >= DateTime(\"2025-06-15T19:30:00\")",
			"MaybePlain < DateTime(\"2025-06-15T19:30:00\")",
			"Offset.DateTime >= DateTime(\"2025-06-15T19:30:00\")",
			"Offset.UtcDateTime != DateTime(\"2025-06-15T19:30:00\")",
			"(Marks|Max(At.DateTime)) > DateTime(\"2025-06-15T19:00:00\")",
			"(Marks|Max(At.DateTime)) == DateTime(\"2025-06-15T19:30:00\")",
			"((Marks|Max(At.UtcDateTime))|Coalesce(DateTime(\"2025-06-15T19:30:00\"))) == DateTime(\"2025-06-15T19:30:00\")",
			"Offset.DateTime == Offset.UtcDateTime",
			"Offset.DateTime < MaybeOffset.UtcDateTime",
			"Offset.Date == MaybeOffset.UtcDateTime",
			"Plain >= Utc",
			"MaybePlain == Offset.UtcDateTime",
			"(Marks|Max(At.DateTime)) > Offset.DateTime",
			"(Marks|Max(At.UtcDateTime)) > Offset.DateTime",
			"(Marks|Count(At.UtcDateTime >= DateTime(\"2025-06-15T00:00:00\"))) > 0",
		];

		/// <summary>A literal has no kind, and Npgsql refuses it next to a <c>timestamptz</c>.</summary>
		[Theory]
		[MemberData(nameof(LiteralComparisons))]
		public async Task ADateLiteral_ComparesAsInMemory_InEveryPart(string condition)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var memory = context.Stamps.Include(s => s.Marks).AsNoTracking().ToList().AsQueryable();
			ConditionNode[] isTrue = [new() { Field = condition, Condition = FilterCondition.Equals, Value = true }];
			foreach (var request in new[]
			{
				new TableRequest { Columns = ["Id", condition], Order = [new TableOrder("Id")] },
				new TableRequest { Columns = ["Id"], Filters = isTrue, Order = [new TableOrder("Id")] },
				new TableRequest { Columns = ["Id"], Order = [new TableOrder(condition), new TableOrder("Id")], Page = new() { Index = 1, Size = 2 } },
				new TableRequest { GroupBy = [condition], Columns = ["Count()"], Order = [new TableOrder(0)] },
				new TableRequest { GroupBy = ["Id"], Columns = [$"Count({condition})"], Order = [new TableOrder($"Count({condition})"), new TableOrder(0)] },
				new TableRequest { Let = new Dictionary<string, QueryVariable> { ["n"] = $"Count({condition})" }, Columns = ["Id", ":n"], Order = [new TableOrder("Id")] },
			})
				Assert.Equal(Text(shaper.Table(memory, request)), Text(await shaper.TableAsync(context.Stamps, request)));
		}

		[Theory]
		[InlineData("Max(Offset.UtcDateTime)")]
		[InlineData("Max(Offset.DateTime)")]
		[InlineData("Max(Utc)")]
		[InlineData("Max(Plain)")]
		public async Task AVariablesDate_ComparesWithEveryKind(string variable)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var request = new TableRequest
			{
				Let = new Dictionary<string, QueryVariable> { ["x"] = variable },
				Columns = ["Id", "Offset.DateTime >= :x", "Offset.UtcDateTime >= :x", "Offset.Date < :x", "Utc >= :x", "Plain >= :x"],
				Order = [new TableOrder("Id")],
			};

			Assert.Equal(Text(shaper.Table(context.Stamps.AsNoTracking().ToList().AsQueryable(), request)), Text(await shaper.TableAsync(context.Stamps, request)));
		}

		[Theory]
		[InlineData("Max(Utc) >= DateTime(\"2025-06-15T19:30:00\")")]
		[InlineData("Max(Offset.DateTime) >= DateTime(\"2025-06-15T19:30:00\")")]
		public async Task AGroupsDate_ComparesWithALiteral(string condition)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var memory = context.Stamps.AsNoTracking().ToList().AsQueryable();
			foreach (var request in new[]
			{
				new TableRequest { GroupBy = ["Utc"], Columns = [condition] },
				new TableRequest { GroupBy = ["Utc"], Columns = ["Count()"], Having = [new ConditionNode { Field = condition, Condition = FilterCondition.Equals, Value = true }] },
			})
				Assert.Equal(Text(shaper.Table(memory, request)), Text(await shaper.TableAsync(context.Stamps, request)));
		}

		[Theory]
		[InlineData("Utc")]
		[InlineData("Offset.DateTime")]
		[InlineData("Offset.UtcDateTime")]
		[InlineData("Plain")]
		public async Task AUnionsDate_ComparesWithALiteral(string date)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = new ServiceCollection().AddSingleton(context).AddQueryShaper<StampSources>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			UnionBranch Branch() => new() { DataSource = new() { Source = "Stamps" }, Columns = new Dictionary<string, string?> { ["N"] = "Id", ["D"] = date } };
			const string condition = "D >= DateTime(\"2025-06-15T19:30:00\")";
			var request = new TableRequest { DataSource = new TableDataSource { Union = [Branch(), Branch()] }, Columns = ["N", condition], Order = [new TableOrder("N")] };

			var page = await shaper.WithContext(context).TableAsync(request);

			var limit = new DateTime(2025, 6, 15, 19, 30, 0);
			var expected = context.Stamps.AsNoTracking().ToList().Select(s => (s.Id, Date: date == "Utc" ? s.Utc : date == "Plain" ? s.Plain : s.Offset.UtcDateTime))
				.SelectMany(s => new[] { s, s }).Select(s => System.Text.Json.JsonSerializer.Serialize(new object[] { s.Id, s.Date >= limit })).Order(StringComparer.Ordinal);
			Assert.Equal(expected, Text(page));

			// A filter's value without an offset too, and the date of a group.
			var after = context.Stamps.AsNoTracking().ToList().Count(s => (date == "Utc" ? s.Utc : date == "Plain" ? s.Plain : s.Offset.UtcDateTime) >= limit) * 2;
			foreach (var counted in new[]
			{
				new TableRequest { DataSource = request.DataSource, Columns = ["Count()"], GroupBy = ["1"], Filters = [new ConditionNode { Field = "D", Condition = FilterCondition.GreaterThanOrEqual, Value = "2025-06-15T19:30:00" }] },
				new TableRequest { DataSource = request.DataSource, Columns = [$"Count({condition})"], GroupBy = ["1"], Having = [new ConditionNode { Field = "Max(D) >= DateTime(\"2000-01-01\")", Condition = FilterCondition.Equals, Value = true }] },
			})
				Assert.Equal([$"[1,{after}]"], Text(await shaper.WithContext(context).TableAsync(counted)));
		}

		private sealed class StampSources : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.Store((StampContext db) => db, PostgreSqlPresets.Default.MappedOnly<StampContext>(), s => s.AddSource("Stamps", db => db.Stamps));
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
