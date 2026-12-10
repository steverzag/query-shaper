using System.Globalization;
using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// A division by zero gives <see langword="null"/> on every provider, as in memory, where a database would fail or
	/// return its own value; other divisions give what they give in memory.
	/// </summary>
	public abstract class DivisionProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static Expression<Func<Scalar, TValue>> Lambda<TValue>(string selector)
		{
			var parameter = Expression.Parameter(typeof(Scalar), "x");
			return Expression.Lambda<Func<Scalar, TValue>>(SelectorExpressions.CreateMemberAccess(parameter, (PropertySelector<Scalar>)selector), parameter);
		}

		private static string Text(object? value) => value switch
		{
			null => "null",
			decimal number => Math.Round(number, 6).ToString("0.######", CultureInfo.InvariantCulture),
			double number => Math.Round(number, 6).ToString("0.######", CultureInfo.InvariantCulture),
			_ => Convert.ToString(value, CultureInfo.InvariantCulture)!,
		};

		private void AssertSame<TValue>(string selector)
		{
			var lambda = Lambda<TValue>(selector);
			using var context = fixture.CreateContext();
			var expected = fixture.Scalars.AsQueryable().OrderBy(s => s.Id).Select(lambda).AsEnumerable().Select(v => Text(v)).ToList();
			var actual = context.Scalars.OrderBy(s => s.Id).Select(lambda).AsEnumerable().Select(v => Text(v)).ToList();

			Assert.Equal("null", expected[0]);
			Assert.Equal(expected, actual);
		}

		[Fact]
		public void AnInteger_ByZero_IsNull() => AssertSame<int?>("Number / (Number - 10)");

		[Fact]
		public void ADouble_ByZero_IsNull() => AssertSame<double?>("Real / (Number - 10)");

		[Fact]
		public void ADecimal_ByZero_IsNull() => AssertSame<decimal?>("Amount / (Number - 10)");

		[Fact]
		public void ADivisionByZero_FiltersAsNull()
		{
			var predicate = Lambda<bool>("Number / (Number - 10) == null");
			using var context = fixture.CreateContext();

			Assert.Equal([1], context.Scalars.Where(predicate).Select(s => s.Id).ToList());
		}
	}
}
