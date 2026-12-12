using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	/// <summary>
	/// <c>ignoreAccents: true</c> wraps each lookup and the search text in <see cref="SearchText.FoldAccents"/> (decision 067,
	/// Shapely Shop finding 8). In memory, the fold is .NET's decomposition; the databases are in <c>AccentSearchProviderTests</c>.
	/// </summary>
	public class AccentInsensitiveSearchTests
	{
		public class Customer
		{
			public int Id { get; set; }
			public string Name { get; set; } = "";
			public string City { get; set; } = "";
		}

		private static readonly Customer[] Rows =
		[
			new() { Id = 1, Name = "José Pérez", City = "Sevilla" },
			new() { Id = 2, Name = "Anna Müller", City = "Zürich" },
			new() { Id = 3, Name = "Jan Kowalski", City = "Łódź" },
			new() { Id = 4, Name = "jose", City = "Lima" },
			new() { Id = 5, Name = "ÑANDÚ", City = "Asunción" },
		];

		private static int[] Ids(Func<IQueryable<Customer>, IQueryable<Customer>> apply)
			=> [.. apply(Rows.AsQueryable()).Select(c => c.Id).OrderBy(id => id)];

		private static int[] Search(string text, bool caseSensitive = false)
			=> Ids(q => q.WhereSearch([nameof(Customer.Name), nameof(Customer.City)], text, caseSensitive, ignoreAccents: true));

		[Theory]
		[InlineData("José", "Jose")]
		[InlineData("Müller", "Muller")]
		[InlineData("ÑANDÚ", "NANDU")]
		[InlineData("Asunción", "Asuncion")]
		[InlineData("plain", "plain")]
		[InlineData("", "")]
		[InlineData("Ελλάδα", "Ελλαδα")]
		[InlineData("Ђорђе", "Ђорђе")]
		public void FoldAccents_DropsCombiningMarks(string text, string expected)
		{
			Assert.Equal(expected, SearchText.FoldAccents(text));
		}

		// The Latin letters that don't decompose, replaced as PostgreSQL's unaccent replaces them.
		[Theory]
		[InlineData("Łódź", "Lodz")]
		[InlineData("Straße", "Strasse")]
		[InlineData("ẞ", "SS")]
		[InlineData("Ærø", "AEro")]
		[InlineData("Œuvre cœur", "OEuvre coeur")]
		[InlineData("Ørsted", "Orsted")]
		[InlineData("Đorđe", "Dorde")]
		[InlineData("Ðð", "Dd")]
		[InlineData("Þór", "THor")]
		[InlineData("Ħal Ħaġar", "Hal Hagar")]
		[InlineData("Ŧŧ", "Tt")]
		[InlineData("Iı", "Ii")]
		public void FoldAccents_ReplacesLettersThatDontDecompose(string text, string expected)
		{
			Assert.Equal(expected, SearchText.FoldAccents(text));
		}

		[Fact]
		public void FoldAccents_GivesAsciiTextBackAsItIs()
		{
			var text = "Plain ASCII, 123";
			Assert.Same(text, SearchText.FoldAccents(text));
		}

		[Fact]
		public void FoldAccents_FoldsLongText()
		{
			var text = string.Concat(Enumerable.Repeat("Straße Łódź José ", 40));
			Assert.Equal(string.Concat(Enumerable.Repeat("Strasse Lodz Jose ", 40)), SearchText.FoldAccents(text));
		}

		[Fact]
		public void FoldAccents_OfNull_IsNull()
		{
			Assert.Null(SearchText.FoldAccents(null));
		}

		[Fact]
		public void FoldAccents_RecomposesWhatIsLeft()
		{
			Assert.Equal("Ab", SearchText.FoldAccents("Áb"));
			Assert.Equal(SearchText.FoldAccents("é"), SearchText.FoldAccents("é"));
		}

		[Fact]
		public void ByDefault_AccentsAreCompared()
		{
			Assert.Equal([4], Ids(q => q.WhereSearch([nameof(Customer.Name)], "jose")));
			Assert.Equal([4], Ids(q => q.WhereSearch([nameof(Customer.Name)], "jose", caseSensitive: false, ignoreAccents: false)));
		}

		[Fact]
		public void IgnoringAccents_TheTextWithoutThemFindsTheRowsWithThem()
		{
			Assert.Equal([1, 4], Search("jose"));
			Assert.Equal([2], Search("muller"));
			Assert.Equal([2], Search("zurich"));
			Assert.Equal([5], Search("asuncion"));
		}

		[Fact]
		public void IgnoringAccents_TheTextWithThemFindsTheRowsWithout()
		{
			Assert.Equal([1, 4], Search("josé"));
			Assert.Equal([1], Search("pérez"));
		}

		[Fact]
		public void IgnoringAccents_CaseIsStillIgnored_ByDefault()
		{
			Assert.Equal([1, 4], Search("JOSE"));
			Assert.Equal([5], Search("nandu"));
		}

		[Fact]
		public void IgnoringAccents_CaseSensitive_ComparesCase()
		{
			Assert.Equal([4], Search("jose", caseSensitive: true));
			Assert.Equal([1], Search("Jose", caseSensitive: true));
			Assert.Equal([5], Search("NANDU", caseSensitive: true));
			Assert.Empty(Search("nandu", caseSensitive: true));
		}

		[Fact]
		public void ALetterThatDoesNotDecompose_IsFoldedOnBothSides()
		{
			Assert.Equal([3], Search("lodz"));
			Assert.Equal([3], Search("łodz"));
			Assert.Equal([3], Search("ŁÓDŹ"));
		}

		[Fact]
		public void ABlankText_LeavesTheQueryUnchanged()
		{
			Assert.Equal([1, 2, 3, 4, 5], Ids(q => q.WhereSearch([nameof(Customer.Name)], "  ", false, true)));
		}

		[Fact]
		public void NullLookups_Throw()
		{
			Assert.Throws<ArgumentNullException>(() => Rows.AsQueryable().WhereSearch(null, "x", false, true));
		}

		[Fact]
		public void ANonStringLookup_IsRejected()
		{
			var exception = Assert.Throws<ArgumentException>(() => Rows.AsQueryable().WhereSearch([nameof(Customer.Id)], "1", false, true));
			Assert.StartsWith("Search lookups must be strings: 'Id' is int on Customer.", exception.Message);
		}

		[Fact]
		public void ThePredicate_WrapsTheLookupAndTheText_OnlyWhenAsked()
		{
			static int Folds(Expression expression) => new FoldCounter().Count(expression);

			Assert.Equal(0, Folds(FilteringExtensions.CreateBaseSearchLambdaExpression<Customer>([nameof(Customer.Name)], "x")));
			Assert.Equal(0, Folds(FilteringExtensions.CreateBaseSearchLambdaExpression<Customer>([nameof(Customer.Name)], "x", false, false)));
			// Each lookup: the text as written and its lowercase form, both sides folded.
			Assert.Equal(4, Folds(FilteringExtensions.CreateBaseSearchLambdaExpression<Customer>([nameof(Customer.Name)], "x", false, true)));
			Assert.Equal(2, Folds(FilteringExtensions.CreateBaseSearchLambdaExpression<Customer>([nameof(Customer.Name)], "x", true, true)));
			Assert.Equal(8, Folds(FilteringExtensions.CreateBaseSearchLambdaExpression<Customer>([nameof(Customer.Name), nameof(Customer.City)], "x", false, true)));
		}

		[Fact]
		public void AConfiguredSearch_IgnoresAccents()
		{
			var configuration = new BaseSearchConfiguration().Configure<Customer>([nameof(Customer.Name)], caseSensitive: false, ignoreAccents: true);

			Assert.Equal([1, 4], Ids(q => q.WhereSearch("jose", configuration)));
			Assert.Equal([1, 4], Ids(q => q.Where(configuration.GetSearchPredicate<Customer>("JOSÉ"))));
		}

		[Fact]
		public void AConfiguredSearch_WithoutTheFlag_ComparesAccents()
		{
			var configuration = new BaseSearchConfiguration().Configure<Customer>([nameof(Customer.Name)], caseSensitive: false);

			Assert.Equal([4], Ids(q => q.WhereSearch("jose", configuration)));
		}

		[Fact]
		public void Reconfiguring_ReplacesTheFlag()
		{
			var configuration = new BaseSearchConfiguration()
				.Configure<Customer>([nameof(Customer.Name)], caseSensitive: false, ignoreAccents: true)
				.Configure<Customer>([nameof(Customer.Name)]);

			Assert.Equal([4], Ids(q => q.WhereSearch("jose", configuration)));
		}

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static int[] Shaped(IQueryShaper shaper, string text)
		{
			var request = JsonSerializer.Deserialize<QueryRequest>($$"""{ "search": "{{text}}" }""", Web)!;
			return [.. shaper.Query(Rows.AsQueryable(), request).Select(c => c.Id).OrderBy(id => id)];
		}

		[Fact]
		public void ThroughIQueryShaper_TheBuilderFlagApplies()
		{
			var services = new ServiceCollection().AddQueryShaper<AccentSearchConfiguration>().BuildServiceProvider();

			Assert.Equal([1, 3, 4], Shaped(services.GetRequiredService<IQueryShaper>(), "j"));
			Assert.Equal([1, 4], Shaped(services.GetRequiredService<IQueryShaper>(), "jose"));
			Assert.Equal([2], Shaped(services.GetRequiredService<IQueryShaper>(), "zurich"));
		}

		[Fact]
		public void ALookupHiddenByTheShapersFilter_IsSkipped_AndTheOthersStillIgnoreAccents()
		{
			var services = new ServiceCollection().AddQueryShaper<AccentSearchConfiguration>().BuildServiceProvider();
			var noCity = services.GetRequiredService<IQueryShaperFactory>().Create(SelectorPolicy.All.Hide<Customer>(c => c.City));

			Assert.Empty(Shaped(noCity, "zurich"));
			Assert.Equal([1, 4], Shaped(noCity, "jose"));
			Assert.Equal([2], Shaped(noCity, "MULLER"));
		}

		private static IQueryShaper WithPreset<TConfiguration>(QueryPreset preset) where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static readonly MethodInfo ToUpper = typeof(string).GetMethod(nameof(string.ToUpper), Type.EmptyTypes)!;

		[Fact]
		public void ThePresetsFold_ReplacesTheFoldOfEachColumn_AndLeavesTheSearchTextToDotNet()
		{
			Expression? folded = null;
			var preset = new QueryPreset { FoldAccents = text => folded = Expression.Call(text, ToUpper) };
			var query = WithPreset<AccentSearchConfiguration>(preset).Search(Rows.AsDatabase(), "jose");

			Assert.NotNull(folded);
			Assert.True(new FoldCounter().Count(query.Expression) > 0);
			Assert.Equal([4], [.. query.Select(c => c.Id)]);
		}

		[Fact]
		public void TheDefaultPreset_FoldsInMemory()
		{
			Assert.Equal([1, 4], Shaped(WithPreset<AccentSearchConfiguration>(new QueryPreset()), "jose"));
		}

		[Fact]
		public void APresetThatCantFold_StopsAShaperWithSuchASearch_FromStarting()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => WithPreset<AccentSearchConfiguration>(new QueryPreset { FoldAccents = null }));

			Assert.Contains("ignoreAccents", exception.Message);
		}

		[Fact]
		public void APresetThatCantFold_LeavesOtherSearchesAlone()
		{
			Assert.Equal([4], Shaped(WithPreset<PlainSearchConfiguration>(new QueryPreset { FoldAccents = null }), "jose"));
		}

		public class PlainSearchConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureSearch<Customer>([nameof(Customer.Name)], caseSensitive: false);
		}

		public class AccentSearchConfiguration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
				.ConfigureSearch<Customer>([nameof(Customer.Name), nameof(Customer.City)], caseSensitive: false, ignoreAccents: true);
		}

		private sealed class FoldCounter : ExpressionVisitor
		{
			private int _count;

			public int Count(Expression expression)
			{
				Visit(expression);
				return _count;
			}

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				if (node.Method.DeclaringType == typeof(SearchText))
					_count++;
				return base.VisitMethodCall(node);
			}
		}
	}
}
