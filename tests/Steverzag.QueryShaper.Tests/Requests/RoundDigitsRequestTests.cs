using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Decision 146: <c>Round</c>'s digits out of C#'s range are a 400 wherever the selector runs.</summary>
	public class RoundDigitsRequestTests
	{
		private static IQueryShaper Shaper()
			=> new ServiceCollection().AddQueryShaper<TablesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		[Theory]
		[InlineData("""{ "columns": ["Name", "Price|Round(-1)"] }""", "columns[1]", "from 0 to 28")]
		[InlineData("""{ "columns": ["Name", "Round(2.5, 99)"] }""", "columns[1]", "from 0 to 15")]
		[InlineData("""{ "let": { "r": "Round(2.5m, 99)" }, "columns": ["Name", ":r"] }""", "let.r", "from 0 to 28")]
		public void DigitsOutOfRange_AreARequestError_InMemoryAndOnADatabase(string json, string path, string range)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, new JsonSerializerOptions(JsonSerializerDefaults.Web))!;
			var products = SeedData.Products();

			foreach (var source in new[] { products.AsQueryable(), products.AsDatabase() })
			{
				var ex = Assert.Throws<QueryRequestException>(() => Shaper().QueryTable(source, request));

				Assert.Equal(path, ex.Path);
				Assert.Contains(range, ex.Detail);
			}
		}
	}
}
