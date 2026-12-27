using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Decision 165: a request can't use <c>Join</c> over a collection, on any source. With separate values it can.</summary>
	public class HiddenJoinTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		public sealed class Tagged
		{
			public int Id { get; set; }
			public string Name { get; set; } = "";
			public string[] Tags { get; set; } = [];
			public List<string> Labels { get; set; } = [];
		}

		private static readonly Tagged[] InMemory = [new() { Id = 1, Name = "a", Tags = ["x", "y"], Labels = ["z"] }];

		private static readonly RowSet Sheet = new(["Month", "Region"], [["Jan", "North"], ["Feb", "North"]]);

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper()
			=> new ServiceCollection().AddSingleton(new StorePreset(new QueryPreset())).AddQueryShaper<BlendsConfiguration>(o => o.MaxBlendSides = 4)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static void IsHidden(QueryRequestException exception, string path)
		{
			Assert.StartsWith(path, exception.Path);
			Assert.Equal(SelectorErrorCode.FunctionNotAvailable, exception.SelectorCode);
			Assert.Contains("'Join'", exception.Detail);
		}

		[Theory]
		[InlineData("""{ "columns": ["Reviews|Select(Stars|ToText())|Join(\", \")"] }""", "columns[0]")]
		[InlineData("""{ "columns": ["Reviews|OrderBy(Id)|Select(Stars|ToText())|Distinct()|Join(\", \")"] }""", "columns[0]")]
		[InlineData("""{ "columns": ["Id"], "filters": [{ "field": "Reviews|Select(Stars|ToText())|Join(\", \")", "condition": "Equals", "value": "5" }] }""", "filters")]
		[InlineData("""{ "columns": ["Id"], "order": [{ "field": "Reviews|Select(Stars|ToText())|Join(\", \")" }] }""", "order")]
		[InlineData("""{ "columns": ["Id"], "let": { "stars": "Reviews|Select(Stars|ToText())|Join(\", \")" } }""", "let")]
		[InlineData("""{ "groupBy": ["Reviews|Select(Stars|ToText())|Join(\", \")"], "columns": ["Count()"] }""", "groupBy")]
		[InlineData("""{ "groupBy": ["IsActive"], "columns": ["Select(Name)|Join(\", \")"] }""", "columns[0]")]
		[InlineData("""{ "groupBy": ["IsActive"], "columns": ["Count()"], "having": [{ "field": "Select(Name)|Join(\", \")", "condition": "Equals", "value": "a" }] }""", "having")]
		public void OnADatabase_ItIsA400(string json, string path)
		{
			using var context = Database.CreateContext();

			IsHidden(Assert.Throws<QueryRequestException>(() => Shaper().Table(context.Products, Bind(json))), path);
		}

		[Theory]
		[InlineData("""{ "columns": ["Tags|Join(\", \")"] }""")]
		[InlineData("""{ "columns": ["Labels|Join(\", \")"] }""")]
		[InlineData("""{ "columns": ["Join(Tags, \", \")"] }""")]
		[InlineData("""{ "groupBy": ["Id"], "columns": ["Select(Name)|Join(\", \")"] }""")]
		public void OnRowsInMemory_ItIsA400(string json)
			=> Assert.StartsWith("columns[0]", Assert.Throws<QueryRequestException>(() => Shaper().Table(InMemory.AsQueryable(), Bind(json))).Path);

		[Theory]
		[InlineData("""{ "dataSource": { "rowSet": "sheet" }, "groupBy": ["Region"], "columns": ["Select(Month)|Join(\", \")"] }""", "columns[0]")]
		[InlineData("""{ "dataSource": { "blend": [ { "as": "a", "dataSource": { "source": "Products" }, "groupBy": ["Category"], "columns": { "Category": "Category.Name", "Names": "Select(Name)|Join(\", \")" } }, { "as": "b", "kind": "full", "on": [["a.Names", "b.Month"]], "dataSource": { "rowSet": "sheet" }, "columns": { "Month": "Month" } }] }, "columns": ["a.Names"] }""", "dataSource.blend[0].columns.Names")]
		[InlineData("""{ "dataSource": { "blend": [ { "as": "a", "dataSource": { "source": "Products" }, "columns": { "Name": "Name" } }, { "as": "b", "kind": "full", "on": [["a.Name", "b.Month"]], "dataSource": { "rowSet": "sheet" }, "columns": { "Month": "Month" } }] }, "groupBy": ["b.Month"], "columns": ["Select(a.Name)|Join(\", \")"] }""", "columns[0]")]
		[InlineData("""{ "dataSource": { "union": [ { "dataSource": { "source": "Products" }, "columns": { "N": "Reviews|Select(Stars|ToText())|Join(\", \")" } }, { "dataSource": { "source": "Products" }, "columns": { "N": "Name" } }] }, "columns": ["N"] }""", "dataSource.union[0]")]
		public async Task OnAnUploadABlendOrAUnion_ItIsA400(string json, string path)
		{
			using var context = Database.CreateContext();
			var shaper = Shaper().WithContext(new BlendContext(context, new() { ["sheet"] = Sheet }));

			IsHidden(await Assert.ThrowsAsync<QueryRequestException>(() => shaper.TableAsync(Bind(json))), path);
		}

		[Theory]
		[InlineData("Join(\"-\", Tags)")]
		[InlineData("Join(Labels, \"-\")")]
		[InlineData("Name + Join(\"-\", Tags)")]
		public void ACollectionAsAnArgument_IsA400_ThatDoesNotSuggestPipingIt(string column)
		{
			var request = new TableRequest { Columns = [column] };

			var exception = Assert.Throws<QueryRequestException>(() => Shaper().Table(InMemory.AsQueryable().OrderBy(t => t.Id), request));

			Assert.Equal("columns[0]", exception.Path);
			Assert.Contains("must be a string", exception.Detail);
			Assert.Contains("Position", exception.Detail);
			Assert.DoesNotContain("pipe it", exception.Message);
		}

		[Fact]
		public void WithSeparateValues_ItRuns()
		{
			using var context = Database.CreateContext();
			var request = Bind("""{ "columns": ["Join(\"-\", Id|ToText(), Name)"], "filters": [{ "field": "Id", "condition": "Equals", "value": 1 }] }""");

			Assert.Equal("1-Hammer", Shaper().Table(context.Products, request).Rows[0][0]);
			Assert.Equal("1-a", Shaper().Table(InMemory.AsQueryable().OrderBy(t => t.Id), request).Rows[0][0]);
		}

		[Fact]
		public void Completion_DoesNotOfferItOnACollection()
		{
			var shaper = Shaper();

			foreach (var prefix in new[] { "Tags|", "Labels|" })
			{
				Assert.DoesNotContain(shaper.Complete<Tagged>(prefix).Functions, match => match.Function.Name == "Join");
				Assert.DoesNotContain(shaper.CompleteWithInMemory<Tagged>(prefix).Functions, match => match.Function.Name == "Join");
			}
		}
	}
}
