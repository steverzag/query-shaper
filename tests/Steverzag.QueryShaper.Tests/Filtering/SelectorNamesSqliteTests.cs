using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	/// <summary>
	/// Decision 083's PropertySelectors hook on SQLite: a <c>:name</c> value is a query parameter, a per-row name is built on
	/// the row, and a name can stand for a subquery.
	/// </summary>
	public class SelectorNamesSqliteTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// Quantities: 1 Hammer 100, 2 Shovel 0, 3 Wrench 50, 4 Rake 200 (total 350, average 87.5). Reviews: 2, 1, 0, 3.

		private static Expression<Func<Product, TResult>> Lambda<TResult>(SelectorNames names, string text)
		{
			var parameter = Expression.Parameter(typeof(Product), "p");
			var body = SelectorExpressions.CreateMemberAccess(parameter, names.Parse<Product>(text));
			return Expression.Lambda<Func<Product, TResult>>(body, parameter);
		}

		private int[] Where(SelectorNames names, string condition)
		{
			using var context = Database.CreateContext();
			return context.Products.Where(Lambda<bool>(names, condition)).OrderBy(p => p.Id).Select(p => p.Id).ToArray();
		}

		[Fact]
		public void AValue_FiltersRows_AsAParameter()
		{
			var names = SelectorNames.Empty.AddValue("min", 987654);
			using var context = Database.CreateContext();

			var sql = context.Products.Where(Lambda<bool>(names, "Quantity > :min")).ToQueryString();

			Assert.Contains("@__Value_", sql);
			Assert.DoesNotContain("987654", string.Concat(sql.Split('\n').Where(line => !line.StartsWith(".param set"))));
			Assert.Equal([1, 4], Where(SelectorNames.Empty.AddValue("min", 60), "Quantity > :min"));
		}

		[Fact]
		public void AValue_InAColumn_GivesEachRowsShare()
		{
			var names = SelectorNames.Empty.AddValue("total", 350.0);
			using var context = Database.CreateContext();

			var shares = context.Products.OrderBy(p => p.Id).Select(Lambda<double>(names, "(Quantity / :total * 100)|Round(1)")).ToArray();

			Assert.Equal([28.6, 0, 14.3, 57.1], shares);
		}

		[Fact]
		public void APerRowName_IsBuiltOnTheRow()
		{
			var names = SelectorNames.Empty.Add<Product, int>("reviews", p => p.Reviews.Count);

			Assert.Equal([1, 4], Where(names, ":reviews > 1"));
		}

		[Fact]
		public void AName_CanStandForASubquery()
		{
			using var context = Database.CreateContext();
			Expression<Func<double>> average = () => context.Products.Average(p => (double)p.Quantity);
			var names = SelectorNames.Empty.Add("average", average.Body);

			var ids = context.Products.Where(Lambda<bool>(names, "Quantity > :average")).OrderBy(p => p.Id).Select(p => p.Id).ToArray();

			Assert.Equal([1, 4], ids);
		}
	}
}
