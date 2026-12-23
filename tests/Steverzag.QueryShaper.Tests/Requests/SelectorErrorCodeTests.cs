using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>An error in a selector has a code a client can act on, wherever the selector is (decision 161).</summary>
	public class SelectorErrorCodeTests
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper(Action<QueryShaperOptions>? configure = null)
			=> new ServiceCollection().AddQueryShaper<ProductSearchAndMapConfiguration>(configure).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static QueryRequestException Rejected(string json, IQueryShaper? shaper = null)
			=> Assert.Throws<QueryRequestException>(() => (shaper ?? Shaper()).Table(Enumerable.Empty<Product>().AsQueryable(), JsonSerializer.Deserialize<TableRequest>(json, Web)!));

		[Theory]
		[InlineData("Nmae", SelectorErrorCode.UnknownProperty)]
		[InlineData("Name|", SelectorErrorCode.Syntax)]
		[InlineData("Name|Nope()", SelectorErrorCode.UnknownFunction)]
		[InlineData("Price > :nope", SelectorErrorCode.UnknownName)]
		[InlineData("Status == \"Nope\"", SelectorErrorCode.InvalidLiteral)]
		[InlineData("Name|Trim(1, 2, 3, 4)", SelectorErrorCode.ArgumentCount)]
		[InlineData("Quantity|Trim()", SelectorErrorCode.TypeMismatch)]
		public void EveryPartOfARequest_HasTheCode(string selector, SelectorErrorCode code)
		{
			var text = JsonSerializer.Serialize(selector);
			foreach (var (json, path) in new[]
			{
				($$"""{ "filters": [{ "field": {{text}}, "condition": "Equals", "value": "x" }], "columns": ["Id"] }""", "filters[0].field"),
				($$"""{ "columns": [{{text}}] }""", "columns[0]"),
				($$"""{ "groupBy": [{{text}}], "columns": ["Count()"] }""", "groupBy[0]"),
				($$"""{ "columns": ["Id"], "order": [{ "field": {{text}} }] }""", "order[0].field"),
			})
			{
				var error = Rejected(json);

				Assert.Equal((path, code), (error.Path, error.SelectorCode));
			}
		}

		[Theory]
		[InlineData("""{ "let": { "n": "Sum(Nope)" }, "columns": ["Id"] }""", "let.n", SelectorErrorCode.UnknownProperty)]
		[InlineData("""{ "groupBy": ["Name"], "columns": ["Sum(Nope)"] }""", "columns[0]", SelectorErrorCode.UnknownProperty)]
		[InlineData("""{ "groupBy": ["Name"], "columns": [], "having": [{ "field": "Nope()", "condition": "Equals", "value": 1 }] }""", "having[0].field", SelectorErrorCode.UnknownFunction)]
		public void AVariableAndAGroupsParts_HaveTheCode(string json, string path, SelectorErrorCode code)
		{
			var error = Rejected(json);

			Assert.Equal((path, code), (error.Path, error.SelectorCode));
		}

		/// <summary>The parser's code would say that the name or the property doesn't exist, and the message says that it does.</summary>
		[Theory]
		[InlineData("""{ "let": { "avg": "Average(Price)" }, "filters": [{ "field": "Price > :avg", "condition": "Equals", "value": true }], "columns": ["Id"] }""", SelectorErrorCode.Other)]
		[InlineData("""{ "columns": ["Sum(Quantity)"] }""", SelectorErrorCode.Other)]
		[InlineData("""{ "groupBy": ["Name"], "columns": ["Key"] }""", SelectorErrorCode.PropertyNotAvailable)]
		public void AHint_HasTheCodeOfWhatItSays(string json, SelectorErrorCode code) => Assert.Equal(code, Rejected(json).SelectorCode);

		[Fact]
		public void AHiddenMember_HasTheCodeOfAMissingOne()
		{
			var shaper = Shaper(o => o.SelectorPolicy = SelectorPolicy.All.Hide<Product>(p => p.Price));

			Assert.Equal(Rejected("""{ "columns": ["Nope"] }""", shaper).SelectorCode, Rejected("""{ "columns": ["Price"] }""", shaper).SelectorCode);
		}

		[Theory]
		[InlineData("""{ "filters": [{ "field": "Quantity", "condition": "Equals", "value": "x" }], "columns": ["Id"] }""")]
		[InlineData("""{ "columns": ["Id"], "page": { "size": 100000 } }""")]
		[InlineData("""{ "columns": ["Category"] }""")]
		public void AnErrorThatIsntInASelector_HasNoCode(string json) => Assert.Null(Rejected(json).SelectorCode);

		[Fact]
		public void Within_KeepsTheCode()
		{
			var error = Rejected("""{ "columns": ["Sum(Quantity)"] }""").Within("report");

			Assert.Equal(("report.columns[0]", (SelectorErrorCode?)SelectorErrorCode.Other), (error.Path, error.SelectorCode));
		}
	}
}
