using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Selectors over <see cref="DateTimeOffset"/>: the literal, the add functions, <c>Coalesce</c>, <c>If</c>, <c>Min</c> /
	/// <c>Max</c> and comparisons. Each one returns what its compiled form returns in memory, compared as instants.
	/// </summary>
	public abstract class DateTimeOffsetSelectorProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static Expression<Func<T, TResult>> Lambda<T, TResult>(string text)
		{
			var parameter = Expression.Parameter(typeof(T), "x");
			var body = SelectorExpressions.CreateMemberAccess(parameter, (PropertySelector<T>)text);
			if (body.Type != typeof(TResult))
				body = Expression.Convert(body, typeof(TResult));
			return Expression.Lambda<Func<T, TResult>>(body, parameter);
		}

		private List<int> Where(string condition)
		{
			using var context = fixture.CreateContext();
			return [.. context.Moments.Where(Lambda<Moment, bool>(condition)).Select(m => m.Id).Order()];
		}

		private List<int> WhereInMemory(string condition)
			=> [.. fixture.Rows.AsQueryable().Where(Lambda<Moment, bool>(condition)).Select(m => m.Id).Order()];

		private List<DateTimeOffset?> Select(string selector)
		{
			using var context = fixture.CreateContext();
			return [.. context.Moments.OrderBy(m => m.Id).Select(Lambda<Moment, DateTimeOffset?>(selector))];
		}

		private List<DateTimeOffset?> SelectInMemory(string selector)
			=> [.. fixture.Rows.OrderBy(m => m.Id).AsQueryable().Select(Lambda<Moment, DateTimeOffset?>(selector))];

		protected abstract bool TranslatesComparisons { get; }

		protected abstract bool TranslatesAdds { get; }

		[Theory]
		[InlineData("AtOffset > DateTimeOffset(\"2025-01-01T00:00:00Z\")")]
		[InlineData("AtOffset <= DateTimeOffset(\"2025-12-31T23:00:00-03:00\")")]
		[InlineData("MaybeAtOffset > DateTimeOffset(\"2025-01-01T00:00:00Z\") || MaybeAtOffset == null")]
		[InlineData("MaybeAtOffset|Coalesce(AtOffset) < DateTimeOffset(\"2025-01-01T00:00:00Z\")")]
		public void AComparisonWithALiteral_MatchesMemory(string condition)
		{
			if (!TranslatesComparisons)
			{
				Assert.Throws<InvalidOperationException>(() => Where(condition));
				return;
			}

			Assert.Equal(WhereInMemory(condition), Where(condition));
		}

		[Fact]
		public void Equality_WithALiteral_ComparesInstants()
		{
			// Row 2 is 2026-01-01T00:00:00Z stored at UTC on every provider.
			const string condition = "AtOffset == DateTimeOffset(\"2026-01-01T02:00:00+02:00\")";

			if (!TranslatesComparisons)
			{
				// SQLite compares the stored text, so the same instant in another offset doesn't match.
				Assert.Empty(Where(condition));
				return;
			}

			Assert.Equal([2], Where(condition));
			Assert.Equal(WhereInMemory(condition), Where(condition));
		}

		[Theory]
		[InlineData("AtOffset|AddYears(1)")]
		[InlineData("AtOffset|AddMonths(1)")]
		[InlineData("AtOffset|AddDays(1)")]
		[InlineData("AtOffset|AddHours(-6)")]
		[InlineData("AtOffset|AddMinutes(90)")]
		[InlineData("AtOffset|AddSeconds(30)")]
		[InlineData("MaybeAtOffset|AddDays(1)")]
		public void AnAdd_AsAColumn_MatchesMemory(string selector)
		{
			// SQLite doesn't translate it; EF reads the final projection in memory there.
			Assert.Equal(SelectInMemory(selector), Select(selector));
		}

		[Theory]
		[InlineData("AtOffset|AddDays(1) > DateTimeOffset(\"2026-01-01T12:00:00Z\")")]
		[InlineData("AtOffset|AddHours(-6) < AtOffset")]
		[InlineData("MaybeAtOffset|AddMonths(1) == null")]
		[InlineData("AtOffset|AddYears(1) == AtOffset|AddYears(1)")]
		public void AnAdd_InAFilter_MatchesMemory(string condition)
		{
			if (!TranslatesAdds)
			{
				Assert.Throws<InvalidOperationException>(() => Where(condition));
				return;
			}

			Assert.Equal(WhereInMemory(condition), Where(condition));
		}

		[Theory]
		[InlineData("MaybeAtOffset|Coalesce(AtOffset)")]
		[InlineData("MaybeAtOffset|Coalesce(DateTimeOffset(\"2000-01-01T00:00:00Z\"))")]
		[InlineData("If(MaybeAtOffset == null, DateTimeOffset(\"2000-01-01T00:00:00Z\"), AtOffset)")]
		public void CoalesceAndIf_MatchMemory(string selector)
		{
			Assert.Equal(SelectInMemory(selector), Select(selector));
		}

		[Fact]
		public void TheLiteralAlone_AsAColumn()
		{
			const string selector = "DateTimeOffset(\"2000-01-01T00:00:00+02:00\")";

			// SQL Server sends the constant as text and can't read it back; the same holds for DateTime and DateOnly literals.
			if (fixture.Provider == Provider.SqlServer)
			{
				Assert.Throws<InvalidCastException>(() => Select(selector));
				return;
			}

			Assert.Equal(SelectInMemory(selector), Select(selector));
		}

		[Theory]
		[InlineData("AtOffset|Min()")]
		[InlineData("AtOffset|Max()")]
		[InlineData("MaybeAtOffset|Max()")]
		public void MinAndMax_OverAGroup_MatchMemory(string selector)
		{
			var lambda = Lambda<IGrouping<bool, Moment>, DateTimeOffset?>(selector);
			using var context = fixture.CreateContext();

			var expected = fixture.Rows.GroupBy(m => true).AsQueryable().Select(lambda).Single();

			if (!TranslatesComparisons)
			{
				Assert.ThrowsAny<Exception>(() => context.Moments.GroupBy(m => true).Select(lambda).Single());
				return;
			}

			Assert.Equal(expected, context.Moments.GroupBy(m => true).Select(lambda).Single());
		}
	}

	public sealed class SqliteDateTimeOffsetSelectorTests(SqliteFixture fixture) : DateTimeOffsetSelectorProviderTests<SqliteFixture>(fixture)
	{
		protected override bool TranslatesComparisons => false;
		protected override bool TranslatesAdds => false;
	}

	public sealed class SqlServerDateTimeOffsetSelectorTests(SqlServerFixture fixture) : DateTimeOffsetSelectorProviderTests<SqlServerFixture>(fixture)
	{
		protected override bool TranslatesComparisons => true;
		protected override bool TranslatesAdds => true;
	}

	public sealed class PostgreSqlDateTimeOffsetSelectorTests(PostgreSqlFixture fixture) : DateTimeOffsetSelectorProviderTests<PostgreSqlFixture>(fixture)
	{
		protected override bool TranslatesComparisons => true;
		protected override bool TranslatesAdds => true;
	}
}
