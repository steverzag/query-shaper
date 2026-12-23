using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Finding R9: a grouped column or <c>having</c> field can be started and described, as it's read on a group of rows.</summary>
	public class GroupedSelectorTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private const string Products = """{ "source": "Products" }""";
		private const string Joined = """{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }""";
		private const string Union = """{ "union": [{ "dataSource": { "source": "Products" }, "columns": { "N": "Quantity", "T": "Name" } }] }""";
		private const string Sheet = """{ "rowSet": "sheet" }""";
		private const string Blend = """{ "blend": [{ "as": "s", "dataSource": { "rowSet": "sheet" }, "columns": { "N": "N|ParseInt()" } }] }""";
		private const string TwoSides = """
			{ "blend": [{ "as": "s", "dataSource": { "rowSet": "sheet" }, "columns": { "N": "N|ParseInt()" } },
			            { "as": "p", "dataSource": { "source": "Products" }, "columns": { "Id": "Id", "Q": "Quantity" }, "on": [["s.N", "p.Id"]] }] }
			""";

		private async Task<TResult> Bound<TResult>(Func<IQueryShaper, Task<TResult>> use, SelectorPolicy? policy = null)
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection()
				.AddQueryShaper<AppFunctionsConfiguration>(o => { o.MaxBlendSides = 4; o.SelectorPolicy = policy ?? SelectorPolicy.All; })
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			return await use(shaper.WithContext(new FunctionContextRows(context, new RowSet(["N"], [["2"], ["4"]]))));
		}

		private static TableDataSource Source(string json) => JsonSerializer.Deserialize<TableDataSource>(json, Web)!;

		private Task<string[]> Start(string source, string text = "", bool grouped = true, SelectorPolicy? policy = null)
			=> Bound(async s => (await s.CompleteAsync(Source(source), text, grouped)).Functions.Select(f => f.Text).Distinct().ToArray(), policy);

		[Theory]
		[InlineData(Products)]
		[InlineData(Joined)]
		[InlineData(Union)]
		[InlineData(Sheet)]
		[InlineData(Blend)]
		public async Task AGroupedStart_OffersTheAggregates(string source)
		{
			string[] aggregates = ["Average(", "Count()", "LongCount()", "Max(", "Min(", "Sum("];

			foreach (var text in new[] { "", "Co", "Round(", "Count() + ", "Count() > 1 && " })
			{
				var offered = await Start(source, text);
				Assert.Equal(aggregates, offered.Intersect(aggregates).Order(StringComparer.Ordinal));
				Assert.DoesNotContain("CountDistinct()", offered);
				Assert.DoesNotContain("First()", offered);
				Assert.DoesNotContain("OrderBy(", offered);
			}
			Assert.Empty(await Start(source, grouped: false));
			Assert.Empty(await Start(source, "Sum("));
			Assert.Empty(await Start(source, "Count("));
		}

		[Theory]
		[InlineData(Products, "Quantity")]
		[InlineData(Joined, "r.Stars")]
		[InlineData(Union, "N")]
		[InlineData(Sheet, "N|ParseInt()")]
		[InlineData(Blend, "s.N")]
		public async Task EveryFunctionOfferedAtTheStart_IsAValidColumn(string source, string value)
		{
			await Bound(async shaper =>
			{
				var functions = (await shaper.CompleteAsync(Source(source), "", grouped: true)).Functions;
				Assert.NotEmpty(functions);
				foreach (var text in functions.Select(f => f.Text).Distinct())
				{
					var column = text switch
					{
						_ when text.EndsWith("()", StringComparison.Ordinal) => text,
						"All(" or "Any(" or "Count(" or "LongCount(" => $"{text}{value} > 1)",
						"Select(" => $"{text}{value})|Count()",
						_ => $"{text}{value})",
					};
					var request = new TableRequest { DataSource = Source(source), GroupBy = [value], Columns = [column] };
					var error = await Record.ExceptionAsync(() => shaper.TableAsync(request));
					Assert.True(error is null, $"{column}: {error?.Message}");
				}
				return 0;
			});
		}

		[Fact]
		public async Task APolicyThatHidesAnAggregate_KeepsItOut()
		{
			var offered = await Start(Products, policy: SelectorPolicy.All.ExceptFunctions(f => f.Name == "Sum"));

			Assert.DoesNotContain("Sum(", offered);
			Assert.Contains("Count()", offered);
		}

		[Theory]
		[InlineData(Products, "Count()")]
		[InlineData(Products, "Sum(Quantity)")]
		[InlineData(Products, "Quantity|Max()")]
		[InlineData(Products, "Sum(Quantity|Tripled())")]
		[InlineData(Products, "Sum(Quantity) / Count()")]
		[InlineData(Products, "Max(CreatedAt)")]
		[InlineData(Joined, "Average(r.Stars)")]
		[InlineData(Joined, "Max(Price) - Max(r.Stars)")]
		[InlineData(Union, "Sum(N)")]
		[InlineData(Union, "Max(T)")]
		[InlineData(Union, "Sum(N % N)")]
		[InlineData(Sheet, "Sum(N|ParseInt() % N|ParseInt())")]
		[InlineData(TwoSides, "Sum(p.Q % s.N)")]
		[InlineData(Sheet, "Sum(N|ParseInt())")]
		[InlineData(Sheet, "Max(N)")]
		[InlineData(Blend, "Sum(s.N)")]
		[InlineData(TwoSides, "Max(p.Q) - Max(s.N)")]
		public async Task AGroupedSelector_IsDescribed_WithItsColumnsType(string source, string from)
		{
			await Bound(async shaper =>
			{
				var described = await shaper.DescribeSourceAsync(Source(source), from, depth: 0, grouped: true);
				var key = source switch { Sheet => "N", Blend or TwoSides => "s.N", Union => "T", _ => "Name" };
				var table = await shaper.TableAsync(new TableRequest { DataSource = Source(source), GroupBy = [key], Columns = [from] });

				Assert.Equal((from, table.Columns[1].Type), (described.From, described.ChainType));
				Assert.Contains(FilterCondition.Equals, described.Conditions);
				Assert.True(described.Sortable);
				Assert.False(described.Groupable);
				Assert.Empty(described.Fields);
				return 0;
			});
		}

		[Fact]
		public async Task ItsFields_AreWrittenInTheClientsTerms()
		{
			await Bound(async shaper =>
			{
				var latest = await shaper.DescribeSourceAsync(Source(Joined), "Max(CreatedAt)", depth: 1, grouped: true);
				Assert.Equal(typeof(Product), latest.Root);
				Assert.Contains("Max(CreatedAt)", latest.Fields.Single(f => f.Name == "Year").Selector);
				Assert.All(latest.Fields, f => Assert.False(f.Groupable));

				var side = await shaper.DescribeSourceAsync(Source(Joined), "r", depth: 1, grouped: true);
				Assert.Contains("r.Stars", side.Fields.Select(f => f.Selector));
				return 0;
			});
		}

		[Fact]
		public async Task DescribeSource_TakesTheFlagToo()
		{
			await Bound(shaper =>
			{
				var described = shaper.DescribeSource("Products", "Count()", depth: 0, grouped: true);
				Assert.Equal((typeof(Product), typeof(int)), (described.Root, described.ChainType));

				Assert.Equal("from", Assert.Throws<QueryRequestException>(() => shaper.DescribeSource("Products", grouped: true)).Path);
				Assert.Equal("from", Assert.Throws<QueryRequestException>(() => shaper.DescribeSource("Products", "Count()", depth: 0)).Path);
				return Task.FromResult(0);
			});
		}

		[Theory]
		[InlineData(Products)]
		[InlineData(Joined)]
		[InlineData(Union)]
		[InlineData(Sheet)]
		[InlineData(Blend)]
		public async Task NoSelector_OrABadOne_IsARequestErrorAtFrom(string source)
		{
			foreach (var from in new[] { null, "", " ", "Sum(Nope)", "Count(" })
			{
				var error = await Assert.ThrowsAsync<QueryRequestException>(() => Bound(async s => await s.DescribeSourceAsync(Source(source), from, depth: 1, grouped: true)));
				Assert.Equal("from", error.Path);
				Assert.DoesNotContain("IGrouping", error.Detail);
				Assert.DoesNotContain("JoinRow", error.Detail);
				Assert.DoesNotContain("UnionRow", error.Detail);
			}
		}
	}
}
