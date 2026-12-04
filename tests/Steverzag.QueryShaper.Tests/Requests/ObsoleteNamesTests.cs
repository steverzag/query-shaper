#pragma warning disable CS0618 // These tests call the names decision 086 made obsolete, until they're removed before 1.0.
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Extensibility;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;
using Steverzag.QueryShaper.Tests.Mapping;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>The names decision 086 replaced still work, as forwarders to the new ones.</summary>
	public class ObsoleteNamesTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static IQueryShaper Shaper()
			=> new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static readonly QueryRequest Request = new()
		{
			Search = "e",
			Filters = [new ConditionNode { Field = nameof(Product.Quantity), Condition = FilterCondition.GreaterThan, Value = 10 }],
			Order = [new OrderParameters(nameof(Product.Id), OrderDirection.Descending)],
			Page = new PageRequest(1, 2),
		};

		private string Sql<T>(Func<IQueryable<Product>, IQueryable<T>> apply)
		{
			using var context = Database.CreateContext();
			return apply(context.Products).ToQueryString();
		}

		private int[] Ids(Func<IQueryable<Product>, IQueryable<Product>> apply)
		{
			using var context = Database.CreateContext();
			return [.. apply(context.Products).OrderBy(p => p.Id).Select(p => p.Id)];
		}

		[Fact]
		public void ShaperMembers_ForwardToTheNewNames()
		{
			var shaper = Shaper();

			Assert.Equal(Sql(q => shaper.Search(q, "e")), Sql(q => shaper.ApplySearch(q, "e")));
			Assert.Equal(Sql(q => shaper.Filter(q, Request.Filters)), Sql(q => shaper.ApplyFilters(q, Request.Filters)));
			Assert.Equal(Sql(q => shaper.Order(q, Request.Order)), Sql(q => shaper.ApplyOrder(q, Request.Order)));
			Assert.Equal(Sql(q => shaper.Query(q, Request)), Sql(q => shaper.Apply(q, Request)));
			Assert.Equal(Sql(q => shaper.Query<Product, ProductLabel>(q, Request)), Sql(q => shaper.Apply<Product, ProductLabel>(q, Request)));
			Assert.Equal(Sql(q => shaper.Pipeline().ForPaging(q, Request)), Sql(q => shaper.ApplyForPaging(q, Request)));
			Assert.Equal(Sql(q => shaper.Pipeline().ForCursor(q, Request, [new(nameof(Product.Id))]).Rows), Sql(q => shaper.ApplyForCursor(q, Request, [new(nameof(Product.Id))]).Rows));
			Assert.Equal(shaper.Pipeline().ResolvePage(null), shaper.ResolvePage(null));
			Assert.Equal(shaper.Complete<Product>("Category.").Members.Select(m => m.Name), shaper.Next<Product>("Category.").Members.Select(m => m.Name));
			Assert.Equal(shaper.Complete(typeof(Product), "").Members.Select(m => m.Name), shaper.Next(typeof(Product), "").Members.Select(m => m.Name));
		}

		[Fact]
		public async Task PagingExtensions_ForwardToTheNewNames()
		{
			var shaper = Shaper();
			using var context = Database.CreateContext();

			Assert.Equal(shaper.Page(context.Products, Request).Select(p => p.Id), shaper.ApplyPaged(context.Products, Request).Select(p => p.Id));
			Assert.Equal(shaper.Page<Product, ProductLabel>(context.Products, Request).Select(l => l.Name), shaper.ApplyPaged<Product, ProductLabel>(context.Products, Request).Select(l => l.Name));
			Assert.Equal((await shaper.PageAsync(context.Products, Request)).Select(p => p.Id), (await shaper.ApplyPagedAsync(context.Products, Request)).Select(p => p.Id));
			Assert.Equal((await shaper.PageAsync<Product, ProductLabel>(context.Products, Request)).Select(l => l.Name), (await shaper.ApplyPagedAsync<Product, ProductLabel>(context.Products, Request)).Select(l => l.Name));
			Assert.Equal((await shaper.CursorPageAsync(context.Products, Request)).Items.Select(p => p.Id), (await shaper.ApplyCursorPagedAsync(context.Products, Request)).Items.Select(p => p.Id));
			Assert.Equal((await shaper.CursorPageAsync<Product, ProductLabel>(context.Products, Request)).Items.Select(l => l.Name), (await shaper.ApplyCursorPagedAsync<Product, ProductLabel>(context.Products, Request)).Items.Select(l => l.Name));
		}

		[Fact]
		public void TrustedExtensions_ForwardToTheNewNames()
		{
			ConditionNode[] filters = [new ConditionNode { Field = nameof(Product.Quantity), Condition = FilterCondition.GreaterThan, Value = 10 }];
			OrderParameters[] order = [new(nameof(Product.Name))];
			PropertySelector name = nameof(Product.Name);

			Assert.Equal(Sql(q => q.Where(filters)), Sql(q => q.ApplyLogicsFilter(filters)));
			Assert.Equal(Sql(q => q.WhereSearch([nameof(Product.Name)], "e")), Sql(q => q.ApplyBaseFilter([nameof(Product.Name)], "e")));
			var rows = Array.Empty<Product>().AsQueryable();
			Assert.Equal(rows.WhereSearch([nameof(Product.Name)], "e", true, true).Expression.ToString(), rows.ApplyBaseFilter([nameof(Product.Name)], "e", true, true).Expression.ToString());
			Assert.Equal(Sql(q => q.OrderBy(order)), Sql(q => q.ApplyOrder(order)));
			Assert.Equal(Sql(q => q.OrderBy(name, OrderDirection.Descending)), Sql(q => q.ApplyOrder(name, OrderDirection.Descending)));
			Assert.Equal(Sql(q => q.SelectValues([nameof(Product.Name)])), Sql(q => q.ApplySelect([nameof(Product.Name)])));
			Assert.Equal(
				Sql(q => q.GroupBy([nameof(Product.CategoryId)]).Having([new ConditionNode { Field = "Count()", Condition = FilterCondition.GreaterThan, Value = 1 }]).SelectValues(["Key.GroupKey0", "Count()"])),
				Sql(q => q.ApplyGrouping([nameof(Product.CategoryId)]).ApplyHaving([new ConditionNode { Field = "Count()", Condition = FilterCondition.GreaterThan, Value = 1 }]).ApplySelect(["Key.GroupKey0", "Count()"])));

			var mapper = new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>().BuildServiceProvider().GetRequiredService<IMapper>();
			Assert.Equal(Sql(q => q.Map<Product, ProductLabel>(mapper)), Sql(q => q.ApplySelect<Product, ProductLabel>(mapper)));
		}

		[Fact]
		public void CombinedApplyFilters_AndsTheSearchWithTheFilters()
		{
			// search "en" → 2, 3, 4. And quantity > 10 → 3, 4.
			Assert.Equal([3, 4], Ids(q => q.ApplyFilters(
				[nameof(Product.Name), "Category.Name"], "en",
				[new ConditionNode { Field = nameof(Product.Quantity), Condition = FilterCondition.GreaterThan, Value = 10 }])));
			Assert.Equal([1, 4], Ids(q => q.ApplyFilters(
				null, "ignored",
				[new ConditionNode { Field = nameof(Product.Quantity), Condition = FilterCondition.GreaterThan, Value = 50 }])));
		}

		[Fact]
		public void HandWrittenShaper_WithOnlyTheOldMembers_SupportsTheNewNames()
		{
			IQueryShaper shaper = new OldShaper();
			var rows = new[] { new Product { Id = 1 }, new Product { Id = 2 }, new Product { Id = 3 } }.AsQueryable();

			Assert.Equal(["search", "filters", "order", "query"], OldShaper.Calls(() =>
			{
				shaper.Search(rows, "x");
				shaper.Filter(rows, []);
				shaper.Order(rows, []);
				shaper.Query(rows, new QueryRequest());
			}));
			Assert.Equal([1, 2], shaper.Page(rows, new QueryRequest { Page = new PageRequest(1, 2) }).Select(p => p.Id));
			Assert.IsNotType<OldShaper>(QueryShaperPipeline.For(shaper));
			var registered = Shaper();
			Assert.Same(registered, QueryShaperPipeline.For(registered));
		}

		private sealed class OldShaper : IQueryShaper
		{
			[ThreadStatic] private static List<string>? _calls;

			public static List<string> Calls(Action action)
			{
				_calls = [];
				action();
				return _calls;
			}

			public IQueryable<T> ApplySearch<T>(IQueryable<T> source, string? search) { _calls?.Add("search"); return source; }
			public IQueryable<T> ApplyFilters<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters) { _calls?.Add("filters"); return source; }
			public IQueryable<T> ApplyOrder<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order) { _calls?.Add("order"); return source; }
			public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source) => throw new NotImplementedException();
			public PageRequest ResolvePage(PageRequest? page) => page ?? new PageRequest(1, 10);
			public IQueryable<T> Apply<T>(IQueryable<T> source, QueryRequest request) { _calls?.Add("query"); return source; }
			public IQueryable<T> ApplyForPaging<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null) => source;
			public IQueryable<TOut> Apply<TIn, TOut>(IQueryable<TIn> source, QueryRequest request) => throw new NotImplementedException();
		}
	}
}
