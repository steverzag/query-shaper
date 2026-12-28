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

		public int? TwinId { get; set; }

		public Stamp? Twin { get; set; }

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
			stamp.HasOne(s => s.Twin).WithMany().HasForeignKey(s => s.TwinId);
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
				CREATE TABLE "Stamps_N35" ("Id" int, "Utc" timestamptz, "Plain" timestamp, "MaybePlain" timestamp(3), "Day" date, "Offset" timestamptz, "MaybeOffset" timestamptz, "TwinId" int);
				INSERT INTO "Stamps_N35" VALUES (1, '2026-01-01T00:00:00Z', '2026-01-01', '2026-01-01', '2026-01-01', '2026-01-01T00:00:00Z', '2026-01-01T00:00:00Z'), (2, '2025-01-01T00:00:00Z', '2025-01-01', NULL, '2025-01-01', '2025-01-01T00:00:00Z', '2025-01-01T00:00:00Z'), (3, '2026-01-02T03:00:00Z', '2026-01-02T03:00:00', '2026-01-02T03:00:00', '2026-01-02', '2026-01-02T03:00:00Z', '2026-01-02T03:00:00Z');
				UPDATE "Stamps_N35" SET "TwinId" = 3 WHERE "Id" = 1;
				DROP TABLE IF EXISTS "Marks_N35";
				CREATE TABLE "Marks_N35" ("Id" int, "StampId" int, "At" timestamptz);
				INSERT INTO "Marks_N35" VALUES (1, 1, '2025-06-15T19:30:00Z'), (2, 1, '2025-06-14T03:00:00Z'), (3, 1, NULL), (4, 3, '2025-12-31T23:59:59Z'), (5, 3, '2025-03-01T00:00:00Z');
				""");
			return context;
		}

		private static IQueryShaper Shaper(StampContext context, NullsPosition? nulls = null)
			=> new ServiceCollection().AddQueryShaper<Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.NoConfiguration>(o =>
				{
					o.QueryPreset = PostgreSqlPresets.Default.MappedOnly(context.Model);
					o.OrderNulls = nulls;
				})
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
		[InlineData("(Marks|Select(At.UtcDateTime)|Distinct()|Max()) > (Marks|Max(At.DateTime))")]
		[InlineData("(Marks|Select(At.UtcDateTime)|Distinct()|Max()) > DateTime(\"2025-06-15T00:00:00\")")]
		[InlineData("(Marks|Select(At.UtcDateTime)|Distinct()|Max())|DiffMinutes(Marks|Max(At.DateTime))")]
		[InlineData("Offset.DateTime|In(Marks|Select(At.UtcDateTime))")]
		[InlineData("Offset.UtcDateTime|In(Marks|Select(At.DateTime))")]
		[InlineData("Offset.Date|In(Marks|Select(At.DateTime))")]
		[InlineData("MaybeOffset.DateTime|AddMonths(1)|Coalesce(MaybeOffset.DateTime|AddHours(1))|ToTimeOnly()")]
		[InlineData("(MaybeOffset.DateTime|AddDays(1)) == DateTime(\"2026-01-02\")")]
		[InlineData("MaybeOffset.DateTime|DiffHours(MaybeOffset.DateTime)")]
		[InlineData("MaybeOffset.UtcDateTime|DiffDays(DateTime(\"2025-01-01\"))")]
		[InlineData("If(Id > 1, DateTime(\"2025-03-08T23:30:00Z\"), MaybeOffset.DateTime)|ToTimeOnly()")]
		[InlineData("Offset.UtcDateTime|AddMonths(1)|ToDateOnly()")]
		[InlineData("Utc|AddMonths(1)|ToDateOnly()")]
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
				var memory = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();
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
			var memory = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();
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
			var memory = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();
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

		/// <summary>A variable that is a literal is sent as a parameter, and takes the kind of the date beside it, as one written there does: demo finding R1.</summary>
		[Theory]
		[InlineData("DateTime(\"2025-06-15T19:30:00+05:30\")")]
		[InlineData("DateTime(\"2025-06-15T14:00:00Z\")")]
		[InlineData("DateTime(\"2025-06-15T14:00:00\")")]
		[InlineData("DateTime(\"2025-06-15T19:30:00+05:30\")|AddDays(1)")]
		public async Task AVariablesLiteral_TakesTheKindBesideIt(string literal)
		{
			await using var moments = fixture.CreateContext();
			foreach (var zone in new[] { "UTC", "America/Mexico_City" })
			{
				await using var context = await Stamps(moments, zone);
				var shaper = Shaper(context, NullsPosition.Last);
				var memory = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();
				var variable = new Dictionary<string, QueryVariable> { ["x"] = literal };
				foreach (var date in new[] { "Offset.DateTime", "Offset.UtcDateTime", "MaybeOffset.DateTime", "MaybeOffset.UtcDateTime", "Offset.Date", "Utc", "Plain", "MaybePlain", "(Marks|Max(At.DateTime))" })
				foreach (var selector in new[] { $"{date} == :x", $":x > {date}", $"{date}|DiffHours(:x)", $":x|DiffHours({date})", $"{date}|In(:x)", $"If(Id > 1, {date}, :x)", $"If(Id > 1, {date}, :x)|DiffHours(:x)", $"If(Id > 1, {date}, Twin.Offset.UtcDateTime)|DiffHours(:x|AddYears(-1))", $"If(Id > 1, {date}, Twin.Offset.DateTime)|DiffHours(:x|AddYears(-1))", $"If(Id > 1, :x|AddDays(Id), {date})", $"{date} < (:x|AddHours(1.5))" }
					.Concat(date.StartsWith("Maybe", StringComparison.Ordinal) || date.StartsWith('(') ? [$"{date}|Coalesce(:x)"] : []))
				{
					var requests = new List<TableRequest>
					{
						new() { Let = variable, Columns = ["Id", selector], Order = [new TableOrder("Id")] },
						new() { Let = variable, Columns = ["Id"], Order = [new TableOrder(selector), new TableOrder("Id")] },
						new() { Let = variable, GroupBy = ["Id"], Columns = [$"Max({selector.Replace(" == ", " >= ")})"], Order = [new TableOrder("Id")] },
					};
					if (selector.Contains(" == ") || selector.Contains(" > {") || selector.Contains("|In("))
					{
						requests.RemoveAt(2);
						requests.Add(new() { Let = variable, Columns = ["Id"], Filters = [new ConditionNode { Field = selector, Condition = FilterCondition.Equals, Value = true }], Order = [new TableOrder("Id")] });
					}
					else if (selector.Contains(" < ") || selector.StartsWith(":x >", StringComparison.Ordinal))
						requests.RemoveAt(2);
					foreach (var request in requests)
						Assert.Equal($"{selector}: {Moments(shaper.Table(memory, request))}", $"{selector}: {await Read(shaper, context, request)}");
				}
			}

			static async Task<string> Read(IQueryShaper shaper, StampContext context, TableRequest request)
			{
				try
				{
					return Moments(await shaper.TableAsync(context.Stamps, request));
				}
				catch (Exception ex)
				{
					return $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]}";
				}
			}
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

		/// <summary>
		/// Random selectors over every form of a date, in two time zones, against the same request in memory. The seed is fixed.
		/// </summary>
		[Theory]
		[InlineData("UTC", 1, false)]
		[InlineData("America/Mexico_City", 2, false)]
		[InlineData("America/Mexico_City", 7, true)]
		public async Task RandomDates_AreTheOnesInMemory(string zone, int seed, bool variables)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, zone);
			await context.Database.ExecuteSqlRawAsync("""
				INSERT INTO "Stamps_N35" ("Id", "Utc", "Plain", "MaybePlain", "Day", "Offset", "MaybeOffset")
				VALUES (9, '2025-03-01T00:00:00Z', '2025-03-08T23:30:00', NULL, '2025-03-01', '2025-03-01T00:00:00Z', NULL);
				INSERT INTO "Marks_N35" VALUES (6, 9, '2025-03-08T23:30:00Z');
				""");
			var shaper = Shaper(context, NullsPosition.Last);
			var memory = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();
			var dates = new RandomDates(new Random(seed));
			var wrong = new List<string>();
			var compared = 0;
			for (var i = 0; i < RandomDates.Count; i++)
			{
				var selector = dates.Selector(out var isCondition);
				var requests = new List<TableRequest>
				{
					new() { Columns = ["Id", selector], Order = [new TableOrder("Id")] },
					new() { Columns = ["Id"], Order = [new TableOrder(selector), new TableOrder("Id")] },
				};
				if (isCondition)
					requests.Add(new() { Columns = ["Id"], Filters = [new ConditionNode { Field = selector, Condition = FilterCondition.Equals, Value = true }], Order = [new TableOrder("Id")] });
				foreach (var request in variables ? requests.ConvertAll(LiteralsAsVariables) : requests)
				{
					string expected, actual;
					try
					{
						expected = Moments(shaper.Table(memory, request));
					}
					catch (QueryRequestException)
					{
						continue;
					}
					try
					{
						actual = Moments(await shaper.TableAsync(context.Stamps, request));
					}
					catch (Exception ex)
					{
						actual = $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]}";
					}
					compared++;
					if (expected != actual)
						wrong.Add($"{(request.Columns.Count == 2 ? "column" : request.Filters.Count > 0 ? "filter" : "order")} {selector}\n    expected {expected}\n    actual   {actual}");
				}
			}

			Assert.True(wrong.Count == 0, $"{wrong.Count} of {compared} are wrong:\n{string.Join("\n", wrong.Take(20))}");
			Assert.True(compared > RandomDates.Count);
		}

		[Theory]
		[InlineData("UTC", 3)]
		[InlineData("America/Mexico_City", 4)]
		public async Task RandomDates_InAUnion_AreTheOnesInMemory(string zone, int seed)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, zone);
			var database = new ServiceCollection().AddSingleton(context).AddQueryShaper<StampSources>().BuildServiceProvider().GetRequiredService<IQueryShaper>().WithContext(context);
			var rows = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList();
			var memory = new ServiceCollection().AddQueryShaper<MemoryStampSources>().BuildServiceProvider().GetRequiredService<IQueryShaper>().WithContext(rows);
			var dates = new RandomDates(new Random(seed));
			var wrong = new List<string>();
			for (var i = 0; i < 150; i++)
			{
				UnionBranch[] branches = [Branch(dates.Union()), Branch(dates.Union())];
				foreach (var column in new[] { "D", "D|AddHours(1)|ToDateOnly()", "D >= DateTime(\"2025-03-08T23:30:00\")", "D|DiffHours(DateTime(\"2025-03-08T23:30:00Z\"))" })
				{
					var request = new TableRequest { DataSource = new TableDataSource { Union = branches }, Columns = ["N", column] };
					string expected, actual;
					try
					{
						expected = Moments(await memory.TableAsync(request));
					}
					catch (QueryRequestException)
					{
						continue;
					}
					try
					{
						actual = Moments(await database.TableAsync(request));
					}
					catch (Exception ex)
					{
						actual = $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]}";
					}
					if (expected != actual)
						wrong.Add($"union {column} of {branches[0].Columns["D"]} and {branches[1].Columns["D"]}\n    expected {expected}\n    actual   {actual}");
				}
			}

			Assert.True(wrong.Count == 0, $"{wrong.Count} are wrong:\n{string.Join("\n", wrong.Take(20))}");

			static UnionBranch Branch(string date) => new() { DataSource = new() { Source = "Stamps" }, Columns = new Dictionary<string, string?> { ["N"] = "Id", ["D"] = date } };
		}

		[Theory]
		[InlineData("UTC", 5, false)]
		[InlineData("America/Mexico_City", 6, false)]
		[InlineData("America/Mexico_City", 8, true)]
		public async Task RandomDates_InAGroup_AreTheOnesInMemory(string zone, int seed, bool variables)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, zone);
			var shaper = Shaper(context);
			var memory = context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();
			var dates = new RandomDates(new Random(seed));
			var wrong = new List<string>();
			var compared = 0;
			for (var i = 0; i < 150; i++)
			{
				var selector = dates.Group();
				var request = new TableRequest { GroupBy = ["Id % 2"], Columns = [selector] };
				if (variables)
					request = LiteralsAsVariables(request);
				string expected, actual;
				try
				{
					expected = Moments(shaper.Table(memory, request));
				}
				catch (QueryRequestException)
				{
					continue;
				}
				try
				{
					actual = Moments(await shaper.TableAsync(context.Stamps, request));
				}
				catch (Exception ex)
				{
					actual = $"{ex.GetType().Name}: {ex.Message.Split('\n')[0]}";
				}
				compared++;
				if (expected != actual)
					wrong.Add($"group {selector}\n    expected {expected}\n    actual   {actual}");
			}

			Assert.True(wrong.Count == 0, $"{wrong.Count} of {compared} are wrong:\n{string.Join("\n", wrong.Take(20))}");
			Assert.True(compared > 75);
		}

		/// <summary>EF Core reads the <c>Coalesce</c> of two UTC dates that can be null, joined in a group, as a <see cref="DateTimeOffset"/>.</summary>
		[Theory]
		[InlineData("Max(MaybeOffset.UtcDateTime|Coalesce(Twin.MaybeOffset.UtcDateTime|AddHours(1)))")]
		[InlineData("Max(MaybeOffset.DateTime|Coalesce(Twin.MaybeOffset.DateTime))")]
		[InlineData("Min(MaybeOffset.Date|Coalesce(Twin.MaybeOffset.UtcDateTime|AddHours(1)))")]
		public async Task AGroupsCoalesce_OfAJoinedDate_Runs(string field)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = Shaper(context);
			var memory = context.Stamps.Include(s => s.Twin).AsNoTracking().ToList().AsQueryable();

			foreach (var request in new TableRequest[]
			{
				new() { GroupBy = ["Id % 2"], Columns = [field] },
				new() { GroupBy = ["Id % 2"], Let = new Dictionary<string, QueryVariable> { ["x"] = new(field) }, Columns = [":x"] },
				new() { GroupBy = ["Id % 2"], Columns = ["Count()"], Having = [new ConditionNode { Field = field, Condition = FilterCondition.GreaterThan, Value = "2025-06-01T00:00:00Z" }] },
			})
				Assert.Equal(Moments(shaper.Table(memory, request)), Moments(await shaper.TableAsync(context.Stamps, request)));
		}

		/// <summary>EF Core reads some of them as a <see cref="DateTimeOffset"/>, which a blend's column can't hold.</summary>
		[Theory]
		[InlineData("MaybeOffset.UtcDateTime|Coalesce(DateTime(\\\"2025-01-01\\\"))")]
		[InlineData("MaybeOffset.UtcDateTime|Coalesce(Marks|Max(At.DateTime))")]
		[InlineData("Marks|Max(At.Date)")]
		[InlineData("If(Id > 1, DateTime(\\\"2025-01-01\\\"), MaybeOffset.DateTime)")]
		public async Task ABlendsDate_IsRead(string date)
		{
			await using var moments = fixture.CreateContext();
			await using var context = await Stamps(moments, "America/Mexico_City");
			var shaper = new ServiceCollection().AddSingleton(context).AddQueryShaper<StampSources>(o => o.MaxBlendSides = 1).BuildServiceProvider().GetRequiredService<IQueryShaper>().WithContext(context);
			var memory = new ServiceCollection().AddQueryShaper<MemoryStampSources>(o => o.MaxBlendSides = 1).BuildServiceProvider().GetRequiredService<IQueryShaper>()
				.WithContext(context.Stamps.Include(s => s.Marks).Include(s => s.Twin).AsNoTracking().ToList());
			var request = System.Text.Json.JsonSerializer.Deserialize<TableRequest>($$"""
				{ "dataSource": { "blend": [{ "as": "s", "dataSource": { "source": "Stamps" }, "columns": { "N": "Id", "D": "{{date}}" } }] }, "columns": ["s.N", "s.D"], "order": [{ "field": "s.N" }] }
				""", new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web))!;

			Assert.Equal(Moments(await memory.TableAsync(request)), Moments(await shaper.TableAsync(request)));
		}

		private sealed class MemoryStampSources : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureDefaultOrder<Stamp>([new(nameof(Stamp.Id))])
				.Store((List<Stamp> rows) => rows, new QueryPreset(), s => s.AddSource("Stamps", rows => rows.AsQueryable()));
		}

		// By moment: a date can be read with or without a Z.
		private static string Moments(TablePage page) => string.Join(" ", page.Rows.Select(r => string.Join(",", r.Select(v => v switch
		{
			DateTime date => date.ToString("yyyy-MM-ddTHH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture),
			DateTimeOffset date => date.UtcDateTime.ToString("yyyy-MM-ddTHH:mm:ss.ffffff", System.Globalization.CultureInfo.InvariantCulture),
			double number => Math.Round(number, 3).ToString(System.Globalization.CultureInfo.InvariantCulture),
			null => "null",
			_ => Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture),
		}))));

		// The same request, with each literal in a variable.
		private static TableRequest LiteralsAsVariables(TableRequest request)
		{
			var variables = new Dictionary<string, QueryVariable>();
			return new TableRequest
			{
				Columns = [.. request.Columns.Select(c => Named(c)!)],
				GroupBy = request.GroupBy,
				Order = [.. request.Order.Select(o => new TableOrder(Named(o.Field)!))],
				Filters = [.. request.Filters.Cast<ConditionNode>().Select(f => new ConditionNode { Field = Named(f.Field)!, Condition = f.Condition, Value = f.Value })],
				Let = variables,
			};

			string? Named(string? selector) => selector is null ? null : System.Text.RegularExpressions.Regex.Replace(selector, "DateTime\\(\"[^\"]*\"\\)", literal =>
			{
				var name = $"v{variables.Count}";
				variables[name] = literal.Value;
				return $":{name}";
			});
		}

		private sealed class RandomDates(Random random)
		{
			public const int Count = 250;

			private string Pick(params string[] items) => items[random.Next(items.Length)];

			private string Literal()
			{
				var literal = $"DateTime(\"{Pick("2025-06-15T19:30:00", "2025-03-01T00:00:00", "2025-03-08T23:30:00Z", "2026-01-01")}\")";
				return random.Next(4) == 0 ? $"({literal}|{Pick("AddHours(1.5)", "AddDays(1)", "AddYears(-1)")})" : literal;
			}

			private string Clock(string date) => $"{date}.{Pick("DateTime", "UtcDateTime", "Date")}";

			private string Field() => random.Next(14) switch
			{
				0 or 1 => Clock("Offset"),
				2 or 3 => Clock("MaybeOffset"),
				4 => Pick("Utc", "Utc.Date"),
				5 => Pick("Plain", "MaybePlain", "Plain.Date"),
				6 => $"(Marks|{Pick("Max", "Min")}({Clock("At")}))",
				7 => $"(Marks|Select({Clock("At")})|Distinct()|{Pick("Max", "Min")}())",
				8 => $"(Marks|OrderBy(Id)|Select({Clock("At")})|{Pick("First", "Last")}())",
				9 => $"(Marks|OrderBy(Id)|{Pick("First", "Last")}()|{Clock("At")})",
				10 => $"({Pick("Offset", "MaybeOffset")}.{Pick("DateTime", "UtcDateTime", "Date")}|{Pick("AddMonths", "AddDays", "AddYears")}({Pick("1", "-1")}))",
				11 or 12 => Clock($"Twin.{Pick("Offset", "MaybeOffset")}"),
				_ => $"(Marks|{Pick("Max", "Min")}(At.{Pick("DateTime", "UtcDateTime", "Date")}|{Pick("AddMonths", "AddDays")}(1)))",
			};

			private string Date(int depth) => (depth == 0 ? 0 : random.Next(7)) switch
			{
				0 or 1 or 2 => Field(),
				3 => $"({Date(depth - 1)}|{Pick("AddHours", "AddMinutes", "AddDays", "AddMonths")}({Pick("5", "-7")}))",
				4 => $"({Date(depth - 1)}|Coalesce({DateOrLiteral(depth - 1)}))",
				5 => $"If({Pick("Id > 1", "MaybeOffset == null", "MaybePlain == null")}, {DateOrLiteral(depth - 1)}, {Date(depth - 1)})",
				_ => $"If({Pick("Id > 1", "Id == 2")}, {Date(depth - 1)}, {DateOrLiteral(depth - 1)})",
			};

			private string DateOrLiteral(int depth) => random.Next(3) == 0 ? Literal() : Date(depth);

			public string Group()
			{
				var date = $"{Pick("Max", "Min")}({Date(2)})";
				return random.Next(4) switch
				{
					0 or 1 => date,
					2 => $"{date}|{Pick("ToDateOnly", "ToTimeOnly")}()",
					_ => $"{date}|{Pick("DiffDays", "DiffHours", "DiffMinutes")}({Literal()})",
				};
			}

			public string Union() => random.Next(4) == 0 ? Literal() : Date(1);

			public string Selector(out bool isCondition)
			{
				var shape = random.Next(9);
				isCondition = shape is >= 2 and <= 5;
				return shape switch
				{
					0 or 1 => Date(3),
					2 or 3 => $"{Date(2)} {Pick("==", "!=", "<", ">=")} {DateOrLiteral(2)}",
					4 => $"{Date(2)}|In({DateOrLiteral(1)}, {Literal()})",
					5 => $"{Date(2)}|In(Marks|{Pick("", "Where(At != null)|")}Select({Clock("At")}{Pick("", "|AddHours(1)")}){Pick("", "|Distinct()")})",
					6 => $"{Date(2)}|{Pick("ToDateOnly", "ToTimeOnly")}()",
					_ => $"{Date(2)}|{Pick("DiffDays", "DiffHours", "DiffMinutes")}({DateOrLiteral(2)})",
				};
			}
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
