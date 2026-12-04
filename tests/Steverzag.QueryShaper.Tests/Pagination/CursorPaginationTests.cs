using System.Buffers.Text;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Ordering;
using Steverzag.QueryShaper.Pagination;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Pagination
{
	public sealed class ProductName
	{
		public string Name { get; set; } = "";
	}

	public sealed class CursorConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Product, ProductName>(m => m.ForMember(d => d.Name, nameof(Product.Name)));
	}

	public sealed class CursorDefaultOrderConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))]);
	}

	/// <summary>
	/// Cursor (keyset) paging: walking every page by cursor gives the same rows, in the same order, as the whole ordered
	/// query, for each order and page size, on SQLite and in memory.
	/// </summary>
	public class CursorPaginationTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// | Id | Name   | Grade | IsActive | IsFeatured | Description   | NullableQty | Status       | OptionalStatus | Reviews |
		// | 1  | Hammer | A     | true     | true       | "Steel head"  | 100         | Active       | Active         | 5, 4    |
		// | 2  | Shovel | B     | true     | null       | null          | null        | Draft        | null           | 3       |
		// | 3  | Wrench | C     | false    | false      | ""            | 0           | Discontinued | Discontinued   | none    |
		// | 4  | Rake   | A     | true     | true       | "Garden rake" | 200         | Active       | Draft          | 4, 4, 2 |

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(NullsPosition? nulls = NullsPosition.Last, bool withDefault = false, Action<QueryShaperOptions>? configure = null)
		{
			var services = new ServiceCollection().AddQueryShaper<CursorConfiguration>(o =>
			{
				o.OrderNulls = nulls;
				configure?.Invoke(o);
			});
			if (withDefault)
			{
				services.AddQueryShaper<CursorDefaultOrderConfiguration>();
			}
			return services.BuildServiceProvider().GetRequiredService<IQueryShaper>();
		}

		private static QueryRequest Ordered(params OrderParameters[] order) => new() { Order = order };

		private static QueryRequest WithPage(QueryRequest request, int? size, string? after) => request with { Page = new PageRequest(Size: size) { After = after } };

		private async Task<List<int>> WalkAsync(IQueryShaper shaper, QueryRequest request, int size)
		{
			var ids = new List<int>();
			string? after = null;
			for (var pages = 0; pages < 10; pages++)
			{
				await using var context = Database.CreateContext();
				var page = await shaper.ApplyCursorPagedAsync(context.Products, WithPage(request, size, after));
				ids.AddRange(page.Items.Select(p => p.Id));
				if (page.NextCursor is null)
				{
					Assert.False(page.HasMore);
					Assert.True(page.Items.Count <= size);
					return ids;
				}
				Assert.True(page.HasMore);
				Assert.Equal(size, page.Items.Count);
				after = page.NextCursor;
			}
			throw new Xunit.Sdk.XunitException("The cursor never reached the end.");
		}

		private static List<int> Walk(IQueryShaper shaper, IQueryable<Product> source, QueryRequest request, int size)
		{
			var ids = new List<int>();
			string? after = null;
			for (var pages = 0; pages < 10; pages++)
			{
				var page = shaper.ApplyCursorPaged(source, WithPage(request, size, after));
				ids.AddRange(page.Items.Select(p => p.Id));
				if (page.NextCursor is null)
				{
					return ids;
				}
				after = page.NextCursor;
			}
			throw new Xunit.Sdk.XunitException("The cursor never reached the end.");
		}

		private List<int> Expected(IQueryShaper shaper, QueryRequest request)
		{
			using var context = Database.CreateContext();
			return [.. shaper.Apply(context.Products, request with { Order = [.. request.Order, new(nameof(Product.Id))] }).Select(p => p.Id)];
		}

		private static QueryRequestException Rejected(Func<object> act) => Assert.Throws<QueryRequestException>(act);

		// ---- walking every page gives the whole order

		public static TheoryData<string, OrderDirection> Orders() => new()
		{
			{ nameof(Product.Id), OrderDirection.Ascending },
			{ nameof(Product.Id), OrderDirection.Descending },
			{ nameof(Product.Name), OrderDirection.Ascending },
			{ nameof(Product.Name), OrderDirection.Descending },
			{ nameof(Product.Grade), OrderDirection.Ascending },
			{ nameof(Product.Grade), OrderDirection.Descending },
			{ nameof(Product.IsActive), OrderDirection.Ascending },
			{ nameof(Product.IsActive), OrderDirection.Descending },
			{ nameof(Product.IsFeatured), OrderDirection.Ascending },
			{ nameof(Product.IsFeatured), OrderDirection.Descending },
			{ nameof(Product.Description), OrderDirection.Ascending },
			{ nameof(Product.Description), OrderDirection.Descending },
			{ nameof(Product.NullableQuantity), OrderDirection.Ascending },
			{ nameof(Product.NullableQuantity), OrderDirection.Descending },
			{ nameof(Product.Status), OrderDirection.Ascending },
			{ nameof(Product.Status), OrderDirection.Descending },
			{ nameof(Product.OptionalStatus), OrderDirection.Ascending },
			{ nameof(Product.OptionalStatus), OrderDirection.Descending },
			{ nameof(Product.Code), OrderDirection.Ascending },
			{ nameof(Product.OptionalCode), OrderDirection.Descending },
			{ nameof(Product.CreatedAt), OrderDirection.Descending },
			{ nameof(Product.DeletedAt), OrderDirection.Ascending },
			{ nameof(Product.ReleaseDate), OrderDirection.Ascending },
			{ nameof(Product.OpensAt), OrderDirection.Descending },
			{ nameof(Product.DiscontinuedOn), OrderDirection.Descending },
			{ nameof(Product.Score), OrderDirection.Ascending },
			{ nameof(Product.Weight), OrderDirection.Descending },
			{ nameof(Product.Views), OrderDirection.Ascending },
			{ "Category.Name", OrderDirection.Ascending },
			{ "Reviews|Count()", OrderDirection.Descending },
			{ "Reviews.Stars|Average()", OrderDirection.Ascending },
			{ "Reviews.Stars|Average()", OrderDirection.Descending },
			{ "Quantity > 50", OrderDirection.Ascending },
			{ "If(Rating > 3, \"High\", \"Low\")", OrderDirection.Descending },
		};

		[Theory]
		[MemberData(nameof(Orders))]
		public async Task WalkingEveryPage_GivesTheWholeOrder_OnSqlite(string field, OrderDirection direction)
		{
			var shaper = Shaper();
			var request = Ordered(new OrderParameters(field, direction));
			var expected = Expected(shaper, request);
			foreach (var size in new[] { 1, 2, 3, 4 })
			{
				Assert.Equal(expected, await WalkAsync(shaper, request, size));
			}
		}

		[Theory]
		[InlineData(NullsPosition.First)]
		[InlineData(NullsPosition.Last)]
		public async Task NullsGoWhereOrderNullsSays(NullsPosition nulls)
		{
			var shaper = Shaper(nulls);
			var request = Ordered(new OrderParameters(nameof(Product.NullableQuantity)));
			var ids = await WalkAsync(shaper, request, 1);
			Assert.Equal(nulls == NullsPosition.First ? [2, 3, 1, 4] : [3, 1, 4, 2], ids);
		}

		[Fact]
		public async Task OrderNullsUnset_PutsNullsLast()
		{
			var ids = await WalkAsync(Shaper(nulls: null), Ordered(new OrderParameters(nameof(Product.NullableQuantity), OrderDirection.Descending)), 1);
			Assert.Equal([4, 1, 3, 2], ids);
		}

		[Fact]
		public async Task SeveralOrders_AreWalkedTogether()
		{
			var shaper = Shaper();
			var request = Ordered(
				new OrderParameters(nameof(Product.IsActive), OrderDirection.Descending),
				new OrderParameters(nameof(Product.Grade)),
				new OrderParameters(nameof(Product.Description), OrderDirection.Descending));
			var expected = Expected(shaper, request);
			Assert.Equal([1, 4, 2, 3], expected);
			foreach (var size in new[] { 1, 2, 3 })
			{
				Assert.Equal(expected, await WalkAsync(shaper, request, size));
			}
		}

		[Theory]
		[MemberData(nameof(Orders))]
		public void WalkingEveryPage_GivesTheWholeOrder_InMemory(string field, OrderDirection direction)
		{
			if (field.StartsWith("Category") || field.StartsWith("Reviews"))
			{
				return; // The seed rows don't link categories, and in memory they hold reviews without SQL's null average.
			}
			var shaper = Shaper(withDefault: true);
			var rows = SeedData.Products().AsQueryable();
			var request = Ordered(new OrderParameters(field, direction));
			var expected = shaper.Apply(rows, request).Select(p => p.Id).ToList();
			foreach (var size in new[] { 1, 2, 3 })
			{
				Assert.Equal(expected, Walk(shaper, rows, request, size));
			}
		}

		// ---- the page

		[Fact]
		public async Task ThePage_HasItsRowsAndACursor_UntilTheLast()
		{
			await using var context = Database.CreateContext();
			var first = await Shaper().ApplyCursorPagedAsync(context.Products, WithPage(new QueryRequest(), 3, null));
			Assert.Equal([1, 2, 3], first.Items.Select(p => p.Id));
			Assert.True(first.HasMore);
			Assert.NotNull(first.NextCursor);
			Assert.Equal(3, first.PageSize);

			var last = await Shaper().ApplyCursorPagedAsync(context.Products, WithPage(new QueryRequest(), 3, first.NextCursor));
			Assert.Equal([4], last.Items.Select(p => p.Id));
			Assert.False(last.HasMore);
			Assert.Null(last.NextCursor);
		}

		[Fact]
		public async Task APageThatEndsExactlyAtTheLastRow_HasNoCursor()
		{
			await using var context = Database.CreateContext();
			var page = await Shaper().ApplyCursorPagedAsync(context.Products, WithPage(new QueryRequest(), 4, null));
			Assert.Equal(4, page.Items.Count);
			Assert.Null(page.NextCursor);
		}

		[Fact]
		public async Task AnEmptySource_IsOneEmptyPage()
		{
			await using var context = Database.CreateContext();
			var page = await Shaper().ApplyCursorPagedAsync(context.Products.Where(p => p.Id < 0), new QueryRequest());
			Assert.Empty(page.Items);
			Assert.Null(page.NextCursor);
		}

		[Fact]
		public async Task NoPage_UsesTheDefaultSize()
		{
			await using var context = Database.CreateContext();
			var page = await Shaper(configure: o => o.DefaultPageSize = 2).ApplyCursorPagedAsync(context.Products, new QueryRequest());
			Assert.Equal(2, page.PageSize);
			Assert.Equal([1, 2], page.Items.Select(p => p.Id));
		}

		[Fact]
		public async Task AnEmptyAfter_IsTheFirstPage()
		{
			await using var context = Database.CreateContext();
			var page = await Shaper().ApplyCursorPagedAsync(context.Products, WithPage(new QueryRequest(), 2, ""));
			Assert.Equal([1, 2], page.Items.Select(p => p.Id));
		}

		[Fact]
		public async Task TheSourcesOwnOrder_IsReplaced()
		{
			await using var context = Database.CreateContext();
			var page = await Shaper().ApplyCursorPagedAsync(context.Products.OrderByDescending(p => p.Name), WithPage(new QueryRequest(), 2, null));
			Assert.Equal([1, 2], page.Items.Select(p => p.Id));
		}

		[Fact]
		public async Task MappedRows_KeepTheirCursor_WithTheOrderFieldOutsideTheMap()
		{
			var shaper = Shaper();
			var request = Ordered(new OrderParameters(nameof(Product.CreatedAt), OrderDirection.Descending));
			var names = new List<string>();
			string? after = null;
			do
			{
				await using var context = Database.CreateContext();
				var page = await shaper.ApplyCursorPagedAsync<Product, ProductName>(context.Products, WithPage(request, 1, after));
				names.AddRange(page.Items.Select(p => p.Name));
				after = page.NextCursor;
			}
			while (after is not null);
			Assert.Equal(["Rake", "Wrench", "Shovel", "Hammer"], names);
		}

		[Fact]
		public void MappedRows_InMemory()
		{
			var page = Shaper(withDefault: true).ApplyCursorPaged<Product, ProductName>(SeedData.Products().AsQueryable(), WithPage(new QueryRequest(), 2, null));
			Assert.Equal(["Hammer", "Shovel"], page.Items.Select(p => p.Name));
			Assert.NotNull(page.NextCursor);
		}

		[Fact]
		public async Task FiltersMayChangeBetweenPages()
		{
			var shaper = Shaper();
			await using var context = Database.CreateContext();
			var first = await shaper.ApplyCursorPagedAsync(context.Products, WithPage(new QueryRequest(), 1, null));
			var filtered = new QueryRequest { Filters = [new ConditionNode { Field = nameof(Product.IsActive), Condition = FilterCondition.Equals, Value = false }] };
			var next = await shaper.ApplyCursorPagedAsync(context.Products, WithPage(filtered, 5, first.NextCursor));
			Assert.Equal([3], next.Items.Select(p => p.Id));
		}

		// ---- the order key

		[Fact]
		public void ThePrimaryKey_EndsTheOrder()
		{
			using var context = Database.CreateContext();
			var query = Shaper().ApplyForCursor(context.Products, Ordered(new OrderParameters(nameof(Product.Grade))), [new(nameof(Product.Id))]);
			var sql = query.Rows.ToQueryString();
			var orderBy = sql[sql.LastIndexOf("ORDER BY", StringComparison.Ordinal)..];
			Assert.Matches(@"ORDER BY ""p""\.""Grade"", ""p""\.""Id""", orderBy);
		}

		[Fact]
		public async Task AnOrderOnThePrimaryKey_IsntRepeated()
		{
			using var context = Database.CreateContext();
			var query = Shaper().ApplyForCursor(context.Products, Ordered(new OrderParameters(nameof(Product.Id), OrderDirection.Descending)), [new(nameof(Product.Id))]);
			var sql = query.Rows.ToQueryString();
			Assert.Single(System.Text.RegularExpressions.Regex.Matches(sql[sql.LastIndexOf("ORDER BY", StringComparison.Ordinal)..], "Id"));
			Assert.Equal([4, 3, 2, 1], await WalkAsync(Shaper(), Ordered(new OrderParameters(nameof(Product.Id), OrderDirection.Descending)), 1));
		}

		[Fact]
		public void TheDefaultOrder_EndsTheOrder_WithoutAPrimaryKey()
		{
			var rows = SeedData.Products().AsQueryable();
			var ids = Walk(Shaper(withDefault: true), rows, Ordered(new OrderParameters(nameof(Product.Grade))), 1);
			Assert.Equal([1, 4, 2, 3], ids);
		}

		[Fact]
		public void NoDefaultOrderAndNoKey_IsAServerError()
		{
			var ex = Assert.Throws<InvalidOperationException>(() => Shaper().ApplyCursorPaged(SeedData.Products().AsQueryable(), new QueryRequest()));
			Assert.Contains("ConfigureDefaultOrder<Product>", ex.Message);
		}

		[Fact]
		public void TheCursorsValues_AreParameters()
		{
			var shaper = Shaper(withDefault: true);
			using var context = Database.CreateContext();
			var first = shaper.ApplyCursorPaged(context.Products.AsNoTracking(), WithPage(Ordered(new OrderParameters(nameof(Product.Name))), 1, null));
			var query = shaper.ApplyForCursor(context.Products, WithPage(Ordered(new OrderParameters(nameof(Product.Name))), 1, first.NextCursor));
			var sql = query.Rows.ToQueryString();
			var statement = sql[sql.IndexOf("SELECT", StringComparison.Ordinal)..];
			Assert.Contains(".param set @__Value_0 'Hammer'", sql);
			Assert.DoesNotContain("'Hammer'", statement);
		}

		// ---- errors

		[Fact]
		public void AnIndex_IsRejected()
		{
			using var context = Database.CreateContext();
			var ex = Rejected(() => Shaper(withDefault: true).ApplyForCursor(context.Products, new QueryRequest { Page = new PageRequest(Index: 2, Size: 2) }));
			Assert.Equal("page.index", ex.Path);
			Assert.Contains("'nextCursor'", ex.Detail);
		}

		[Fact]
		public void AnOversizedPage_IsRejected()
		{
			using var context = Database.CreateContext();
			var ex = Rejected(() => Shaper(withDefault: true, configure: o => o.MaxPageSize = o.DefaultPageSize = 5).ApplyForCursor(context.Products, WithPage(new QueryRequest(), 6, null)));
			Assert.Equal("page.size", ex.Path);
		}

		[Theory]
		[InlineData("not a cursor!")]
		[InlineData("e30")]
		[InlineData("bm90IGpzb24")]
		public void AnInvalidCursor_IsRejected(string after)
		{
			using var context = Database.CreateContext();
			var ex = Rejected(() => Shaper(withDefault: true).ApplyForCursor(context.Products, WithPage(new QueryRequest(), 2, after)));
			Assert.Equal("page.after", ex.Path);
			Assert.StartsWith("This isn't a cursor this endpoint returned.", ex.Detail);
		}

		[Fact]
		public void ACursorWithTheWrongValues_IsRejected()
		{
			var shaper = Shaper(withDefault: true);
			using var context = Database.CreateContext();
			var first = shaper.ApplyCursorPaged(context.Products, WithPage(new QueryRequest(), 1, null));
			var json = JsonDocument.Parse(Base64Url.DecodeFromChars(first.NextCursor!)).RootElement;
			var fingerprint = json.GetProperty("o").GetString();

			foreach (var keys in new[] { "[]", "[1, 2]", "[\"one\"]", "[null]" })
			{
				var tampered = Base64Url.EncodeToString(Encoding.UTF8.GetBytes($$"""{"o":"{{fingerprint}}","k":{{keys}}}"""));
				var ex = Rejected(() => shaper.ApplyForCursor(context.Products, WithPage(new QueryRequest(), 1, tampered)));
				Assert.Equal("page.after", ex.Path);
			}
		}

		[Fact]
		public void ACursorForAnotherOrder_IsRejected()
		{
			var shaper = Shaper(withDefault: true);
			using var context = Database.CreateContext();
			var first = shaper.ApplyCursorPaged(context.Products, WithPage(Ordered(new OrderParameters(nameof(Product.Name))), 1, null));
			var ex = Rejected(() => shaper.ApplyForCursor(context.Products, WithPage(Ordered(new OrderParameters(nameof(Product.Name), OrderDirection.Descending)), 1, first.NextCursor)));
			Assert.Equal("page.after", ex.Path);
			Assert.StartsWith("The cursor was made for a different order.", ex.Detail);
		}

		[Fact]
		public void ACursorUnderAnotherNullsPosition_IsRejected()
		{
			using var context = Database.CreateContext();
			var request = Ordered(new OrderParameters(nameof(Product.Description)));
			var first = Shaper(NullsPosition.Last, withDefault: true).ApplyCursorPaged(context.Products, WithPage(request, 1, null));
			var ex = Rejected(() => Shaper(NullsPosition.First, withDefault: true).ApplyForCursor(context.Products, WithPage(request, 1, first.NextCursor)));
			Assert.StartsWith("The cursor was made for a different order.", ex.Detail);
		}

		[Fact]
		public void AnInvalidOrder_IsReportedAtItsField()
		{
			using var context = Database.CreateContext();
			var ex = Rejected(() => Shaper(withDefault: true).ApplyForCursor(context.Products, Ordered(new OrderParameters("Nope"))));
			Assert.Equal("order[0].field", ex.Path);
		}

		[Fact]
		public void AfterOnAnEndpointThatPagesByNumber_IsRejected()
		{
			using var context = Database.CreateContext();
			var ex = Rejected(() => Shaper(withDefault: true).ApplyPaged(context.Products, WithPage(new QueryRequest(), 2, "abc")));
			Assert.Equal("page.after", ex.Path);
			Assert.Contains("pages by number", ex.Detail);
		}

		[Fact]
		public void AnEmptyAfter_IsAcceptedWhenPagingByNumber()
		{
			using var context = Database.CreateContext();
			var page = Shaper(withDefault: true).ApplyPaged(context.Products, WithPage(new QueryRequest(), 2, ""));
			Assert.Equal(2, page.Count);
		}

		[Fact]
		public void AfterBindsFromJson()
		{
			var request = JsonSerializer.Deserialize<QueryRequest>("""{ "page": { "size": 10, "after": "abc" } }""", Web)!;
			Assert.Equal(10, request.Page!.Size);
			Assert.Equal("abc", request.Page.After);
		}

		[Fact]
		public void ThePageSerializesWithItsCursor()
		{
			var json = JsonSerializer.Serialize(new CursorPage<int>([1, 2], "next", 2), Web);
			Assert.Equal("""{"items":[1,2],"nextCursor":"next","hasMore":true,"pageSize":2}""", json);
		}
	}
}
