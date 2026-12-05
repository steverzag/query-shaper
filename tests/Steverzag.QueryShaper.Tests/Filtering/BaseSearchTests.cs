using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	/// <summary>
	/// The base ("global") search: one search text matched with Contains against several fields, OR-ed together.
	/// </summary>
	public class BaseSearchTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// 1 Hammer | "Steel head"  | Tools  | Qty 100
		// 2 Shovel | null          | Garden | Qty 0
		// 3 Wrench | ""            | Tools  | Qty 50
		// 4 Rake   | "Garden rake" | Garden | Qty 200

		private int[] Ids(Func<IQueryable<Product>, IQueryable<Product>> apply)
		{
			using var context = Database.CreateContext();
			return apply(context.Products).OrderBy(p => p.Id).Select(p => p.Id).ToArray();
		}

		// ---- ad-hoc lookups: WhereSearch(lookups, value)

		[Fact]
		public void SingleLookup()
		{
			Assert.Equal([1, 4], Ids(q => q.WhereSearch([nameof(Product.Name)], "a")));
		}

		[Fact]
		public void SeveralLookups_AreOred()
		{
			// "en": Wrench (name), Garden (category of 2 and 4)
			Assert.Equal([2, 3, 4], Ids(q => q.WhereSearch([nameof(Product.Name), "Category.Name"], "en")));
		}

		[Fact]
		public void NullableLookup_NullRowsDoNotMatch()
		{
			Assert.Equal([1, 4], Ids(q => q.WhereSearch([nameof(Product.Description)], "e")));
		}

		// ---- lookups must be strings (decision 040): a non-string used to be searched through ToString(),
		// whose text depends on the provider ("20" matched Quantity 200)

		public static TheoryData<string, string> NonStringLookups => new()
		{
			{ nameof(Product.Quantity), "int" },
			{ nameof(Product.NullableQuantity), "int?" },
			{ nameof(Product.Price), "decimal" },
			{ nameof(Product.CreatedAt), "DateTime" },
			{ nameof(Product.DeletedAt), "DateTime?" },
			{ nameof(Product.ReleaseDate), "DateOnly" },
			{ nameof(Product.Code), "Guid" },
			{ nameof(Product.IsActive), "bool" },
			{ nameof(Product.Status), "ProductStatus" },
			{ nameof(Product.Grade), "char" },
			{ nameof(Product.Tags), "List<string>" },
			{ "Reviews.Stars", "IEnumerable<int>" },
			{ "Name|Length", "int" },
		};

		[Theory]
		[MemberData(nameof(NonStringLookups))]
		public void NonStringLookup_IsRejected_AdHoc(string lookup, string typeName)
		{
			using var context = Database.CreateContext();

			var exception = Assert.Throws<ArgumentException>(() => context.Products.WhereSearch([lookup], "20"));
			Assert.Equal("searchLookups", exception.ParamName);
			Assert.StartsWith($"Search lookups must be strings: '{lookup}' is {typeName} on Product.", exception.Message);
		}

		[Theory]
		[MemberData(nameof(NonStringLookups))]
		public void NonStringLookup_IsRejected_WhenConfigured(string lookup, string typeName)
		{
			var exception = Assert.Throws<ArgumentException>(() => new BaseSearchConfiguration().Configure<Product>([nameof(Product.Name), lookup]));
			Assert.StartsWith($"Search lookups must be strings: '{lookup}' is {typeName} on Product.", exception.Message);
		}

		private class QuantitySearchConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureSearch<Product>([nameof(Product.Quantity)]);
		}

		[Fact]
		public void NonStringLookup_IsRejected_ByAddQueryShaper()
		{
			// ConfigureSearch runs inside AddQueryShaper, so a bad lookup fails at startup
			var exception = Assert.Throws<ArgumentException>(() => new ServiceCollection().AddQueryShaper<QuantitySearchConfiguration>());
			Assert.StartsWith("Search lookups must be strings: 'Quantity' is int on Product.", exception.Message);
		}

		[Fact]
		public void SelectorProducingAString_IsAccepted()
		{
			// Description is null for 2: COALESCE turns it into "", which doesn't contain "e"
			const string lookup = "Description|Coalesce(\"\")";
			var configuration = new BaseSearchConfiguration().Configure<Product>([lookup]);

			Assert.Equal([1, 4], Ids(q => q.WhereSearch([lookup], "e")));
			Assert.Equal([1, 4], Ids(q => q.WhereSearch("e", configuration)));
		}

		[Fact]
		public void StringFunctionLookup_IsAccepted()
		{
			// Name lowered: "hammer", "shovel", "wrench", "rake"
			Assert.Equal([1], Ids(q => q.WhereSearch(["Name|ToLower()"], "ham")));
		}

		// ---- case: insensitive by default; caseSensitive: true opts out. The expression form compares as it's written.

		[Theory]
		[InlineData("hammer")]
		[InlineData("HAMMER")]
		[InlineData("hAmMeR")]
		[InlineData("Ham")]
		public void IgnoresCase_ByDefault(string value)
		{
			Assert.Equal([1], Ids(q => q.WhereSearch([nameof(Product.Name)], value)));
			Assert.Equal([1], Ids(q => q.Where(FilteringExtensions.CreateBaseSearchLambdaExpression<Product>([nameof(Product.Name)], value))));
		}

		[Fact]
		public void IgnoresCase_ByDefault_OnEveryLookup()
		{
			// "GARDEN": Rake's description, and the category of 2 and 4
			Assert.Equal([2, 4], Ids(q => q.WhereSearch([nameof(Product.Description), "Category.Name"], "GARDEN")));
		}

		[Fact]
		public void CaseSensitive_OptIn()
		{
			Assert.Empty(Ids(q => q.WhereSearch([nameof(Product.Name)], "hammer", caseSensitive: true)));
			Assert.Equal([1], Ids(q => q.WhereSearch([nameof(Product.Name)], "Ham", caseSensitive: true)));
			Assert.Empty(Ids(q => q.Where(FilteringExtensions.CreateBaseSearchLambdaExpression<Product>([nameof(Product.Name)], "hammer", caseSensitive: true))));
		}

		[Fact]
		public void Configured_IgnoresCase_ByDefault()
		{
			var configuration = new BaseSearchConfiguration().Configure<Product>([nameof(Product.Name), "Category.Name"]);

			Assert.Equal([2], Ids(q => q.WhereSearch("SHO", configuration)));
			Assert.Equal([1, 3], Ids(q => q.WhereSearch("tools", configuration)));
		}

		[Fact]
		public void Configured_CaseSensitive_OptIn()
		{
			var configuration = new BaseSearchConfiguration().Configure<Product>([nameof(Product.Name)], caseSensitive: true);

			Assert.Empty(Ids(q => q.WhereSearch("SHO", configuration)));
			Assert.Equal([2], Ids(q => q.WhereSearch("Sho", configuration)));
		}

		private class CaseSensitiveSearchConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureSearch<Product>([nameof(Product.Name)], caseSensitive: true)
				.ConfigureSearch<Category>([nameof(Category.Name)]);
		}

		[Fact]
		public void ConfigureSearch_IgnoresCase_ByDefault_AndTakesTheOptIn()
		{
			var configuration = new ServiceCollection().AddQueryShaper<CaseSensitiveSearchConfiguration>()
				.BuildServiceProvider().GetRequiredService<IBaseSearchConfiguration>();
			using var context = Database.CreateContext();

			Assert.Empty(Ids(q => q.WhereSearch("hammer", configuration)));
			Assert.Equal([2], context.Categories.WhereSearch("GARDEN", configuration).Select(c => c.Id).ToArray());
		}

		[Fact]
		public void Configured_FromACustomPredicate_ComparesAsWritten()
		{
			var configuration = new BaseSearchConfiguration().Configure<Product>((p, search) => p.Name.Contains(search));

			Assert.Empty(Ids(q => q.WhereSearch("hammer", configuration)));
		}

		// SQLite's lower() folds ASCII letters only. A row still matches the text as it's written, so a non-ASCII search
		// finds what it found before; only its case-insensitive match is ASCII-only on SQLite.
		private const string NonAsciiLookup = "Concat(\"Ángel \", Name)";

		[Fact]
		public void NonAscii_StillMatchesAsWritten_OnSqlite()
		{
			Assert.Equal([1, 2, 3, 4], Ids(q => q.WhereSearch([NonAsciiLookup], "Ángel")));
			Assert.Equal([1], Ids(q => q.WhereSearch([NonAsciiLookup], "Ángel Hammer")));
			Assert.Equal([1], Ids(q => q.WhereSearch([NonAsciiLookup], "HAMMER")));
		}

		[Fact]
		public void NonAscii_CaseIsNotFolded_OnSqlite()
		{
			// The value is lowered in .NET ("ángel hammer"), the column by SQLite ("Ángel hammer").
			Assert.Empty(Ids(q => q.WhereSearch([NonAsciiLookup], "ángel")));
			Assert.Empty(Ids(q => q.WhereSearch([NonAsciiLookup], "Ángel HAMMER")));
		}

		[Fact]
		public void NonAscii_CaseIsFolded_InMemory()
		{
			var products = new[] { new Product { Id = 1, Name = "Ángel" }, new Product { Id = 2, Name = "Angel" } }.AsQueryable();

			Assert.Equal([1], products.WhereSearch([nameof(Product.Name)], "ÁNGEL").Select(p => p.Id).ToArray());
			Assert.Equal([1], products.WhereSearch([nameof(Product.Name)], "ángel").Select(p => p.Id).ToArray());
		}

		[Theory]
		[InlineData(false, false)]
		[InlineData(true, false)]
		[InlineData(false, true)]
		public void NullableLookup_InMemory_MatchesTheDatabase(bool caseSensitive, bool ignoreAccents)
		{
			string[] lookups = [nameof(Product.Description), nameof(Product.Name)];
			using var context = Database.CreateContext();
			var products = context.Products.ToList().AsQueryable();

			var inMemory = products.WhereSearch(lookups, "e", caseSensitive, ignoreAccents).Select(p => p.Id).OrderBy(id => id).ToArray();

			Assert.Equal(Ids(q => q.WhereSearch(lookups, "e", caseSensitive)), inMemory);
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("   ")]
		public void BlankSearch_LeavesTheQueryUnchanged(string? value)
		{
			using var context = Database.CreateContext();
			var query = context.Products.AsQueryable();

			Assert.Same(query, query.WhereSearch([nameof(Product.Name)], value));
		}

		[Fact]
		public void NoLookups_LeavesTheQueryUnchanged()
		{
			using var context = Database.CreateContext();
			var query = context.Products.AsQueryable();

			Assert.Same(query, query.WhereSearch([], "a"));
		}

		[Fact]
		public void NullLookups_Throw()
		{
			using var context = Database.CreateContext();
			Assert.Throws<ArgumentNullException>(() => context.Products.WhereSearch((IEnumerable<string>)null!, "a"));
		}

		// ---- configured search: BaseSearchConfiguration + WhereSearch(value, configuration)

		[Fact]
		public void Configured_FromLookups()
		{
			var configuration = new BaseSearchConfiguration().Configure<Product>([nameof(Product.Name), "Category.Name"]);

			Assert.Equal([2, 3, 4], Ids(q => q.WhereSearch("en", configuration)));
		}

		[Fact]
		public void Configured_SearchValueIsSubstitutedPerCall()
		{
			// One configuration, two searches: the search text is a parameter, not baked in at configuration time.
			var configuration = new BaseSearchConfiguration().Configure<Product>([nameof(Product.Name)]);

			Assert.Equal([2], Ids(q => q.WhereSearch("Sh", configuration)));
			Assert.Equal([3], Ids(q => q.WhereSearch("Wr", configuration)));
		}

		[Fact]
		public void Configured_FromACustomPredicate()
		{
			var configuration = new BaseSearchConfiguration()
				.Configure<Product>((p, search) => p.Name.StartsWith(search) || p.Category.Name == search);

			Assert.Equal([1, 2, 4], Ids(q => q.WhereSearch("Garden", configuration).Union(q.WhereSearch("H", configuration))));
		}

		[Fact]
		public void Configured_ConfiguringTheTypeAgain_ReplacesIt()
		{
			var configuration = new BaseSearchConfiguration()
				.Configure<Product>([nameof(Product.Name)])
				.Configure<Product>(["Category.Name"]);

			Assert.Equal([1, 3], Ids(q => q.WhereSearch("Tools", configuration)));
		}

		[Fact]
		public void Configured_TypeWithoutConfiguration_Throws()
		{
			// Decision 010.8. This used to return every row, which hid the missing configuration.
			var configuration = new BaseSearchConfiguration().Configure<Category>([nameof(Category.Name)]);

			var exception = Assert.Throws<InvalidOperationException>(() => Ids(q => q.WhereSearch("zzz", configuration)));
			Assert.Contains(nameof(Product), exception.Message);
			Assert.Contains("ConfigureSearch<Product>", exception.Message);
		}

		[Fact]
		public void Configured_TypeWithoutConfiguration_ThrowsBeforeTheQueryRuns()
		{
			using var context = Database.CreateContext();
			var configuration = new BaseSearchConfiguration();

			Assert.Throws<InvalidOperationException>(() => context.Products.WhereSearch("zzz", configuration));
		}

		[Theory]
		[InlineData(null)]
		[InlineData("")]
		[InlineData("   ")]
		public void Configured_TypeWithoutConfiguration_BlankSearch_IsNotFiltered(string? value)
		{
			// A blank search means "no search", so it doesn't need a configuration.
			var configuration = new BaseSearchConfiguration().Configure<Category>([nameof(Category.Name)]);

			Assert.Equal([1, 2, 3, 4], Ids(q => q.WhereSearch(value, configuration)));
		}

		[Fact]
		public void Configured_BlankSearch_IsNotFiltered()
		{
			var configuration = new BaseSearchConfiguration().Configure<Product>([nameof(Product.Name)]);

			Assert.Equal([1, 2, 3, 4], Ids(q => q.WhereSearch(" ", configuration)));
		}

		[Fact]
		public void Configured_GetSearchPredicate_ForAnUnconfiguredType_Throws()
		{
			Assert.Throws<InvalidOperationException>(() => new BaseSearchConfiguration().GetSearchPredicate<Product>("a"));
		}

		[Fact]
		public void Configured_NoLookups_Throws()
		{
			Assert.Throws<ArgumentException>(() => new BaseSearchConfiguration().Configure<Product>([]));
		}
	}
}
