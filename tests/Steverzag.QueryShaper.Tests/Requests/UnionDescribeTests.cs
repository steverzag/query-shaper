using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	/// <summary>
	/// Finding R12: a union is described and completed through DescribeSource and Complete with its data source, as its
	/// columns with their settled types, any selector on them as <c>from</c>.
	/// </summary>
	public class UnionDescribeTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private static Dictionary<string, string?> Cols(params (string Name, string? Text)[] columns)
			=> columns.ToDictionary(c => c.Name, c => c.Text);

		// Products: At = CreatedAt (DateTime), N = Quantity (int). Reviews: At = null, N = Stars (int). Kind is text in both.
		private static readonly TableDataSource Union = new()
		{
			Union =
			[
				new() { DataSource = new() { Source = "Products" }, Columns = Cols(("Kind", "\"Products\""), ("At", "CreatedAt"), ("N", "Quantity"), ("P", "Price")) },
				new() { DataSource = new() { Source = "Reviews" }, Columns = Cols(("Kind", "\"Reviews\""), ("At", null), ("N", "Stars"), ("P", "Stars")) },
			],
		};

		private async Task<TResult> Bound<TResult>(Func<IQueryShaper, ValueTask<TResult>> use)
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			return await use(shaper.WithContext(context));
		}

		private Task<QueryRequestException> Refused<TResult>(Func<IQueryShaper, ValueTask<TResult>> use) => Assert.ThrowsAsync<QueryRequestException>(() => Bound(use));

		[Fact]
		public async Task DescribeSource_ListsTheUnionsColumns_InOrder_WithTheirSettledTypes()
		{
			var description = await Bound(s => s.DescribeSourceAsync(Union));

			Assert.Equal(["Kind", "At", "N", "P"], description.Fields.Select(f => f.Name));
			Assert.Equal(["Kind", "At", "N", "P"], description.Fields.Select(f => f.Selector));
			Assert.Equal([typeof(string), typeof(DateTime?), typeof(long?), typeof(decimal?)], description.Fields.Select(f => f.ChainType));
			Assert.Contains(FilterCondition.GreaterThan, description.Fields[2].Conditions);
			Assert.Contains(description.Fields[1].Fields, f => f.Selector == "At.Year");
		}

		[Fact]
		public async Task DescribeSource_TakesAnySelectorOnTheUnion()
		{
			var year = await Bound(s => s.DescribeSourceAsync(Union, "At.Year"));
			Assert.Equal("At.Year", year.From);
			Assert.Equal(typeof(int?), year.ChainType);

			var sum = await Bound(s => s.DescribeSourceAsync(Union, "N + P"));
			Assert.Equal(typeof(decimal?), sum.ChainType);
			Assert.True(sum.Sortable);

			var at = await Bound(s => s.DescribeSourceAsync(Union, "At"));
			Assert.Contains(at.Fields, f => f.Name == "Month" && f.Selector == "At.Month");
		}

		[Fact]
		public async Task DescribeSource_Errors_UseTheUnionsNames()
		{
			var unknown = await Refused(s => s.DescribeSourceAsync(Union, "Nope"));
			Assert.Equal("from", unknown.Path);
			Assert.Contains("'Nope' isn't a column of the union", unknown.Detail);

			var member = await Refused(s => s.DescribeSourceAsync(Union, "N.Nope"));
			Assert.Equal("from", member.Path);
			Assert.DoesNotContain("L0", member.Detail);
			Assert.DoesNotContain("UnionRow", member.Detail);
		}

		[Fact]
		public async Task DescribeSource_GivesTheBranchErrorsARunGives()
		{
			var clash = new TableDataSource
			{
				Union =
				[
					new() { DataSource = new() { Source = "Products" }, Columns = Cols(("X", "Name")) },
					new() { DataSource = new() { Source = "Reviews" }, Columns = Cols(("X", "Stars")) },
				],
			};

			Assert.Equal("dataSource.union[1].columns.X", (await Refused(s => s.DescribeSourceAsync(clash))).Path);
			Assert.Equal("dataSource.union[1].columns.X", (await Refused(s => s.CompleteAsync(clash, ""))).Path);
			Assert.Equal("dataSource.union", (await Refused(s => s.DescribeSourceAsync(Union with { Source = "Products" }))).Path);
		}

		[Fact]
		public async Task Complete_OffersTheColumns_ThenWhatFollowsThem()
		{
			var top = await Bound(s => s.CompleteAsync(Union, ""));
			Assert.Equal(["Kind", "At", "N", "P"], top.Members.Select(m => m.Name));
			Assert.Equal(typeof(long?), top.Members[2].ChainType);

			var after = await Bound(s => s.CompleteAsync(Union, "At."));
			Assert.Equal("At", after.Prefix);
			Assert.Contains(after.Members, m => m.Name == "Year");

			var partial = await Bound(s => s.CompleteAsync(Union, "N > 1 && K"));
			Assert.Equal("K", partial.Partial);
			Assert.Contains(partial.Members, m => m.Name == "Kind");
		}

		[Fact]
		public async Task Complete_Grouped_StartsOnTheGroup()
		{
			var next = await Bound(s => s.CompleteAsync(Union, "Sum(", grouped: true));

			Assert.Contains(next.Members, m => m.Name == "N");
			Assert.DoesNotContain(next.Members, m => m.Name is "Branch" or "L0" or "S0");
		}

		[Fact]
		public async Task AnUnboundShaper_CantDescribeAUnion()
		{
			var shaper = new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			await Assert.ThrowsAsync<InvalidOperationException>(async () => await shaper.DescribeSourceAsync(Union));
		}
	}
}
