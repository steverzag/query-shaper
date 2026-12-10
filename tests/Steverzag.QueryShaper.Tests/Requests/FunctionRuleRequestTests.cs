using Steverzag.QueryShaper.EntityFrameworkCore;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// Decisions 096 and 113: function and operator rules from the app's policy and from the preset reach a request as a
	/// 400 at the field's path, and the shaper's <see cref="IQueryShaper.Policy"/> and descriptions follow them.
	/// </summary>
	public class FunctionRuleRequestTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private static IQueryShaper Shaper() => new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o =>
			{
				o.SelectorPolicy = SelectorPolicy.All.ExceptFunctions(f => f.Name == "/");
				o.QueryPreset = SqlitePresets.Default with { Policy = SqlitePresets.Default.Policy.ExceptFunctions(f => f.Name == "Round" && f.PipedType == typeof(decimal) && f.IsBuiltIn) };
			})
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		private static QueryRequest Bind(string json) => JsonSerializer.Deserialize<QueryRequest>(json, Web)!;

		[Theory]
		[InlineData("""{ "filters": [ { "field": "Price|Round(1)", "condition": "GreaterThan", "value": 1 } ] }""", "filters[0].field", "'Round' isn't available for a decimal value.")]
		[InlineData("""{ "order": [ { "field": "Round(Price)" } ] }""", "order[0].field", "'Round' isn't available for a decimal value.")]
		[InlineData("""{ "order": [ { "field": "Quantity / 2" } ] }""", "order[0].field", "'/' isn't available for an int value.")]
		public void AHiddenFunctionOrOperator_IsA400AtTheField(string json, string path, string detail)
		{
			using var context = Database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() => Shaper().Query(context.Products, Bind(json)).ToList());

			Assert.Equal(path, ex.Path);
			Assert.StartsWith(detail, ex.Detail);
		}

		[Fact]
		public void WhatThePresetDoesntHide_StillRuns()
		{
			using var context = Database.CreateContext();

			var rows = Shaper().Query(context.Products, Bind("""{ "order": [ { "field": "Quantity|Round()" } ] }""")).ToList();

			Assert.NotEmpty(rows);
		}

		[Fact]
		public void Policy_IsTheAppsRulesWithThePresets()
		{
			var policy = Shaper().Policy;

			Assert.False(policy.Allows(new FunctionContext("/", typeof(int), true)));
			Assert.False(policy.Allows(new FunctionContext("Round", typeof(decimal), true)));
			Assert.True(policy.Allows(new FunctionContext("Round", typeof(decimal), false)));
			Assert.True(policy.Allows(new FunctionContext("Round", typeof(int), true)));
			Assert.DoesNotContain(FunctionCatalog.After(typeof(decimal), policy), m => m.Function.Name == "Round");
		}

		[Fact]
		public void Descriptions_LeaveOutWhatThePolicyHides()
		{
			var fields = Shaper().DescribeFields<Product>(depth: 1).Fields;
			var price = fields.Single(f => f.Name == nameof(Product.Price));
			var quantity = fields.Single(f => f.Name == nameof(Product.Quantity));

			Assert.DoesNotContain(price.Functions, m => m.Function.Name == "Round");
			Assert.Contains(quantity.Functions, m => m.Function.Name == "Round");
			Assert.DoesNotContain(quantity.Operators, o => o.Text == "/");
			Assert.Contains(quantity.Operators, o => o.Text == "*");
		}

		[Fact]
		public void TheInMemorySet_IsPublic()
		{
			var next = Shaper().Policy.CompleteWith<Product>("Quantity|", QueryShaperFunctions.InMemory);

			Assert.All(next.Functions.Where(m => m.Function.Name == "Previous"), m => Assert.Same(QueryShaperFunctions.InMemory, m.Set));
			Assert.Contains(next.Functions, m => m.Function.Name == "Previous");
		}
	}
}
