using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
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

			if (fixture.UtcOnlyTimestamps)
			{
				var exception = Assert.ThrowsAny<Exception>(() => context.Moments.Where(Predicate<Moment>(condition)).ToList());
				Assert.Contains("UTC", exception.Message);
				return;
			}

			AssertSameRows(context.Moments, fixture.Rows, m => m.Id, condition);
		}

		// Decision 133: a condition field compared with true or false is the condition itself (or its negation) in the SQL,
		// so an index on the column it compares can serve it; a bool parameter compared with the condition can't be.
		[Theory]
		[InlineData("Number * 2 > Amount", "Equals", true)]
		[InlineData("Number * 2 > Amount", "Equals", false)]
		[InlineData("Number * 2 > Amount", "NotEquals", true)]
		[InlineData("Number * 2 > Amount", "NotEquals", false)]
		[InlineData("MaybeAmount > 10", "Equals", false)]
		[InlineData("MaybeAmount > 10", "NotEquals", true)]
		[InlineData("Flag && Number > 0", "Equals", false)]
		public void AConditionField_IsThePredicateItself(string field, string condition, bool value)
		{
			var request = JsonSerializer.Deserialize<QueryRequest>(
				$$"""{ "filters": [{ "field": "{{field}}", "condition": "{{condition}}", "value": {{(value ? "true" : "false")}} }] }""",
				new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
			var shaper = new ServiceCollection()
				.AddQueryShaper<NoConfiguration>(o => o.QueryPreset = fixture.Preset)
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			using var context = fixture.CreateContext();

			var database = shaper.Query(context.Scalars, request);
			var sql = database.ToQueryString();

			Assert.Equal(
				shaper.Query(fixture.Scalars.AsQueryable(), request).Select(s => s.Id).Order().ToList(),
				database.Select(s => s.Id).AsEnumerable().Order().ToList());
			var parameter = Expression.Parameter(typeof(Scalar), "x");
			var predicate = Expression.Lambda<Func<Scalar, bool>>(
				SelectorExpressions.CreateMemberAccess(parameter, fixture.Preset.Policy.Parse<Scalar>(field)), parameter);
			var holds = value == (condition == "Equals");
			var alone = holds ? predicate : Expression.Lambda<Func<Scalar, bool>>(Expression.Not(predicate.Body), predicate.Parameters);
			Assert.Equal(context.Scalars.Where(alone).ToQueryString(), sql);
		}
	}
}
