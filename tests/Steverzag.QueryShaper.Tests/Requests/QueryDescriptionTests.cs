using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;
using Steverzag.QueryShaper.Tests.Mapping;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary><see cref="IQueryShaper.DescribeFields{T}(string?, int)"/> and <see cref="IQueryShaper.DescribeColumns{TIn, TOut}"/>: what a shaper accepts (decisions 058, 059).</summary>
	public class QueryDescriptionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly SelectorPolicy Vendor = SelectorPolicy.All.Hide<Product>(p => p.Quantity);

		private static IServiceProvider Provider(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>(configure).BuildServiceProvider();

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> Provider(configure).GetRequiredService<IQueryShaper>();

		private static FieldDescription Field(IReadOnlyList<FieldDescription> fields, string name)
			=> Assert.Single(fields, f => f.Name == name);

		private static IEnumerable<FieldDescription> Flatten(IEnumerable<FieldDescription> fields)
			=> fields.SelectMany(f => Flatten(f.Fields).Prepend(f));

		[Fact]
		public void Root_ListsEachMember_WithItsSelectorTypeConditionsAndOrder()
		{
			var description = Shaper().DescribeFields<Product>();

			Assert.Equal(typeof(Product), description.Root);
			Assert.Equal("", description.From);
			Assert.Null(description.ChainType);
			Assert.Empty(description.Conditions);
			Assert.False(description.Sortable);

			var name = Field(description.Fields, "Name");
			Assert.Equal("Name", name.Selector);
			Assert.Equal(typeof(string), name.ChainType);
			Assert.True(name.Sortable);
			Assert.Contains(FilterCondition.StartsWith, name.Conditions);

			var category = Field(description.Fields, "Category");
			Assert.False(category.Sortable);
			Assert.Equal("Category.Name", Field(category.Fields, "Name").Selector);
			Assert.DoesNotContain(description.Fields, f => f.Name == "Item");
		}

		[Fact]
		public void Describing_ThrowsNoExceptions_OnTheNormalPath()
		{
			var shaper = Shaper();
			shaper.DescribeFields<Product>(depth: 3);

			var thread = Environment.CurrentManagedThreadId;
			var thrown = new List<string>();
			void Count(object? sender, System.Runtime.ExceptionServices.FirstChanceExceptionEventArgs e)
			{
				if (Environment.CurrentManagedThreadId == thread)
					thrown.Add(e.Exception.Message);
			}

			AppDomain.CurrentDomain.FirstChanceException += Count;
			try
			{
				shaper.DescribeFields<Product>(depth: 3);
				shaper.Complete<Product>("Category.");
				shaper.Complete<Product>("Price|");
			}
			finally
			{
				AppDomain.CurrentDomain.FirstChanceException -= Count;
			}

			Assert.Empty(thrown);
		}

		[Fact]
		public void EachField_ListsTheOperatorsACondition_CanUseAfterIt()
		{
			var fields = Shaper().DescribeFields<Product>().Fields;

			Assert.Equal(["+", "-", "*", "/", "%", "==", "!=", "<", ">", "<=", ">="], Field(fields, "Price").Operators.Select(o => o.Text));
			Assert.Equal(["==", "!=", "&&", "||"], Field(fields, "IsActive").Operators.Select(o => o.Text));
			Assert.Equal(["==", "!="], Field(fields, "IsFeatured").Operators.Select(o => o.Text));
			Assert.Equal(["==", "!="], Field(fields, "Name").Operators.Select(o => o.Text));
			Assert.Equal(["==", "!=", "<", ">", "<=", ">="], Field(fields, "Status").Operators.Select(o => o.Text));
			Assert.Empty(Field(fields, "Reviews").Operators);
		}

		[Fact]
		public void FromASelector_TheDescriptionListsTheOperatorsAfterIt()
		{
			Assert.Empty(Shaper().DescribeFields<Product>().Operators);
			Assert.Contains(Shaper().DescribeFields<Product>("Reviews|Count()").Operators, o => o.Text == ">=");
		}

		[Fact]
		public void AFieldUnderACollection_IsACollection_WithTheAggregatesAsFunctions()
		{
			var reviews = Field(Shaper().DescribeFields<Product>().Fields, "Reviews");
			Assert.True(reviews.IsCollection);
			Assert.Equal(typeof(Review), reviews.ElementType);
			Assert.Contains(reviews.Functions, f => f.Function.Name == "Count");

			var stars = Field(reviews.Fields, "Stars");
			Assert.Equal("Reviews.Stars", stars.Selector);
			Assert.Equal(typeof(int), stars.MemberType);
			Assert.Equal(typeof(IEnumerable<int>), stars.ChainType);
			Assert.False(stars.Sortable);
			Assert.Contains(FilterCondition.ContainsAny, stars.Conditions);
			Assert.DoesNotContain(FilterCondition.GreaterThan, stars.Conditions);
			var sum = Assert.Single(stars.Functions, f => f.Function.Name == "Sum" && f.Parameters.Count == 0);
			Assert.Equal(typeof(int), sum.ResultType);
		}

		[Fact]
		public void Depth_CutsTheTree_AndMarksWhatIsLeft()
		{
			var category = Field(Shaper().DescribeFields<Product>(depth: 1).Fields, "Category");

			Assert.Empty(category.Fields);
			Assert.True(category.HasMore);
			Assert.False(Field(Shaper().DescribeFields<Product>(depth: 1).Fields, "Quantity").HasMore);
		}

		[Fact]
		public void ATypeAlreadyOnTheWayDown_IsntExpanded_AndHasMore()
		{
			var category = Field(Shaper().DescribeFields<Product>(depth: 4).Fields, "Category");
			var parent = Field(category.Fields, "Parent");

			Assert.Equal("Category.Parent", parent.Selector);
			Assert.Empty(parent.Fields);
			Assert.True(parent.HasMore);
			Assert.False(category.HasMore);
		}

		[Fact]
		public void From_DescribesBelowAMember()
		{
			var description = Shaper().DescribeFields<Product>("Category.Parent");

			Assert.Equal(typeof(Category), description.ChainType);
			Assert.Equal("Category.Parent.Name", Field(description.Fields, "Name").Selector);
			Assert.Contains(FilterCondition.IsEmpty, description.Conditions);
		}

		[Fact]
		public void From_DescribesAfterAFunction()
		{
			var description = Shaper().DescribeFields<Product>("Reviews|First()");

			Assert.Equal(typeof(Review), description.ChainType);
			var stars = Field(description.Fields, "Stars");
			Assert.Equal("Reviews|First()|Stars", stars.Selector);
			Assert.Equal(typeof(int?), stars.ChainType);
			Assert.Contains(FilterCondition.IsEmpty, stars.Conditions);
			Assert.True(stars.Sortable);
		}

		[Fact]
		public void From_AnAggregate_DescribesItsResult()
		{
			var description = Shaper().DescribeFields<Product>("Reviews.Stars|Sum()");

			Assert.Equal(typeof(int), description.ChainType);
			Assert.True(description.Sortable);
			Assert.Contains(FilterCondition.GreaterThan, description.Conditions);
			Assert.Contains(description.Functions, f => f.Function.Name == "Round");
		}

		[Fact]
		public void From_ThatDoesntParse_IsARequestError()
		{
			var ex = Assert.Throws<QueryRequestException>(() => Shaper().DescribeFields<Product>("Nope"));

			Assert.Equal("from", ex.Path);
			Assert.IsType<SelectorParseException>(ex.InnerException);
		}

		[Fact]
		public void From_AHiddenMember_ReadsAsNotFound()
		{
			var shaper = Provider().GetRequiredService<IQueryShaperFactory>().Create(Vendor);

			var hidden = Assert.Throws<QueryRequestException>(() => shaper.DescribeFields<Product>("Quantity"));
			var missing = Assert.Throws<QueryRequestException>(() => shaper.DescribeFields<Product>("Nope"));

			Assert.Equal("from", hidden.Path);
			Assert.Equal(missing.Detail.Replace("Nope", "Quantity"), hidden.Detail);
		}

		[Fact]
		public void FactoryShapers_DescribeUnderTheirOwnFilter_InParallel()
		{
			var factory = Provider(o => o.SelectorPolicy = SqlitePresets.Default.Policy).GetRequiredService<IQueryShaperFactory>();
			var admin = factory.Create(SelectorPolicy.All);
			var vendor = factory.Create(Vendor);

			var results = new (bool Admin, bool Vendor, bool Ticks)[50];
			Parallel.For(0, results.Length, i =>
			{
				var a = admin.DescribeFields<Product>();
				var v = vendor.DescribeFields<Product>();
				results[i] = (
					a.Fields.Any(f => f.Name == "Quantity"),
					v.Fields.Any(f => f.Name == "Quantity"),
					Flatten(v.Fields).Any(f => f.Selector == "CreatedAt.Ticks"));
			});

			Assert.All(results, r => Assert.Equal((true, false, false), r));
		}

		[Fact]
		public void Limits_AndSearchable_ComeFromTheOptions()
		{
			var shaper = Shaper(o => { o.MaxFilters = 7; o.MaxOrders = 3; o.MaxListValues = 9; o.MaxSearchLength = 20; o.MaxPageSize = 40; o.DefaultPageSize = 5; o.MaxGroupKeys = 2; o.MaxColumns = 4; });

			var product = shaper.DescribeFields<Product>(depth: 1);

			Assert.Equal(new QueryLimits(7, 3, 9, 20, 40, 5, 2, 4), product.Limits);
			Assert.True(product.Searchable);
			Assert.False(shaper.DescribeFields<Category>(depth: 1).Searchable);
		}

		[Fact]
		public void Sortable_FollowsUnsortableTypes()
		{
			var fields = Shaper(o => o.QueryPreset = new() { UnsortableTypes = new HashSet<Type> { typeof(decimal) } }).DescribeFields<Product>(depth: 1).Fields;

			Assert.False(Field(fields, "Price").Sortable);
			Assert.True(Field(fields, "Score").Sortable);
		}

		[Fact]
		public void Groupable_IsOneValuePerRow_WhateverUnsortableTypes()
		{
			var shaper = Shaper(o => o.QueryPreset = new() { UnsortableTypes = new HashSet<Type> { typeof(decimal) } });
			var fields = shaper.DescribeFields<Product>().Fields;

			var price = Field(fields, "Price");
			Assert.False(price.Sortable);
			Assert.True(price.Groupable);
			Assert.True(Field(fields, "Name").Groupable);
			Assert.False(Field(fields, "Category").Groupable);
			Assert.True(Field(Field(fields, "Category").Fields, "Name").Groupable);
			Assert.False(Field(fields, "Reviews").Groupable);
			Assert.False(Field(Field(fields, "Reviews").Fields, "Stars").Groupable);

			Assert.False(shaper.DescribeFields<Product>().Groupable);
			Assert.True(shaper.DescribeFields<Product>("Reviews.Stars|Sum()").Groupable);
			Assert.False(shaper.DescribeFields<Product>("Reviews|First()").Groupable);
		}

		[Fact]
		public void Conditions_LeaveOutUnsupportedConditions()
		{
			var shaper = Shaper(o => o.QueryPreset = new() { UnsupportedConditions = new HashSet<UnsupportedCondition> { new(typeof(decimal), FilterCondition.GreaterThan) } });

			var price = Field(shaper.DescribeFields<Product>(depth: 1).Fields, "Price");
			Assert.DoesNotContain(FilterCondition.GreaterThan, price.Conditions);
			Assert.Contains(FilterCondition.GreaterThanOrEqual, price.Conditions);
			Assert.Contains(FilterCondition.GreaterThan, Field(shaper.DescribeFields<Product>(depth: 1).Fields, "Score").Conditions);
			Assert.DoesNotContain(FilterCondition.GreaterThan, shaper.DescribeFields<Product>("Price|Round()").Conditions);
		}

		[Fact]
		public void DepthZero_DescribesTheFieldAlone()
		{
			var shaper = Shaper();

			var category = shaper.DescribeFields<Product>("Category", depth: 0);
			Assert.Equal((typeof(Category), "Category"), (category.ChainType, category.From));
			Assert.Empty(category.Fields);

			var price = shaper.DescribeFields<Product>("Price|Round()", depth: 0);
			Assert.Equal(shaper.DescribeFields<Product>("Price|Round()", depth: 1).Conditions, price.Conditions);
			Assert.True(price.Sortable);
			Assert.NotEmpty(price.Functions);
			Assert.Empty(price.Fields);
		}

		[Theory]
		[InlineData(null, 0)]
		[InlineData("", 0)]
		[InlineData("Category", -1)]
		[InlineData(null, -1)]
		[InlineData("Category", 6)]
		[InlineData(null, 6)]
		public void ABadDepth_IsA400AtDepth(string? from, int depth)
		{
			var exception = Assert.Throws<QueryRequestException>(() => Shaper().DescribeFields<Product>(from, depth));
			Assert.Equal("depth", exception.Path);
		}

		[Fact]
		public void TheDepthCap_IsConfigurable_AndInTheLimits()
		{
			Assert.Equal(5, Shaper().DescribeFields<Product>(depth: 5).Limits.MaxDescribeDepth);

			var shaper = Shaper(o => o.MaxDescribeDepth = 2);
			Assert.Equal(2, shaper.DescribeFields<Product>(depth: 2).Limits.MaxDescribeDepth);
			Assert.Equal("The depth must be from 0 to 2, not 3.", Assert.Throws<QueryRequestException>(() => shaper.DescribeFields<Product>(depth: 3)).Detail);
			Assert.Throws<InvalidOperationException>(() => Shaper(o => o.MaxDescribeDepth = 0));
		}

		[Fact]
		public void TheLimits_AreReadable_WithoutDescribing()
		{
			var shaper = Shaper(o => { o.MaxRowSetColumns = 12; o.MaxRowSetRows = 500; });

			Assert.Equal(shaper.DescribeFields<Product>().Limits, shaper.Limits);
			Assert.Equal(12, shaper.Limits.MaxRowSetColumns);
			Assert.Equal(500, shaper.Limits.MaxRowSetRows);
			Assert.Throws<NotSupportedException>(() => ((IQueryShaper)new HandWrittenShaper()).Limits);
		}

		[Fact]
		public void AHandWrittenShaper_DoesntDescribe()
		{
			Assert.Throws<NotSupportedException>(() => ((IQueryShaper)new HandWrittenShaper()).DescribeFields<Product>());
		}

		// Every listed field parses under the shaper's filter with its ChainType, and orders on SQLite exactly when it says so.
		[Fact]
		public void EveryListedField_AgreesWithTheShaper_OnSqlite()
		{
			using var context = Database.CreateContext();
			var preset = SqlitePresets.Default.MappedOnly(context.Model);
			var shaper = Provider(o =>
			{
				o.QueryPreset = preset;
			}).GetRequiredService<IQueryShaperFactory>().Create(Vendor);
			var effective = preset.Policy.Only(c => Vendor.Allows(c));

			var fields = Flatten(shaper.DescribeFields<Product>(depth: 3).Fields).ToList();

			Assert.True(fields.Count > 40);
			Assert.DoesNotContain(fields, f => f.Selector == "Quantity");

			var disagreements = new List<string>();
			foreach (var field in fields)
			{
				var parsed = effective.Parse<Product>(field.Selector);
				Assert.Equal(field.ChainType, parsed.Type ?? SelectorExpressions.CreateMemberAccess(System.Linq.Expressions.Expression.Parameter(typeof(Product)), parsed).Type);

				bool ordered;
				try
				{
					_ = shaper.Order(context.Products, [new OrderParameters(field.Selector)]).Take(2).ToList();
					ordered = true;
				}
				catch (Exception ex) when (ex is QueryRequestException or InvalidOperationException)
				{
					ordered = false;
				}

				if (field.Sortable != ordered)
					disagreements.Add(field.Selector);

				bool grouped;
				try
				{
					_ = shaper.QueryTable(context.Products, new TableRequest { GroupBy = [field.Selector], Columns = ["Count()"] }).Rows.Take(2).ToList();
					grouped = true;
				}
				catch (Exception ex) when (ex is QueryRequestException or InvalidOperationException)
				{
					grouped = false;
				}

				if (field.Groupable != grouped)
					disagreements.Add($"groupBy {field.Selector}");
			}

			Assert.Empty(disagreements);
		}

		// ---- DescribeColumns<TIn, TOut> (decision 059)

		private static IServiceProvider MapProvider(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductSummaryConfiguration>(configure).BuildServiceProvider();

		private static ColumnDescription Column(ColumnsDescription description, string name)
			=> Assert.Single(description.Columns, c => c.Name == name);

		[Fact]
		public void Map_ListsEachColumn_WithItsSelectorConditionsAndOrder()
		{
			var description = MapProvider().GetRequiredService<IQueryShaper>().DescribeColumns<Product, ProductSummary>();

			Assert.Equal(typeof(Product), description.SourceType);
			Assert.Equal(typeof(ProductSummary), description.DestinationType);
			Assert.Equal(description.Map.Members.Select(m => m.Name), description.Columns.Select(c => c.Name));
			Assert.True(description.Searchable);

			var reviews = Column(description, "ReviewCount");
			Assert.Equal("Reviews|Count()", reviews.Selector);
			Assert.True(reviews.Queryable);
			Assert.True(reviews.Sortable);
			Assert.Contains(FilterCondition.GreaterThan, reviews.Conditions);
			Assert.True(Column(description, "CategoryName").Queryable);
		}

		[Fact]
		public void Map_AColumnBehindAHiddenMember_IsListed_ButNotQueryable()
		{
			var hideCategoryName = Vendor.Hide<Category>(c => c.Name);
			var description = MapProvider().GetRequiredService<IQueryShaperFactory>().Create(hideCategoryName).DescribeColumns<Product, ProductSummary>();

			foreach (var name in new[] { "Quantity", "CategoryName" })
			{
				var column = Column(description, name);
				Assert.False(column.Queryable);
				Assert.False(column.Sortable);
				Assert.Empty(column.Conditions);
				Assert.NotEmpty(column.Member.Conditions);
			}

			Assert.True(Column(description, "Name").Queryable);
		}

		[Fact]
		public void Map_Sortable_FollowsUnsortableTypes()
		{
			var description = MapProvider(o => o.QueryPreset = new() { UnsortableTypes = new HashSet<Type> { typeof(double) } }).GetRequiredService<IQueryShaper>().DescribeColumns<Product, ProductSummary>();

			var average = Column(description, "AverageStars");
			Assert.True(average.Queryable);
			Assert.False(average.Sortable);
		}

		[Fact]
		public void Map_Conditions_LeaveOutUnsupportedConditions()
		{
			var description = MapProvider(o => o.QueryPreset = new() { UnsupportedConditions = new HashSet<UnsupportedCondition> { new(typeof(double), FilterCondition.GreaterThan) } })
				.GetRequiredService<IQueryShaper>().DescribeColumns<Product, ProductSummary>();

			var average = Column(description, "AverageStars");
			Assert.DoesNotContain(FilterCondition.GreaterThan, average.Conditions);
			Assert.Contains(FilterCondition.LessThan, average.Conditions);
			Assert.Contains(FilterCondition.GreaterThan, average.Member.Conditions);
		}

		[Fact]
		public void Map_Unregistered_Throws()
		{
			Assert.Throws<InvalidOperationException>(() => MapProvider().GetRequiredService<IQueryShaper>().DescribeColumns<Product, ProductLabel>());
		}

		[Fact]
		public void Map_AHandWrittenShaper_DoesntDescribe()
		{
			Assert.Throws<NotSupportedException>(() => ((IQueryShaper)new HandWrittenShaper()).DescribeColumns<Product, ProductSummary>());
		}

		[Fact]
		public void EveryColumn_AgreesWithTheShaper_OnSqlite()
		{
			using var context = Database.CreateContext();
			var shaper = MapProvider(o =>
			{
				o.QueryPreset = SqlitePresets.Default.MappedOnly(context.Model);
			}).GetRequiredService<IQueryShaperFactory>().Create(Vendor);

			var description = shaper.DescribeColumns<Product, ProductSummary>();

			Assert.Contains(description.Columns, c => !c.Queryable);
			Assert.All(description.Columns, column =>
			{
				Exception? failure = null;
				try
				{
					_ = shaper.Order(context.Products, [new OrderParameters(column.Selector)]).Take(2).ToList();
				}
				catch (QueryRequestException ex)
				{
					failure = ex;
				}

				Assert.Equal(column.Sortable, failure is null);
				if (!column.Queryable)
					Assert.IsType<SelectorParseException>(failure!.InnerException);
			});
		}

		private sealed class HandWrittenShaper : IQueryShaper
		{
			public IQueryable<T> Search<T>(IQueryable<T> source, string? search) => source;
			public IQueryable<T> Filter<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters) => source;
			public IQueryable<T> Order<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order) => source;
			public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source) => throw new NotImplementedException();
			public IQueryable<T> Query<T>(IQueryable<T> source, QueryRequest request) => source;
			public IQueryable<TOut> Query<TIn, TOut>(IQueryable<TIn> source, QueryRequest request) => throw new NotImplementedException();
		}
	}

	public class ProductSummaryConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.AddMap<Product, ProductSummary>(m => m
				.ForMember(d => d.CategoryName, "Category.Name")
				.ForMember(d => d.ReviewCount, "Reviews|" + SelectorDefaults.CountAggregateFunction + "()")
				.ForMember(d => d.AverageStars, "Reviews.Stars|" + SelectorDefaults.AvgAggregateFunction + "()"))
			.ConfigureSearch<Product>([nameof(Product.Name)]);
	}
}
