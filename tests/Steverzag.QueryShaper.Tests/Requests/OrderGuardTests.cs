using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary><see cref="QueryShaperOptions.UnsortableTypes"/>: an order on a type the database can't sort is a request error, not a failure when the query runs.</summary>
	public class OrderGuardTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(IEnumerable<Type>? unsortable = null)
			=> new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => { if (unsortable is not null) o.UnsortableTypes.UnionWith(unsortable); })
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();

		// SQLite sorts decimal since EF Core 10; the guard is checked with a set that names it anyway.
		private static readonly Type[] DecimalAndTimeSpan = [typeof(decimal), typeof(TimeSpan)];

		private static QueryRequest Bind(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		[Fact]
		public void TheDefault_IsEmpty_SoTheDatabaseFailsWhenTheQueryRuns()
		{
			Assert.Empty(new QueryShaperOptions().UnsortableTypes);
			using var context = Database.CreateContext();

			var query = Shaper().Query(context.Products, Bind("""{ "order": [ { "field": "Warranty" } ] }"""));

			Assert.Throws<NotSupportedException>(() => query.ToList());
		}

		[Theory]
		[InlineData("Price", "decimal")]
		[InlineData("Warranty", "TimeSpan")]
		[InlineData("Price|Round()", "decimal")]
		[InlineData("Greatest(Price, 1)", "decimal")]
		public void AnUnsortableType_IsReportedAtItsPath(string field, string type)
		{
			using var context = Database.CreateContext();
			var json = $$"""{ "order": [ { "field": "Name" }, { "field": {{JsonSerializer.Serialize(field)}} } ] }""";

			var ex = Assert.Throws<QueryRequestException>(() => Shaper(DecimalAndTimeSpan).Query(context.Products, Bind(json)));

			Assert.Equal("order[1].field", ex.Path);
			Assert.Equal($"'{field}' can't be ordered: the database can't sort {type} values.", ex.Detail);
		}

		[Theory]
		[InlineData("Tags", "it's a collection of string values. Order by one value per row, such as 'Tags|Count()'.")]
		[InlineData("Measurements", "it's a collection of int? values. Order by one value per row, such as 'Measurements|Count()'.")]
		[InlineData("Reviews", "it's a collection of Review values. Order by one value per row, such as 'Reviews|Count()'.")]
		[InlineData("Reviews.Stars", "it's a collection of int values. Order by one value per row, such as 'Reviews.Stars|Count()'.")]
		[InlineData("Category", "it's an object (Category). Order by one of its members.")]
		[InlineData("Reviews|First()", "it's an object (Review). Order by one of its members.")]
		public void ACollectionOrAnObject_IsReportedAtItsPath(string field, string reason)
		{
			using var context = Database.CreateContext();
			var json = $$"""{ "order": [ { "field": "Name" }, { "field": {{JsonSerializer.Serialize(field)}} } ] }""";

			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Query(context.Products, Bind(json)));

			Assert.Equal("order[1].field", ex.Path);
			Assert.Equal($"'{field}' can't be ordered: {reason}", ex.Detail);
		}

		[Theory]
		[InlineData("Tags|Count()")]
		[InlineData("Reviews|Count()")]
		[InlineData("Reviews.Stars|Max()")]
		[InlineData("Category.Name")]
		[InlineData("Reviews|First()|Stars")]
		public void OneValuePerRow_FromACollectionOrAnObject_Orders(string field)
		{
			using var context = Database.CreateContext();

			var ordered = Shaper().Order(context.Products, [new OrderParameters(field)]).ToList();

			Assert.NotEmpty(ordered);
		}

		[Fact]
		public void ATypedOrderOnACollection_IsCheckedToo()
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Order(context.Products, [new OrderParameters<Product>(nameof(Product.Tags))]));

			Assert.Equal("[0].field", ex.Path);
		}

		[Fact]
		public void ANullableValue_IsCheckedByItsUnderlyingType()
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => Shaper([typeof(int)]).Order(context.Products, [new OrderParameters(nameof(Product.NullableQuantity))]));

			Assert.Equal("[0].field", ex.Path);
		}

		[Fact]
		public void TypedOrders_AreCheckedToo()
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => Shaper(DecimalAndTimeSpan).Order(context.Products, [new OrderParameters<Product>(nameof(Product.Price))]));

			Assert.Equal("[0].field", ex.Path);
		}

		[Fact]
		public void SortableFields_RunAsBefore()
		{
			using var context = Database.CreateContext();
			const string json = """{ "order": [ { "field": "CreatedAt", "direction": "Descending" }, { "field": "Quantity" }, { "field": "Name" } ] }""";

			var guarded = Shaper(DecimalAndTimeSpan).Query(context.Products, Bind(json));
			var unguarded = Shaper().Query(context.Products, Bind(json));

			Assert.Equal(unguarded.ToQueryString(), guarded.ToQueryString());
			Assert.Equal(unguarded.Select(p => p.Id).ToList(), guarded.Select(p => p.Id).ToList());
		}

		[Fact]
		public void FiltersOnAnUnsortableType_AreNotAffected()
		{
			using var context = Database.CreateContext();

			var query = Shaper(DecimalAndTimeSpan).Query(context.Products, Bind("""{ "filters": [ { "field": "Price", "condition": "GreaterThan", "value": 1 } ] }"""));

			Assert.NotEmpty(query.ToList());
		}

		[Fact]
		public void ANullSet_FailsWhenTheShaperIsResolved()
		{
			var provider = new ServiceCollection()
				.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.UnsortableTypes = null!)
				.BuildServiceProvider();

			var ex = Assert.Throws<InvalidOperationException>(() => provider.GetRequiredService<IQueryShaper>());
			Assert.Contains(nameof(QueryShaperOptions.UnsortableTypes), ex.Message);
		}
	}
}
