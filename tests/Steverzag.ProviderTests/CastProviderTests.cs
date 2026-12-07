using System.Linq.Expressions;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// Decision 093.7's casts on each provider: the same values as in memory, truncation included (PostgreSQL's own cast
	/// rounds), and an overflow is an error rather than a wrapped value.
	/// </summary>
	public abstract class CastProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		public static TheoryData<string> Casts =>
		[
			"Real|ToInt()", "(Real * -1)|ToInt()", "Single|ToInt()", "Real|ToLong()", "(Real * 1000000000)|ToLong()",
			"Tiny|ToInt()", "Small|ToLong()", "Number|ToLong()",
			"Number|ToDouble()", "Big|ToDouble()", "Single|ToDouble()", "Amount|ToDouble()",
			"Number|ToDecimal()", "Big|ToDecimal()", "Small|ToDecimal()",
			"Number|ToText()", "Big|ToText()", "Small|ToText()", "Flag|ToText()", "Amount|ToText()", "MaybeAmount|ToText()",
			"Number|ToDouble() / 4", "(Number + Big)|ToText()",
		];

		// Truncating a decimal, which SQLite can't translate without UseDecimalMathAsDouble, as Truncate() itself.
		public static TheoryData<string> DecimalCasts => ["Amount|ToInt()", "(Amount * -1)|ToLong()", "MaybeAmount|ToInt()"];

		private static Expression<Func<Scalar, TResult>> Lambda<TResult>(string text)
		{
			PropertySelector<Scalar> selector = text;
			var parameter = Expression.Parameter(typeof(Scalar), "s");
			return Expression.Lambda<Func<Scalar, TResult>>(SelectorExpressions.CreateMemberAccess(parameter, selector), parameter);
		}

		private static void AssertSameAsInMemory<TResult>(MomentContext context, IReadOnlyList<Scalar> rows, string text)
		{
			var lambda = Lambda<TResult>(text);
			var compiled = lambda.Compile();
			foreach (var row in rows)
			{
				var id = row.Id;
				var server = context.Scalars.Where(s => s.Id == id).GroupBy(lambda).Select(g => g.Key).Single();
				Assert.Equal(compiled(row), server);
			}
		}

		private void AssertSameAsInMemory(MomentContext context, string text)
		{
			PropertySelector<Scalar> selector = text;
			var method = typeof(CastProviderTests<TFixture>).GetMethod(nameof(AssertSameAsInMemory), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!
				.MakeGenericMethod(selector.Type!);
			try
			{
				method.Invoke(null, [context, fixture.Scalars, text]);
			}
			catch (System.Reflection.TargetInvocationException ex)
			{
				throw ex.InnerException!;
			}
		}

		[Theory]
		[MemberData(nameof(Casts))]
		public void ACast_GivesTheInMemoryValue(string text)
		{
			using var context = fixture.CreateContext();
			AssertSameAsInMemory(context, text);
		}

		[Theory]
		[MemberData(nameof(DecimalCasts))]
		public void ADecimalToAnInteger_Truncates_WithDecimalMathOnSqlite(string text)
		{
			if (fixture.Provider == Provider.Sqlite)
			{
				using var plain = fixture.CreateContext();
				Assert.Throws<InvalidOperationException>(() => AssertSameAsInMemory(plain, text));
			}
			using var context = fixture.Provider == Provider.Sqlite ? fixture.CreateContext(o => o.UseDecimalMathAsDouble()) : fixture.CreateContext();
			AssertSameAsInMemory(context, text);
		}

		[Fact]
		public void AnOverflow_IsAnError_NotAWrappedValue()
		{
			using var context = fixture.CreateContext();
			var lambda = Lambda<int>("Big|ToInt()");

			Assert.ThrowsAny<Exception>(() => context.Scalars.Where(s => s.Id == 1).GroupBy(lambda).Select(g => g.Key).Single());
			Assert.Throws<OverflowException>(() => lambda.Compile()(fixture.Scalars[0]));
		}

		[Theory]
		[InlineData("Big|ToInt()")]
		[InlineData("(Real * 10000000000)|ToInt()")]
		public async Task AnOverflow_ThroughTheEfReaders_IsA400(string text)
		{
			var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
			var shaper = new ServiceCollection().AddQueryShaper<ScalarTableConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			await using var context = fixture.CreateContext();

			var table = JsonSerializer.Deserialize<TableRequest>($$"""{ "columns": ["Number|ToInt()", "{{text}}", "Number"] }""", web)!;
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(context.Scalars, table));
			Assert.Equal("", ex.Path);
			Assert.Equal(OverflowDetail + $" The request's casts: 'Number|ToInt()' at columns[0], '{text}' at columns[1].", ex.Detail);

			if (fixture.Provider != Provider.Sqlite)
			{
				var query = JsonSerializer.Deserialize<QueryRequest>($$"""{ "filters": [{ "field": "{{text}}", "condition": "GreaterThan", "value": 0 }] }""", web)!;
				ex = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.PageAsync(context.Scalars, query));
				Assert.Equal("", ex.Path);
				Assert.StartsWith(OverflowDetail + " The request's casts: '", ex.Detail);
				Assert.EndsWith("' at filters[0].field.", ex.Detail);
			}
		}

		private const string OverflowDetail =
			"A value is out of range in the database: a cast (ToInt(), ToLong()) or the arithmetic in the request gives a number that doesn't fit its type.";

		[Fact]
		public async Task AnOverflow_WithoutACast_ListsNoCasts()
		{
			if (fixture.Provider == Provider.Sqlite)
				return; // SQLite turns integer arithmetic past a long into a real instead of failing.

			var web = new JsonSerializerOptions(JsonSerializerDefaults.Web);
			var shaper = new ServiceCollection().AddQueryShaper<ScalarTableConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			await using var context = fixture.CreateContext();

			var table = JsonSerializer.Deserialize<TableRequest>("""{ "columns": ["Big * 1000000000000", "\"ToInt()\""] }""", web)!;
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(context.Scalars, table));

			Assert.Equal("", ex.Path);
			Assert.Equal(OverflowDetail, ex.Detail);
		}
	}

	public sealed class SqliteCastTests(SqliteFixture fixture) : CastProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerCastTests(SqlServerFixture fixture) : CastProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlCastTests(PostgreSqlFixture fixture) : CastProviderTests<PostgreSqlFixture>(fixture);
}
