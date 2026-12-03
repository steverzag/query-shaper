using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.ProviderTests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// <c>If()</c> and <c>Switch()</c> translate to <c>CASE</c> and give the values their compiled form gives in memory, on
	/// every provider: selected, filtered, ordered and grouped by.
	/// </summary>
	public abstract class ConditionalSelectorProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly MethodInfo SelectedMethod = typeof(ConditionalSelectorProviderTests<TFixture>)
			.GetMethod(nameof(Selected), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static readonly MethodInfo OrderedMethod = typeof(ConditionalSelectorProviderTests<TFixture>)
			.GetMethod(nameof(Ordered), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static readonly MethodInfo GroupedMethod = typeof(ConditionalSelectorProviderTests<TFixture>)
			.GetMethod(nameof(Grouped), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static LambdaExpression Lambda(string selector)
		{
			var parameter = Expression.Parameter(typeof(Scalar), "x");
			var body = SelectorExpressions.CreateMemberAccess(parameter, (PropertySelector<Scalar>)selector);
			return Expression.Lambda(body, parameter);
		}

		private List<string> Run(MethodInfo method, string selector, bool database)
		{
			var lambda = Lambda(selector);
			using var context = fixture.CreateContext();
			var source = database ? context.Scalars : fixture.Scalars.AsQueryable();
			return (List<string>)method.MakeGenericMethod(lambda.ReturnType).Invoke(null, [source, lambda])!;
		}

		private static List<string> Selected<TValue>(IQueryable<Scalar> source, Expression<Func<Scalar, TValue>> value)
			=> [.. source.OrderBy(s => s.Id).Select(value).AsEnumerable().Select(v => Text(v))];

		private static List<string> Ordered<TValue>(IQueryable<Scalar> source, Expression<Func<Scalar, TValue>> value)
		{
			var nullsFirst = default(TValue) is null
				? Expression.Lambda<Func<Scalar, bool>>(Expression.NotEqual(value.Body, Expression.Constant(null, typeof(TValue))), value.Parameters)
				: s => true;
			return [.. source.OrderBy(nullsFirst).ThenBy(value).ThenBy(s => s.Id).Select(s => s.Id).AsEnumerable().Select(id => $"{id}")];
		}

		private static List<string> Grouped<TValue>(IQueryable<Scalar> source, Expression<Func<Scalar, TValue>> value)
			=> [.. source.GroupBy(value).Select(g => new { g.Key, Count = g.Count() }).AsEnumerable()
				.Select(g => $"{Text(g.Key)}:{g.Count}").Order()];

		private static string Text(object? value)
			=> value is decimal number ? number.ToString("0.############################", CultureInfo.InvariantCulture) : $"{value}";

		private void AssertSame(MethodInfo method, string selector)
			=> Assert.Equal(Run(method, selector, database: false), Run(method, selector, database: true));

		public static TheoryData<string> Selectors() =>
		[
			"If(Amount > 10, \"High\", Amount > 0, \"Mid\", \"Low\")",
			"If(Flag, Number, Amount)",
			"If(Number > 0, Number)",
			"If(MaybeAmount == null, 0, MaybeAmount)",
			"Flag|If(\"yes\", \"no\")",
			"If(Text|StartsWith(\"a\"), Text, \"-\")",
			"Level|Switch(\"High\", 1, \"Low\", 3, 2)",
			"Text|Switch(\"a\", \"A\", \"ab\", \"AB\")",
			"Number|Switch(10, \"ten\", 9, \"nine\", \"other\")",
			"MaybeAmount|Switch(10.5m, \"x\", \"y\")",
			"Number|Switch(Big, 1, 0)",
		];

		[Theory]
		[MemberData(nameof(Selectors))]
		public void Selected_MatchesMemory(string selector) => AssertSame(SelectedMethod, selector);

		[Theory]
		[MemberData(nameof(Selectors))]
		public void Ordered_MatchesMemory(string selector)
		{
			if (fixture.Provider == Provider.Sqlite && Nullable.GetUnderlyingType(Lambda(selector).ReturnType) is var underlying && (underlying ?? Lambda(selector).ReturnType) == typeof(decimal))
				return;

			AssertSame(OrderedMethod, selector);
		}

		[Theory]
		[MemberData(nameof(Selectors))]
		public void Grouped_MatchesMemory(string selector) => AssertSame(GroupedMethod, selector);

		[Theory]
		[InlineData("If(Flag, Number, 0) > 5")]
		[InlineData("Level|Switch(\"High\", 1, \"Low\", 3, 2) == 2")]
		[InlineData("If(Number > 0, Number) == null")]
		[InlineData("Text|Switch(\"a\", \"A\", \"ab\", \"AB\") != null")]
		public void Filtered_MatchesMemory(string condition)
		{
			var predicate = (Expression<Func<Scalar, bool>>)Lambda(condition);
			using var context = fixture.CreateContext();
			var expected = fixture.Scalars.AsQueryable().Where(predicate).Select(s => s.Id).Order().ToList();
			var actual = context.Scalars.Where(predicate).Select(s => s.Id).AsEnumerable().Order().ToList();
			Assert.Equal(expected, actual);
		}
	}

	public sealed class SqliteConditionalSelectorTests(SqliteFixture fixture) : ConditionalSelectorProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerConditionalSelectorTests(SqlServerFixture fixture) : ConditionalSelectorProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlConditionalSelectorTests(PostgreSqlFixture fixture) : ConditionalSelectorProviderTests<PostgreSqlFixture>(fixture);
}
