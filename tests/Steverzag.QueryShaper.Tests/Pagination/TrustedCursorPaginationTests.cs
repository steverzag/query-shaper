using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Pagination
{
	/// <summary>
	/// The trusted keyset method (decision 105): <c>CursorPaginate</c> takes the order itself, and walking every page gives
	/// the whole ordered query, with empty values last, on SQLite and in memory.
	/// </summary>
	public class TrustedCursorPaginationTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static List<int> Walk(IQueryable<Product> source, OrderParameters[] order, int size)
		{
			var ids = new List<int>();
			string? after = null;
			do
			{
				var page = source.CursorPaginate(order, size, after);
				Assert.True(page.Items.Count <= size);
				ids.AddRange(page.Items.Select(p => p.Id));
				after = page.NextCursor;
			}
			while (after is not null);
			return ids;
		}

		public static readonly TheoryData<int> Sizes = [1, 2, 3, 10];

		[Theory]
		[MemberData(nameof(Sizes))]
		public void WalkingEveryPage_GivesTheWholeOrder(int size)
		{
			using var context = Database.CreateContext();
			OrderParameters[] order = [new(nameof(Product.Grade)), new(nameof(Product.Quantity), OrderDirection.Descending), new(nameof(Product.Id))];

			Assert.Equal([4, 1, 2, 3], Walk(context.Products, order, size));
			Assert.Equal([4, 1, 2, 3], Walk(context.Products.ToList().AsQueryable(), order, size));
		}

		[Theory]
		[MemberData(nameof(Sizes))]
		public void EmptyValues_SortLast(int size)
		{
			using var context = Database.CreateContext();
			OrderParameters[] order = [new(nameof(Product.NullableQuantity), OrderDirection.Descending), new(nameof(Product.Id))];

			Assert.Equal([4, 1, 3, 2], Walk(context.Products, order, size));
		}

		[Fact]
		public void TheQueryIsFiltered_ByTheCaller()
		{
			using var context = Database.CreateContext();

			var page = context.Products.Where(p => p.IsActive).CursorPaginate([new OrderParameters<Product>("Name")], 2);

			Assert.Equal(["Hammer", "Rake"], page.Items.Select(p => p.Name));
			Assert.True(page.HasMore);
		}

		[Fact]
		public void AWrongCall_IsAnArgumentError()
		{
			using var context = Database.CreateContext();

			Assert.Throws<ArgumentException>(() => context.Products.CursorPaginate([], 2));
			Assert.Throws<ArgumentOutOfRangeException>(() => context.Products.CursorPaginate([new OrderParameters("Id")], 0));
			Assert.Throws<SelectorParseException>(() => context.Products.CursorPaginate([new OrderParameters("Nope")], 2));
		}

		[Fact]
		public void ACursorFromAnotherOrder_IsAQueryRequestException()
		{
			using var context = Database.CreateContext();
			var first = context.Products.CursorPaginate([new OrderParameters("Name"), new OrderParameters("Id")], 1);

			var ex = Assert.Throws<QueryRequestException>(() => context.Products.CursorPaginate([new OrderParameters("Id")], 1, first.NextCursor));

			Assert.Contains("different order", ex.Detail);
			Assert.Throws<QueryRequestException>(() => context.Products.CursorPaginate([new OrderParameters("Id")], 1, "not-a-cursor"));
		}
	}
}
