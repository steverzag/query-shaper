using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Decision 079: a condition selector returns the rows its compiled form returns in memory, on every provider. Nullable
	/// comparisons follow C# (null is unequal to a value, two nulls are equal), which EF has to keep in SQL.
	/// </summary>
	public abstract class ConditionSelectorProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static Expression<Func<T, bool>> Predicate<T>(string condition)
		{
			var parameter = Expression.Parameter(typeof(T), "x");
			var body = SelectorExpressions.CreateMemberAccess(parameter, (PropertySelector<T>)condition);
			return Expression.Lambda<Func<T, bool>>(body, parameter);
		}

		private static void AssertSameRows<T>(IQueryable<T> database, List<T> rows, Func<T, int> id, string condition)
		{
			var predicate = Predicate<T>(condition);
			var expected = rows.AsQueryable().Where(predicate).Select(id).Order().ToList();
			var actual = database.Where(predicate).AsEnumerable().Select(id).Order().ToList();

			Assert.Equal(expected, actual);
		}

		// Scalars: MaybeAmount 1 10.5, 2 9.25, 3 null; Amount 10.5, 9.25, -0.75; Level High, Low, Mid; Flag true, false, true
		[Theory]
		[InlineData("MaybeAmount > 10")]
		[InlineData("MaybeAmount <= 10")]
		[InlineData("MaybeAmount == null")]
		[InlineData("MaybeAmount != null")]
		[InlineData("MaybeAmount != 9.25m")]
		[InlineData("MaybeAmount == Amount")]
		[InlineData("MaybeAmount != Amount")]
		[InlineData("Number * 2 > Amount")]
		[InlineData("Amount * 1.5 > Real")]
		[InlineData("Big >= Number")]
		[InlineData("Level == \"High\"")]
		[InlineData("Level != \"High\"")]
		[InlineData("Level > \"Low\"")]
		[InlineData("Text == \"ab\"")]
		[InlineData("Text != \"a\" && Text != \"b\"")]
		[InlineData("Code != Code")]
		[InlineData("Flag && Number > 0")]
		[InlineData("!Flag || Big < 0")]
		[InlineData("!(Flag && MaybeAmount == null)")]
		[InlineData("(Number > 0) == Flag")]
		public void ScalarConditions_MatchMemory(string condition)
		{
			using var context = fixture.CreateContext();
			AssertSameRows(context.Scalars, fixture.Scalars, s => s.Id, condition);
		}

		[Theory]
		[InlineData("MaybeAt == null")]
		[InlineData("MaybeAt > At")]
		[InlineData("MaybeAt != At")]
		[InlineData("At >= DateTime(\"2025-01-01T00:00:00Z\")")]
		[InlineData("MaybeDay != Day")]
		[InlineData("Day < DateOnly(\"2025-06-01\")")]
		[InlineData("MaybeTime == null || MaybeTime < Time")]
		[InlineData("MaybeDuration == Duration")]
		public void DateConditions_MatchMemory(string condition)
		{
			using var context = fixture.CreateContext();
			AssertSameRows(context.Moments, fixture.Rows, m => m.Id, condition);
		}

		[Fact]
		public void ADateTimeLiteralWithoutZ_IsRejectedByNpgsql()
		{
			// A date no other test uses: EF's query cache compares DateTime values without their kind, so the same instant
			// written with Z elsewhere would reuse that plan.
			const string condition = "At >= DateTime(\"2025-06-01T00:00:00\")";
			using var context = fixture.CreateContext();

			if (fixture.Provider == Provider.PostgreSql)
			{
				var exception = Assert.ThrowsAny<Exception>(() => context.Moments.Where(Predicate<Moment>(condition)).ToList());
				Assert.Contains("UTC", exception.Message);
				return;
			}

			AssertSameRows(context.Moments, fixture.Rows, m => m.Id, condition);
		}
	}

	public sealed class SqliteConditionSelectorTests(SqliteFixture fixture) : ConditionSelectorProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerConditionSelectorTests(SqlServerFixture fixture) : ConditionSelectorProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlConditionSelectorTests(PostgreSqlFixture fixture) : ConditionSelectorProviderTests<PostgreSqlFixture>(fixture);
}
