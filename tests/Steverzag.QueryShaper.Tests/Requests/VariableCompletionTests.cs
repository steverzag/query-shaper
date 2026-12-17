using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>Finding R8: completion and descriptions read the request's <c>let</c>, with no query.</summary>
	public class VariableCompletionTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private const string Products = """{ "source": "Products" }""";
		private const string Joined = """{ "source": "Products", "join": [{ "relation": "ReviewRows", "as": "r" }] }""";
		private const string Union = """{ "union": [{ "dataSource": { "source": "Products" }, "columns": { "N": "Quantity", "T": "Name" } }] }""";
		private const string Sheet = """{ "rowSet": "sheet" }""";
		private const string Blend = """{ "blend": [{ "as": "s", "dataSource": { "rowSet": "sheet" }, "columns": { "N": "N|ParseInt()" } }] }""";

		// A data source, a number on its rows, and the aggregate ":total" is.
		public static TheoryData<string, string, string> Sources => new()
		{
			{ Products, "Quantity", "Sum(Quantity)" },
			{ Joined, "r.Stars", "Sum(r.Stars)" },
			{ Union, "N", "Sum(N)" },
			{ Sheet, "N|ParseInt()", "Sum(N|ParseInt())" },
			{ Blend, "s.N", "Sum(s.N)" },
		};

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

		private static Dictionary<string, QueryVariable> Let(string total, params (string Name, string Text)[] others)
		{
			var let = new Dictionary<string, QueryVariable> { ["total"] = total, ["since"] = "DateTime(\"2026-01-01\")" };
			foreach (var (name, text) in others)
				let[name] = text;
			return let;
		}

		private Task<SelectorContinuations> Complete(string source, string text, Dictionary<string, QueryVariable>? let, bool grouped = false, SelectorPolicy? policy = null)
			=> Bound(async s => await s.CompleteAsync(Source(source), text, grouped, let), policy);

		[Theory]
		[MemberData(nameof(Sources))]
		public async Task Names_AreListed_WhereAValueCanStart(string source, string value, string total)
		{
			foreach (var grouped in new[] { false, true })
			{
				foreach (var text in new[] { "", ":", ":to", "1 + ", "Round(", "Sum(", ":since < " }.Where(t => grouped || t != "Sum("))
				{
					var next = await Complete(source, text, Let(total), grouped);
					Assert.Equal([":since", ":total"], next.Names.Select(n => n.Text));
					Assert.Equal(typeof(DateTime), next.Names[0].Type);
					Assert.NotEmpty(next.Members);
				}
			}
			Assert.Equal(":to", (await Complete(source, ":to", Let(total))).Partial);
			Assert.Empty((await Complete(source, value + "|", Let(total))).Names);
			Assert.Empty((await Complete(source, "\"a", Let(total))).Names);
			Assert.Empty((await Complete(source, "", let: null)).Names);
		}

		[Theory]
		[MemberData(nameof(Sources))]
		public async Task AVariable_IsCompleted_ByTheTypeItHasInTheTable(string source, string value, string total)
		{
			await Bound(async shaper =>
			{
				var dataSource = Source(source);
				var let = Let(total);
				var table = await shaper.TableAsync(new TableRequest { DataSource = dataSource, Let = let, Columns = [":total", $"{value} * :total"] });

				var next = await shaper.CompleteAsync(dataSource, ":total|", let: let);
				Assert.Equal(table.Columns[0].Type, next.ChainType);
				Assert.Contains("Round(", next.Functions.Select(f => f.Text));
				Assert.Contains("+", next.Operators.Concat((await shaper.CompleteAsync(dataSource, ":total", let: let)).Operators).Select(o => o.Text));
				Assert.Contains("Year", (await shaper.CompleteAsync(dataSource, ":since|", let: let)).Members.Select(m => m.Name));
				Assert.Equal(table.Columns[0].Type, (await shaper.CompleteWithInMemoryAsync(dataSource, ":total|", let: let)).ChainType);

				Assert.Equal(table.Columns[0].Type, (await shaper.DescribeSourceAsync(dataSource, ":total", 0, let: let)).ChainType);
				Assert.Equal(table.Columns[1].Type, (await shaper.DescribeSourceAsync(dataSource, $"{value} * :total", 0, let: let)).ChainType);
				var condition = await shaper.DescribeSourceAsync(dataSource, $"{value} > :total", 0, let: let);
				Assert.Equal(typeof(bool), condition.ChainType);
				Assert.Contains(FilterCondition.Equals, condition.Conditions);
				Assert.Equal(typeof(bool), (await shaper.DescribeSourceAsync(dataSource, "Count() > :total", 0, grouped: true, let)).ChainType);
				return 0;
			});
		}

		[Theory]
		[MemberData(nameof(Sources))]
		public async Task ABrokenVariable_OnlyMattersWhereItsUsed(string source, string value, string total)
		{
			var let = Let(total, ("half", "Sum(Nope"), ("date", "DateTime(\"2026-99-01\")"), ("many", value), ("1x", "1"));

			Assert.Equal(["since", "total"], (await Complete(source, "", let)).Names.Select(n => n.Name));
			foreach (var name in new[] { "half", "date", "many" })
			{
				var completed = await Assert.ThrowsAsync<QueryRequestException>(() => Complete(source, $":{name}|", let));
				var described = await Assert.ThrowsAsync<QueryRequestException>(() => Bound(async s => await s.DescribeSourceAsync(Source(source), $"{value} > :{name}", 0, let: let)));
				var run = await Assert.ThrowsAsync<QueryRequestException>(() => Bound(s => s.TableAsync(new TableRequest
				{
					DataSource = Source(source), Columns = [value], Let = new Dictionary<string, QueryVariable> { [name] = let[name] },
				})));

				Assert.Equal((run.Path, run.Detail), (completed.Path, completed.Detail));
				Assert.Equal((run.Path, run.Detail), (described.Path, described.Detail));
			}

			var unknown = await Assert.ThrowsAsync<QueryRequestException>(() => Complete(source, ":nope|", let));
			Assert.Equal("prefix", unknown.Path);
			Assert.StartsWith("Unknown name ':nope'", unknown.Detail);
		}

		[Fact]
		public async Task DescribeSource_TakesThemToo_AndTooMany_AreRefused()
		{
			await Bound(shaper =>
			{
				Assert.Equal(typeof(bool), shaper.DescribeSource("Products", "CreatedAt.Date >= :since", 0, let: Let("Count()")).ChainType);
				Assert.Equal(typeof(bool), shaper.DescribeSource("Products", "Count() > :total", 0, grouped: true, Let("Count()")).ChainType);

				var many = Enumerable.Range(0, shaper.Limits.MaxVariables + 1).ToDictionary(i => $"v{i}", i => (QueryVariable)"1");
				Assert.Equal("let", Assert.Throws<QueryRequestException>(() => shaper.DescribeSource("Products", "Id", let: many)).Path);
				return Task.FromResult(0);
			});
		}

		[Fact]
		public async Task AfterAJoinsAlias_OnlyItsFieldsAreOffered()
		{
			foreach (var source in new[] { Joined, Blend })
			{
				var next = await Complete(source, source == Joined ? "r." : "s.", Let("Count()"), grouped: true);
				Assert.NotEmpty(next.Members);
				Assert.Empty(next.Names);
				Assert.Empty(next.Functions);
			}
		}

		[Fact]
		public async Task ARowSetsCompletion_FollowsTheAppsPolicyAndFunctions()
		{
			Assert.Contains("Tripled()", (await Complete(Sheet, "N|ParseInt()|", null)).Functions.Select(f => f.Text));
			Assert.DoesNotContain("Round()", (await Complete(Sheet, "N|ParseInt()|", null, policy: SelectorPolicy.All.ExceptFunctions(f => f.Name == "Round"))).Functions.Select(f => f.Text));
		}
	}
}
