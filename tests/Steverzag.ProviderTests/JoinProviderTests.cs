using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// The probe decision 091.g asks for before any join API: rows joined into a typed pair (<see cref="JoinRow{TLeft, TRight}"/>,
	/// nested left-deep) along a relation over a restricted source or a model navigation, then read through selectors
	/// as the alias rewrite will write them (<c>Left.…</c>, <c>Right.…</c>). Every result is compared with LINQ to objects
	/// over the same restricted rows.
	/// </summary>
	public abstract class JoinProviderTests<TFixture>(TFixture fixture, ITestOutputHelper output) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// Restricted sources: Leads without Lost (1, 2, 4, 5), Visits without bots (all but 5).
		//
		// Leads ⋈ Visits (relation):     1: visits 1, 2 · 2: visit 3 · 4: visits 6, 9 · 5: none   → inner 5 rows, left 6
		// All leads ⋈ Contracts (model): 1: contract 1 · 4: contract 2 · 5: contract 3 · 2, 3: none → inner 3 rows, left 5
		// Visits → Lead (one-to-one):    visits 4 (lead 3 is Lost), 7 (no lead), 8 (lead 9 doesn't exist) have none

		private sealed record Sources(IQueryable<Lead> Leads, IQueryable<Lead> AllLeads, IQueryable<Visit> Visits, IQueryable<Tour> Tours, IQueryable<Contract> Contracts);

		private sealed record Cells(object? A, object? B, object? C, object? D);

		private sealed record KeyCount(int Key, int Count, int Matched);

		private sealed record PageCount(string Key, int Count);

		private static Sources Restrict(IQueryable<Lead> leads, IQueryable<Visit> visits, IQueryable<Tour> tours, IQueryable<Contract> contracts)
			=> new(leads.Where(l => l.Status != LeadStatus.Lost), leads, visits.Where(v => !v.Bot), tours, contracts);

		private static Sources Database(MomentContext context) => Restrict(context.Leads, context.Visits, context.Tours, context.Contracts);

		private static Sources Memory(MomentContext context) => Restrict(
			context.Leads.Include(l => l.Contracts).ToList().AsQueryable(),
			context.Visits.ToList().AsQueryable(),
			context.Tours.ToList().AsQueryable(),
			context.Contracts.Include(c => c.Lead).ToList().AsQueryable());

		// ---- joins, as the build would write them: SelectMany into the pair; a left join adds DefaultIfEmpty

		private static IQueryable<JoinRow<TLeft, TRight>> Join<TLeft, TRight>(IQueryable<TLeft> source, Expression<Func<TLeft, IEnumerable<TRight>>> side, bool left = false)
		{
			if (left)
				side = Expression.Lambda<Func<TLeft, IEnumerable<TRight>>>(DefaultIfEmpty(side.Body, typeof(TRight)), side.Parameters);
			return source.SelectMany(side, (l, r) => new JoinRow<TLeft, TRight> { Left = l, Right = r });
		}

		private static Expression DefaultIfEmpty(Expression collection, Type element)
			=> typeof(IQueryable).IsAssignableFrom(collection.Type)
				? Expression.Call(typeof(Queryable), nameof(Queryable.DefaultIfEmpty), [element], collection)
				: Expression.Call(typeof(Enumerable), nameof(Enumerable.DefaultIfEmpty), [element], collection);

		private static Expression<Func<Lead, IEnumerable<Visit>>> VisitsOf(Sources s)
		{
			var visits = s.Visits;
			return l => visits.Where(v => v.LeadId == (int?)l.Id);
		}

		private static Expression<Func<Visit, IEnumerable<Lead>>> LeadOf(Sources s)
		{
			var leads = s.Leads;
			return v => leads.Where(l => (int?)l.Id == v.LeadId);
		}

		private static IQueryable<JoinRow<Lead, Visit>> LeadsVisits(Sources s, bool left = false) => Join(s.Leads, VisitsOf(s), left);

		private static IQueryable<JoinRow<Lead, Contract>> LeadsContracts(Sources s, bool left = false) => Join(s.AllLeads, l => l.Contracts, left);

		// ---- reading the pair through selectors

		private static Expression<Func<TRow, TResult>> Lambda<TRow, TResult>(string text, SelectorNames? names = null)
		{
			var row = Expression.Parameter(typeof(TRow), "row");
			Expression body = SelectorExpressions.CreateMemberAccess(row, (names ?? SelectorNames.Empty).Parse<TRow>(text));
			if (body.Type != typeof(TResult))
				body = Expression.Convert(body, typeof(TResult));
			return Expression.Lambda<Func<TRow, TResult>>(body, row);
		}

		private static Expression<Func<TRow, Cells>> Columns<TRow>(params string[] texts) => Columns<TRow>(SelectorNames.Empty, texts);

		private static Expression<Func<TRow, Cells>> Columns<TRow>(SelectorNames names, params string[] texts)
		{
			var row = Expression.Parameter(typeof(TRow), "row");
			var values = Enumerable.Range(0, 4).Select(i => i < texts.Length
				? Expression.Convert(SelectorExpressions.CreateMemberAccess(row, names.Parse<TRow>(texts[i])), typeof(object))
				: (Expression)Expression.Constant(null, typeof(object)));
			return Expression.Lambda<Func<TRow, Cells>>(Expression.New(typeof(Cells).GetConstructors()[0], values), row);
		}

		private static readonly MethodInfo ColumnsMethod = typeof(JoinProviderTests<TFixture>)
			.GetMethods(BindingFlags.NonPublic | BindingFlags.Static)
			.Single(m => m.Name == nameof(Columns) && m.GetParameters().Length == 1);

		private void Same(Func<Sources, IEnumerable<object?>> query, bool unordered = false)
		{
			using var context = fixture.CreateContext();
			var database = Format(query(Database(context)).ToList());
			var memory = Format(query(Memory(context)).ToList());
			if (unordered)
			{
				Array.Sort(database, StringComparer.Ordinal);
				Array.Sort(memory, StringComparer.Ordinal);
			}

			Assert.NotEmpty(database);
			Assert.Equal(memory, database);
		}

		private static string[] Format(IEnumerable<object?> rows) => [.. rows.Select(Text)];

		private static string Text(object? value) => value switch
		{
			null => "null",
			Cells c => string.Join(" | ", Text(c.A), Text(c.B), Text(c.C), Text(c.D)),
			DateTime date => date.ToString("O", CultureInfo.InvariantCulture)[..19],
			decimal money => money.ToString("0.00", CultureInfo.InvariantCulture),
			_ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
		};

		private List<Cells> Rows(Func<Sources, IQueryable<Cells>> query)
		{
			using var context = fixture.CreateContext();
			return query(Database(context)).ToList();
		}

		// ---- 1. the pair, built without client evaluation

		[Theory]
		[InlineData(false, 3)]
		[InlineData(true, 5)]
		public void Navigation_IntoThePair(bool left, int rows)
		{
			Assert.Equal(rows, Rows(s => LeadsContracts(s, left).Select(Columns<JoinRow<Lead, Contract>>("Left.Id", "Right.Id"))).Count);
			Same(s => LeadsContracts(s, left)
				.OrderBy(j => j.Left.Id)
				.Select(Columns<JoinRow<Lead, Contract>>("Left.Id", "Right.Id", "Right.Amount", "Right.SignedAt")), unordered: true);
		}

		[Theory]
		[InlineData(false, 5)]
		[InlineData(true, 6)]
		public void Relation_IntoThePair(bool left, int rows)
		{
			Assert.Equal(rows, Rows(s => LeadsVisits(s, left).Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Id"))).Count);
			Same(s => LeadsVisits(s, left)
				.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Id", "Right.Page", "Right.At")), unordered: true);
		}

		// ---- 2. both sides in filters, order, groups and pages; two levels

		[Theory]
		[InlineData("Left.RepId == 7 && Right.Page == \"/pricing\"")]
		[InlineData("Right.At > Left.CreatedAt")]
		[InlineData("Left.Contracts|Count() > 0 && Right.Page != \"/home\"")]
		public void BothSides_InAFilter(string condition)
			=> Same(s => LeadsVisits(s)
				.Where(Lambda<JoinRow<Lead, Visit>, bool>(condition))
				.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Id")), unordered: true);

		[Fact]
		public void BothSides_InTheOrder_WithAPage()
			=> Same(s => LeadsVisits(s)
				.OrderByDescending(Lambda<JoinRow<Lead, Visit>, DateTime>("Right.At"))
				.ThenBy(Lambda<JoinRow<Lead, Visit>, int>("Left.Id"))
				.ThenBy(Lambda<JoinRow<Lead, Visit>, int>("Right.Id"))
				.Skip(1).Take(3)
				.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Id")));

		[Fact]
		public void GroupedByTheLeftSide_WithAnAggregateOfTheRight_AndHaving()
			=> Same(s => LeadsVisits(s)
				.GroupBy(Lambda<JoinRow<Lead, Visit>, int>("Left.RepId"))
				.Where(g => g.Count() > 2)
				.Select(g => new Cells(g.Key, g.Count(), g.Max(j => j.Right.At), g.Min(j => j.Right.Page))), unordered: true);

		[Fact]
		public void GroupedByTheRightSide()
			=> Same(s => LeadsVisits(s)
				.GroupBy(Lambda<JoinRow<Lead, Visit>, string>("Right.Page"))
				.Select(g => new PageCount(g.Key, g.Count())), unordered: true);

		[Fact]
		public void TwoLevels_ARelationThenANavigationFromTheFirstSide()
			=> Same(s => Join(LeadsVisits(s), j => j.Left.Contracts)
				.Where(Lambda<JoinRow<JoinRow<Lead, Visit>, Contract>, bool>("Left.Right.Page == \"/pricing\""))
				.Select(Columns<JoinRow<JoinRow<Lead, Visit>, Contract>>("Left.Left.Id", "Left.Right.Id", "Right.Id", "Right.Amount")), unordered: true);

		[Fact]
		public void TwoLevels_Left_OrderedAndPaged()
			=> Same(s => Join(LeadsVisits(s, left: true), j => j.Left.Contracts, left: true)
				.OrderBy(Lambda<JoinRow<JoinRow<Lead, Visit>, Contract>, int>("Left.Left.Id"))
				.ThenBy(Lambda<JoinRow<JoinRow<Lead, Visit>, Contract>, bool>("Left.Right.Id == null"))
				.ThenBy(Lambda<JoinRow<JoinRow<Lead, Visit>, Contract>, int?>("Left.Right.Id"))
				.ThenBy(Lambda<JoinRow<JoinRow<Lead, Visit>, Contract>, int?>("Right.Id"))
				.Skip(1).Take(4)
				.Select(Columns<JoinRow<JoinRow<Lead, Visit>, Contract>>("Left.Left.Id", "Left.Right.Page", "Right.Amount")));

		// ---- 3. unmatched rows of a left join

		[Fact]
		public void Left_AMemberOfTheMissingSide_IsNull()
		{
			var rows = Rows(s => LeadsVisits(s, left: true)
				.Where(j => j.Left.Id == 5)
				.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Page", "Right.At", "Right.Id")));

			Assert.Equal("5 | null | null | null", Text(Assert.Single(rows)));
			Same(s => LeadsVisits(s, left: true)
				.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Page", "Right.At", "Right.Id")), unordered: true);
		}

		[Fact]
		public void Left_Grouped_CountCountsTheUnmatchedRow()
		{
			using var context = fixture.CreateContext();
			var counts = LeadsVisits(Database(context), left: true)
				.GroupBy(j => j.Left.Id)
				.Select(g => new KeyCount(g.Key, g.Count(), g.Count(j => j.Right != null)))
				.ToList()
				.OrderBy(k => k.Key)
				.ToList();

			Assert.Equal([new(1, 2, 2), new(2, 1, 1), new(4, 2, 2), new(5, 1, 0)], counts);
			Same(s => LeadsVisits(s, left: true)
				.GroupBy(j => j.Left.Id)
				.Select(g => new KeyCount(g.Key, g.Count(), g.Count(j => j.Right != null))), unordered: true);
		}

		// ---- 4. tiebreakers: the request's order, then each side's key, nulls last

		[Fact]
		public void Tiebreakers_PagesNeitherRepeatNorSkip()
		{
			IQueryable<Cells> Page(Sources s, int index) => LeadsVisits(s, left: true)
				.OrderBy(Lambda<JoinRow<Lead, Visit>, bool>("Right.Page == null"))
				.ThenBy(Lambda<JoinRow<Lead, Visit>, string?>("Right.Page"))
				.ThenBy(Lambda<JoinRow<Lead, Visit>, int>("Left.Id"))
				.ThenBy(Lambda<JoinRow<Lead, Visit>, bool>("Right.Id == null"))
				.ThenBy(Lambda<JoinRow<Lead, Visit>, int?>("Right.Id"))
				.Skip(index * 4).Take(4)
				.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Id", "Right.Page"));

			var pages = Format([.. Rows(s => Page(s, 0)), .. Rows(s => Page(s, 1))]);

			Assert.Equal(6, pages.Length);
			Assert.Equal(6, pages.Distinct().Count());
			Assert.Equal("5 | null | null | null", pages[^1]);
			Same(s => Page(s, 0));
			Same(s => Page(s, 1));
		}

		// ---- 5. one-to-one: a left join gives the relation's rows, in one join

		private static SelectorNames LeadRelation(Sources s)
		{
			var leads = s.Leads;
			return SelectorNames.Empty.Add<Visit, Lead>("Lead", v => leads.Where(l => (int?)l.Id == v.LeadId).FirstOrDefault()!);
		}

		[Fact]
		public void OneToOne_Left_GivesTheRelationsRows()
		{
			using var context = fixture.CreateContext();
			var s = Database(context);

			var joined = Format(Join(s.Visits, LeadOf(s), left: true)
				.OrderBy(j => j.Left.Id)
				.Select(Columns<JoinRow<Visit, Lead>>("Left.Id", "Right.CreatedAt", "Right.RepId", "Right.Status"))
				.ToList());
			var related = Format(s.Visits
				.OrderBy(v => v.Id)
				.Select(Columns<Visit>(LeadRelation(s), "Id", ":Lead|CreatedAt", ":Lead|RepId", ":Lead|Status"))
				.ToList());

			Assert.Equal(8, joined.Length);
			Assert.Equal(related, joined);
			Same(x => Join(x.Visits, LeadOf(x), left: true)
				.Select(Columns<JoinRow<Visit, Lead>>("Left.Id", "Right.CreatedAt", "Right.RepId", "Right.Status")), unordered: true);
		}

		[Fact]
		public void OneToOne_Inner_KeepsTheVisitsWithAnAllowedLead()
		{
			var ids = Rows(s => Join(s.Visits, LeadOf(s)).Select(Columns<JoinRow<Visit, Lead>>("Left.Id"))).Select(c => Convert.ToInt32(c.A, CultureInfo.InvariantCulture)).Order();

			Assert.Equal([1, 2, 3, 6, 9], ids);
		}

		[Theory]
		[InlineData(false)]
		[InlineData(true)]
		public void OneToOne_AReferenceNavigation(bool left)
			=> Same(s =>
			{
				var contracts = left ? s.Contracts : s.Contracts.Where(c => c.Lead != null);
				return contracts
					.Select(c => new JoinRow<Contract, Lead?> { Left = c, Right = c.Lead })
					.Select(Columns<JoinRow<Contract, Lead?>>("Left.Id", "Right.Id", "Right.Status"));
			}, unordered: true);

		// ---- 6. restrictions and compilation

		[Fact]
		public void TheTargetsRestriction_ReachesTheSql()
		{
			using var context = fixture.CreateContext();
			var sql = LeadsVisits(Database(context), left: true).Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Page")).ToQueryString();

			Assert.Contains("Bot", sql);
			Assert.Contains("Status", sql);
		}

		[Fact]
		public void ARestrictionValue_DoesNotRecompile()
		{
			using var compilations = new CompilationCounter();
			var create = fixture.WithPrivateQueryCache();

			int Run(DateTime since)
			{
				using var context = create();
				compilations.Watch(context);
				var visits = context.Visits.Where(v => !v.Bot && v.At >= since);
				_ = Join(context.Leads, l => visits.Where(v => v.LeadId == (int?)l.Id), left: true)
					.Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Page"))
					.ToList();
				return compilations.Count(context);
			}

			Assert.True(Run(Lead.Utc(2026, 1, 1)) > 0);
			Assert.Equal(0, Run(Lead.Utc(2026, 6, 1)));
		}

		// ---- 7. a union branch that joins, with a key per side

		private static IQueryable<SlotRow> Feed(Sources s)
			=> LeadsVisits(s)
				.Select(j => new SlotRow { S0 = "Visit", L0 = j.Left.Id, L1 = j.Right.Id, D0 = j.Right.At, S1 = j.Right.Page })
				.Concat(LeadsContracts(s, left: true).Select(j => new SlotRow
				{
					S0 = "Contract",
					L0 = j.Left.Id,
					L1 = j.Right == null ? null : j.Right.Id,
					D0 = j.Right == null ? null : j.Right.SignedAt,
					S1 = null,
				}));

		[Fact]
		public void UnionBranch_ThatJoins_OrderedAndPaged()
			=> Same(s => Feed(s)
				.OrderBy(r => r.D0 == null).ThenByDescending(r => r.D0)
				.ThenBy(r => r.S0).ThenBy(r => r.L0).ThenBy(r => r.L1 == null).ThenBy(r => r.L1)
				.Skip(2).Take(5)
				.Select(r => new Cells(r.S0, r.L0, r.L1, r.D0)));

		[Fact]
		public void UnionBranch_ThatJoins_Grouped()
			=> Same(s => Feed(s)
				.GroupBy(r => r.S0)
				.Select(g => new Cells(g.Key, g.Count(), g.Count(r => r.L1 != null), g.Max(r => r.D0))), unordered: true);

		// ---- 8. the pair closed at run time, three levels

		private static IQueryable JoinDynamic(IQueryable source, Func<Expression, Expression> side, bool left)
		{
			var leftType = source.ElementType;
			var row = Expression.Parameter(leftType, "row");
			var collection = side(row);
			var rightType = collection.Type.GetInterfaces().Append(collection.Type)
				.Single(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
				.GetGenericArguments()[0];
			if (left)
				collection = DefaultIfEmpty(collection, rightType);

			var pair = typeof(JoinRow<,>).MakeGenericType(leftType, rightType);
			var collectionLambda = Expression.Lambda(
				typeof(Func<,>).MakeGenericType(leftType, typeof(IEnumerable<>).MakeGenericType(rightType)), collection, row);
			var l = Expression.Parameter(leftType, "l");
			var r = Expression.Parameter(rightType, "r");
			var result = Expression.Lambda(
				Expression.MemberInit(Expression.New(pair), Expression.Bind(pair.GetProperty("Left")!, l), Expression.Bind(pair.GetProperty("Right")!, r)), l, r);

			return source.Provider.CreateQuery(Expression.Call(
				typeof(Queryable), nameof(Queryable.SelectMany), [leftType, rightType, pair],
				source.Expression, Expression.Quote(collectionLambda), Expression.Quote(result)));
		}

		/// <summary>Substitutes a path for a registered key lambda's parameter, as the build does for a relation from an alias.</summary>
		private static Expression From<TFrom, TResult>(Expression path, Expression<Func<TFrom, TResult>> relation)
			=> new Replace(relation.Parameters[0], path).Visit(relation.Body);

		private static IQueryable<Cells> ThreeLevels(Sources s)
		{
			var (visits, tours) = (s.Visits, s.Tours);
			Expression<Func<Lead, IQueryable<Visit>>> visitsOf = l => visits.Where(v => v.LeadId == (int?)l.Id);
			Expression<Func<Lead, IQueryable<Tour>>> toursOf = l => tours.Where(t => t.LeadId == l.Id);

			var rows = JoinDynamic(s.Leads, row => From(row, visitsOf), left: false);
			rows = JoinDynamic(rows, row => Expression.Property(Expression.Property(row, "Left"), nameof(Lead.Contracts)), left: true);
			rows = JoinDynamic(rows, row => From(Expression.Property(Expression.Property(row, "Left"), "Left"), toursOf), left: true);

			Assert.Equal(typeof(JoinRow<JoinRow<JoinRow<Lead, Visit>, Contract>, Tour>), rows.ElementType);

			var columns = (LambdaExpression)ColumnsMethod.MakeGenericMethod(rows.ElementType)
				.Invoke(null, [new[] { "Left.Left.Left.Id", "Left.Left.Right.Page", "Left.Right.Amount", "Right.Fee" }])!;
			return rows.Provider.CreateQuery<Cells>(Expression.Call(
				typeof(Queryable), nameof(Queryable.Select), [rows.ElementType, typeof(Cells)], rows.Expression, Expression.Quote(columns)));
		}

		[Fact]
		public void ClosedAtRunTime_ThreeLevels()
		{
			Assert.Equal(5, Rows(ThreeLevels).Count);
			Same(ThreeLevels, unordered: true);
		}

		// ---- the SQL, for the probe note

		[Fact]
		public void Sql_ForTheReport()
		{
			using var context = fixture.CreateContext();
			var s = Database(context);

			var joined = Join(s.Visits, LeadOf(s), left: true)
				.Select(Columns<JoinRow<Visit, Lead>>("Left.Id", "Right.CreatedAt", "Right.RepId")).ToQueryString();
			var related = s.Visits
				.Select(Columns<Visit>(LeadRelation(s), "Id", ":Lead|CreatedAt", ":Lead|RepId")).ToQueryString();

			Write("one-to-one as a left join: two members", joined);
			Write("one-to-one as a relation: two members", related);
			Write("relation, left join", LeadsVisits(s, left: true).Select(Columns<JoinRow<Lead, Visit>>("Left.Id", "Right.Page")).ToQueryString());
			Write("navigation, left join", LeadsContracts(s, left: true).Select(Columns<JoinRow<Lead, Contract>>("Left.Id", "Right.Amount")).ToQueryString());
			Write("three levels, closed at run time", ThreeLevels(s).ToQueryString());
			Write("union branch that joins", Feed(s).OrderBy(r => r.D0).ThenBy(r => r.L0).ThenBy(r => r.L1).Take(5).ToQueryString());

			Assert.True(Selects(joined) < Selects(related));
		}

		private static int Selects(string sql) => Regex.Count(sql, @"\bSELECT\b", RegexOptions.IgnoreCase);

		private void Write(string title, string sql)
		{
			output.WriteLine($"-- {fixture.Provider}, {title}: {Selects(sql)} SELECT");
			output.WriteLine(sql);
			output.WriteLine("");
		}

		private sealed class Replace(ParameterExpression from, Expression to) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
		}
	}

	public sealed class SqliteJoinTests(SqliteFixture fixture, ITestOutputHelper output) : JoinProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqlServerJoinTests(SqlServerFixture fixture, ITestOutputHelper output) : JoinProviderTests<SqlServerFixture>(fixture, output);

	public sealed class PostgreSqlJoinTests(PostgreSqlFixture fixture, ITestOutputHelper output) : JoinProviderTests<PostgreSqlFixture>(fixture, output);
}
