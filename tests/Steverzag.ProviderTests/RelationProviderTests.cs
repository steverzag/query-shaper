using System.Globalization;
using System.Linq.Expressions;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;
using Xunit.Abstractions;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// The probe decision 090.8 asks for before any relation API: a relation is a correlated subquery over a restricted
	/// source, captured the way a bound shaper would hold it. Many relations are built through per-row names
	/// (<see cref="SelectorNames"/>, 083.5), so PropertySelectors builds the aggregates on top as it will through
	/// <c>SelectorMembers</c>. Every result is compared with LINQ to objects over the same restricted rows.
	/// </summary>
	public abstract class RelationProviderTests<TFixture>(TFixture fixture, ITestOutputHelper output) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		// Restricted sources: Leads without Lost (1, 2, 4, 5), Visits without bots (all but 5).
		//
		// | Lead | Rep | Visits | last visit | Tours fee |
		// | 1    | 7   | 2      | 2026-02-03 | 50        |
		// | 2    | 7   | 1      | 2026-06-20 | 0         |
		// | 4    | 8   | 2      | 2026-10-10 | 75        |
		// | 5    | 7   | 0      | null       | 50        |
		//
		// Visit → Lead: visits 4 (lead 3 is Lost), 7 (no lead) and 8 (lead 9 doesn't exist) have none.

		private sealed record Sources(IQueryable<Lead> Leads, IQueryable<Visit> Visits, IQueryable<Tour> Tours);

		private sealed record KeySum(int Key, int Value);

		private sealed record KeyCount(LeadStatus? Key, int Count);

		private sealed record KindCount(string? Kind, int Count);

		private sealed record Pair(object? A, object? B);

		private static Sources Restrict(IQueryable<Lead> leads, IQueryable<Visit> visits, IQueryable<Tour> tours)
			=> new(leads.Where(l => l.Status != LeadStatus.Lost), visits.Where(v => !v.Bot), tours);

		private static Sources Database(MomentContext context) => Restrict(context.Leads, context.Visits, context.Tours);

		private static Sources Memory(MomentContext context)
			=> Restrict(context.Leads.ToList().AsQueryable(), context.Visits.ToList().AsQueryable(), context.Tours.ToList().AsQueryable());

		// ---- the relations, as 090.3 builds them: the key lifted to int? (090.b) where one side is nullable

		private static SelectorNames LeadRelations(Sources sources)
		{
			var visits = sources.Visits;
			var tours = sources.Tours;
			return SelectorNames.Empty
				.Add<Lead, IQueryable<Visit>>("Visits", l => visits.Where(v => v.LeadId == (int?)l.Id))
				.Add<Lead, IQueryable<Tour>>("Tours", l => tours.Where(t => t.LeadId == l.Id));
		}

		private static SelectorNames VisitRelations(Sources sources)
		{
			var leads = sources.Leads;
			return SelectorNames.Empty.Add<Visit, Lead>("Lead", v => leads.Where(l => (int?)l.Id == v.LeadId).FirstOrDefault()!);
		}

		/// <summary>A one-to-one member with the null guard of 076, written out: <c>lead == null ? null : lead.Member</c>.</summary>
		private static Expression<Func<Visit, object?>> GuardedLead<T>(Sources sources, Expression<Func<Lead, T>> member)
		{
			var leads = sources.Leads;
			Expression<Func<Visit, Lead?>> one = v => leads.Where(l => (int?)l.Id == v.LeadId).FirstOrDefault();
			var lead = one.Body;
			var value = new Replace(member.Parameters[0], lead).Visit(member.Body);
			var body = Expression.Condition(
				Expression.Equal(lead, Expression.Constant(null, typeof(Lead))),
				Expression.Constant(null, typeof(object)),
				Expression.Convert(value, typeof(object)));
			return Expression.Lambda<Func<Visit, object?>>(body, one.Parameters);
		}

		private static Expression<Func<TRow, TResult>> Lambda<TRow, TResult>(SelectorNames names, string text)
		{
			var row = Expression.Parameter(typeof(TRow), "row");
			Expression body = SelectorExpressions.CreateMemberAccess(row, names.Parse<TRow>(text));
			if (body.Type != typeof(TResult))
				body = Expression.Convert(body, typeof(TResult));
			return Expression.Lambda<Func<TRow, TResult>>(body, row);
		}

		private static Expression<Func<IGrouping<int, Lead>, KeySum>> SumPerGroup(Expression<Func<Lead, int>> value)
		{
			var group = Expression.Parameter(typeof(IGrouping<int, Lead>), "g");
			var sum = Expression.Call(typeof(Enumerable), nameof(Enumerable.Sum), [typeof(Lead)], group, value);
			return Expression.Lambda<Func<IGrouping<int, Lead>, KeySum>>(
				Expression.New(typeof(KeySum).GetConstructors()[0], Expression.Property(group, nameof(IGrouping<int, Lead>.Key)), sum), group);
		}

		private static Expression<Func<IGrouping<int, Lead>, bool>> SumAbove(Expression<Func<Lead, int>> value, int limit)
		{
			var group = Expression.Parameter(typeof(IGrouping<int, Lead>), "g");
			var sum = Expression.Call(typeof(Enumerable), nameof(Enumerable.Sum), [typeof(Lead)], group, value);
			return Expression.Lambda<Func<IGrouping<int, Lead>, bool>>(Expression.GreaterThan(sum, Expression.Constant(limit)), group);
		}

		private static Expression<Func<Visit, Pair>> Both(Expression<Func<Visit, object?>> a, Expression<Func<Visit, object?>> b)
		{
			var row = a.Parameters[0];
			return Expression.Lambda<Func<Visit, Pair>>(
				Expression.New(typeof(Pair).GetConstructors()[0], a.Body, new Replace(b.Parameters[0], row).Visit(b.Body)), row);
		}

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
			DateTime date => date.ToString("O", CultureInfo.InvariantCulture)[..19],
			decimal money => money.ToString("0.00", CultureInfo.InvariantCulture),
			_ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
		};

		// ---- one-to-many

		[Fact]
		public void Many_CountsPerRow_AsExpected()
		{
			using var context = fixture.CreateContext();
			var sources = Database(context);

			var counts = sources.Leads.OrderBy(l => l.Id).Select(Lambda<Lead, int>(LeadRelations(sources), ":Visits|Count()")).ToList();

			Assert.Equal([2, 1, 2, 0], counts);
		}

		[Theory]
		[InlineData(":Visits|Count()")]
		[InlineData(":Visits|Max(At)")]
		[InlineData(":Visits|Min(Page)")]
		[InlineData(":Tours|Sum(Fee)")]
		[InlineData(":Visits|Count() + :Tours|Count()")]
		[InlineData("If(:Visits|Count() > 0, \"visited\", \"cold\")")]
		public void Many_InAColumn(string selector)
			=> Same(s => s.Leads.OrderBy(l => l.Id).Select(Lambda<Lead, object?>(LeadRelations(s), selector)));

		[Theory]
		[InlineData(":Visits|Count() > 1")]
		[InlineData(":Visits|Count() == 0")]
		[InlineData(":Visits|Max(At) >= DateTime(\"2026-06-01T00:00:00Z\")")]
		[InlineData(":Visits|Count() > :Tours|Count()")]
		public void Many_InAFilter(string condition)
			=> Same(s => s.Leads.Where(Lambda<Lead, bool>(LeadRelations(s), condition)).OrderBy(l => l.Id).Select(l => (object?)l.Id));

		[Fact]
		public void Many_InTheOrder_WithAPage()
			=> Same(s => s.Leads
				.OrderByDescending(Lambda<Lead, int>(LeadRelations(s), ":Visits|Count()"))
				.ThenBy(l => l.Id)
				.Skip(1).Take(2)
				.Select(l => (object?)l.Id));

		[Fact]
		public void Many_InTheOrder_ByANullableValue_NullsFirst()
			=> Same(s => s.Leads
				.OrderByDescending(Lambda<Lead, bool>(LeadRelations(s), ":Visits|Max(At) == null"))
				.ThenBy(Lambda<Lead, DateTime?>(LeadRelations(s), ":Visits|Max(At)"))
				.ThenBy(l => l.Id)
				.Select(l => (object?)l.Id));

		[Fact]
		public void Many_InsideAnAggregate_PerGroup()
			=> Same(s => s.Leads
				.GroupBy(l => l.RepId)
				.Select(SumPerGroup(Lambda<Lead, int>(LeadRelations(s), ":Visits|Count()"))), unordered: true);

		[Fact]
		public void Many_InHaving()
			=> Same(s => s.Leads
				.GroupBy(l => l.RepId)
				.Where(SumAbove(Lambda<Lead, int>(LeadRelations(s), ":Visits|Count()"), 2))
				.Select(g => (object?)g.Key));

		[Fact]
		public void Many_AsAGroupKey()
			=> Same(s => s.Leads
				.GroupBy(Lambda<Lead, int>(LeadRelations(s), ":Visits|Count()"))
				.Select(g => new KeySum(g.Key, g.Count())), unordered: true);

		// ---- one-to-one

		[Fact]
		public void One_Guarded_InColumns_IsNullWithoutALead()
		{
			using var context = fixture.CreateContext();
			var sources = Database(context);

			var created = sources.Visits.OrderBy(v => v.Id).Select(GuardedLead(sources, l => l.CreatedAt)).ToList();

			Assert.Equal(8, created.Count);
			Assert.Equal([null, null, null], new[] { created[3], created[5], created[6] });
		}

		[Fact]
		public void One_Guarded_TwoMembersInOneRow()
			=> Same(s => s.Visits.OrderBy(v => v.Id).Select(Both(GuardedLead(s, l => l.CreatedAt), GuardedLead(s, l => l.RepId))));

		[Theory]
		[InlineData(":Lead|CreatedAt")]
		[InlineData(":Lead|Status")]
		[InlineData(":Lead|RepId")]
		public void One_ThroughANameWithoutAGuard(string selector)
			=> Same(s => s.Visits.OrderBy(v => v.Id).Select(Lambda<Visit, object?>(VisitRelations(s), selector)));

		[Fact]
		public void One_InAFilter()
			=> Same(s => s.Visits
				.Where(Lambda<Visit, bool>(VisitRelations(s), ":Lead|CreatedAt >= DateTime(\"2026-06-01T00:00:00Z\")"))
				.OrderBy(v => v.Id)
				.Select(v => (object?)v.Id));

		[Fact]
		public void One_AsAGroupKey()
			=> Same(s => s.Visits
				.GroupBy(Lambda<Visit, LeadStatus?>(VisitRelations(s), ":Lead|Status"))
				.Select(g => new KeyCount(g.Key, g.Count())), unordered: true);

		// ---- a one-to-one value in a union slot

		[Fact]
		public void Union_WithAOneToOneSlot_Filtered_NotGrouped()
			=> Same(s =>
			{
				var leads = s.Leads;
				var since = Lead.Utc(2026, 6, 1);
				return s.Visits
					.Select(v => new SlotRow { S0 = "Visits", L0 = v.Id, D0 = leads.Where(l => (int?)l.Id == v.LeadId).Select(l => (DateTime?)l.CreatedAt).FirstOrDefault() })
					.Concat(s.Leads.Select(l => new SlotRow { S0 = "Leads", L0 = l.Id, D0 = l.CreatedAt }))
					.Where(r => r.D0 >= since)
					.OrderBy(r => r.S0).ThenBy(r => r.L0)
					.Select(r => (object?)(r.S0 + r.L0));
			});

		[Fact]
		public void Union_WithAOneToOneSlot_Grouped_NotFiltered()
			=> Same(s =>
			{
				var leads = s.Leads;
				return s.Visits
					.Select(v => new SlotRow { S0 = "Visits", L0 = v.Id, D0 = leads.Where(l => (int?)l.Id == v.LeadId).Select(l => (DateTime?)l.CreatedAt).FirstOrDefault() })
					.Concat(s.Leads.Select(l => new SlotRow { S0 = "Leads", L0 = l.Id, D0 = l.CreatedAt }))
					.GroupBy(r => r.S0)
					.Select(g => new KindCount(g.Key, g.Count(r => r.D0 != null)));
			}, unordered: true);

		// ---- two hops, and inside a union branch

		[Fact]
		public void TwoHops_ATourThroughItsLeadToTheLeadsVisits()
			=> Same(s =>
			{
				var (leads, visits) = (s.Leads, s.Visits);
				return s.Tours.OrderBy(t => t.Id)
					.Select(t => (object?)visits.Where(v => v.LeadId == (int?)leads.Where(l => l.Id == t.LeadId).FirstOrDefault()!.Id).Count());
			});

		[Fact]
		public void One_InsideAUnionBranch()
			=> Same(s =>
			{
				var leads = s.Leads;
				var since = Lead.Utc(2026, 6, 1);
				return s.Visits
					.Select(v => new SlotRow
					{
						S0 = "Visits",
						L0 = v.Id,
						D0 = leads.Where(l => (int?)l.Id == v.LeadId).FirstOrDefault() == null
							? null
							: (DateTime?)leads.Where(l => (int?)l.Id == v.LeadId).FirstOrDefault()!.CreatedAt,
					})
					.Concat(s.Leads.Select(l => new SlotRow { S0 = "Leads", L0 = l.Id, D0 = l.CreatedAt }))
					.Where(r => r.D0 >= since)
					.GroupBy(r => r.S0)
					.Select(g => new KindCount(g.Key, g.Count()));
			}, unordered: true);

		// ---- compilation and SQL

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
				var names = SelectorNames.Empty.Add<Lead, IQueryable<Visit>>("Visits", l => visits.Where(v => v.LeadId == (int?)l.Id));
				_ = context.Leads.OrderBy(l => l.Id).Select(Lambda<Lead, int>(names, ":Visits|Count()")).ToList();
				return compilations.Count(context);
			}

			Assert.True(Run(Lead.Utc(2026, 1, 1)) > 0);
			Assert.Equal(0, Run(Lead.Utc(2026, 6, 1)));
		}

		[Fact]
		public void Sql_ForTheReport()
		{
			using var context = fixture.CreateContext();
			var sources = Database(context);
			var names = VisitRelations(sources);

			Write("many: count per lead",
				sources.Leads.Select(Lambda<Lead, int>(LeadRelations(sources), ":Visits|Count()")).ToQueryString());
			Write("one: two members through a name",
				sources.Visits.Select(Both(Lambda<Visit, object?>(names, ":Lead|CreatedAt"), Lambda<Visit, object?>(names, ":Lead|RepId"))).ToQueryString());
			Write("one: two members, guarded",
				sources.Visits.Select(Both(GuardedLead(sources, l => l.CreatedAt), GuardedLead(sources, l => l.RepId))).ToQueryString());
		}

		private void Write(string title, string sql)
		{
			var selects = Regex.Count(sql, @"\bSELECT\b", RegexOptions.IgnoreCase);
			output.WriteLine($"-- {fixture.Provider}, {title}: {selects} SELECT");
			output.WriteLine(sql);
			output.WriteLine("");
		}

		private sealed class Replace(ParameterExpression from, Expression to) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : base.VisitParameter(node);
		}
	}

	public sealed class SqliteRelationTests(SqliteFixture fixture, ITestOutputHelper output) : RelationProviderTests<SqliteFixture>(fixture, output);

	public sealed class SqlServerRelationTests(SqlServerFixture fixture, ITestOutputHelper output) : RelationProviderTests<SqlServerFixture>(fixture, output);

	public sealed class PostgreSqlRelationTests(PostgreSqlFixture fixture, ITestOutputHelper output) : RelationProviderTests<PostgreSqlFixture>(fixture, output);
}
