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

		private TResult Bound<TResult>(Func<IQueryShaper, TResult> use)
		{
			using var context = Database.CreateContext();
			var shaper = new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			return use(shaper.WithContext(context));
		}

		private QueryRequestException Refused(Func<IQueryShaper, object> use) => Assert.Throws<QueryRequestException>(() => Bound(use));

		[Fact]
		public void DescribeSource_ListsTheUnionsColumns_InOrder_WithTheirSettledTypes()
		{
			var description = Bound(s => s.DescribeSource(Union));

			Assert.Equal(["Kind", "At", "N", "P"], description.Fields.Select(f => f.Name));
			Assert.Equal(["Kind", "At", "N", "P"], description.Fields.Select(f => f.Selector));
			Assert.Equal([typeof(string), typeof(DateTime?), typeof(long?), typeof(decimal?)], description.Fields.Select(f => f.ChainType));
			Assert.Contains(FilterCondition.GreaterThan, description.Fields[2].Conditions);
			Assert.Contains(description.Fields[1].Fields, f => f.Selector == "At.Year");
		}

		[Fact]
		public void DescribeSource_TakesAnySelectorOnTheUnion()
		{
			var year = Bound(s => s.DescribeSource(Union, "At.Year"));
			Assert.Equal("At.Year", year.From);
			Assert.Equal(typeof(int?), year.ChainType);

			var sum = Bound(s => s.DescribeSource(Union, "N + P"));
			Assert.Equal(typeof(decimal?), sum.ChainType);
			Assert.True(sum.Sortable);

			var at = Bound(s => s.DescribeSource(Union, "At"));
			Assert.Contains(at.Fields, f => f.Name == "Month" && f.Selector == "At.Month");
		}

		[Fact]
		public void DescribeSource_Errors_UseTheUnionsNames()
		{
			var unknown = Refused(s => s.DescribeSource(Union, "Nope"));
			Assert.Equal("from", unknown.Path);
			Assert.Contains("'Nope' isn't a column of the union", unknown.Detail);

			var member = Refused(s => s.DescribeSource(Union, "N.Nope"));
			Assert.Equal("from", member.Path);
			Assert.DoesNotContain("L0", member.Detail);
			Assert.DoesNotContain("UnionRow", member.Detail);
		}

		[Fact]
		public void DescribeSource_GivesTheBranchErrorsARunGives()
		{
			var clash = new TableDataSource
			{
				Union =
				[
					new() { DataSource = new() { Source = "Products" }, Columns = Cols(("X", "Name")) },
					new() { DataSource = new() { Source = "Reviews" }, Columns = Cols(("X", "Stars")) },
				],
			};

			Assert.Equal("dataSource.union[1].columns.X", Refused(s => s.DescribeSource(clash)).Path);
			Assert.Equal("dataSource.union[1].columns.X", Refused(s => s.Complete(clash, "")).Path);
			Assert.Equal("dataSource.union", Refused(s => s.DescribeSource(Union with { Source = "Products" })).Path);
		}

		[Fact]
		public void Complete_OffersTheColumns_ThenWhatFollowsThem()
		{
			var top = Bound(s => s.Complete(Union, ""));
			Assert.Equal(["Kind", "At", "N", "P"], top.Members.Select(m => m.Name));
			Assert.Equal(typeof(long?), top.Members[2].ChainType);

			var after = Bound(s => s.Complete(Union, "At."));
			Assert.Equal("At", after.Prefix);
			Assert.Contains(after.Members, m => m.Name == "Year");

			var partial = Bound(s => s.Complete(Union, "N > 1 && K"));
			Assert.Equal("K", partial.Partial);
			Assert.Contains(partial.Members, m => m.Name == "Kind");
		}

		[Fact]
		public void Complete_Grouped_StartsOnTheGroup()
		{
			var next = Bound(s => s.Complete(Union, "Sum(", grouped: true));

			Assert.Contains(next.Members, m => m.Name == "N");
			Assert.DoesNotContain(next.Members, m => m.Name is "Branch" or "L0" or "S0");
		}

		[Fact]
		public void AnUnboundShaper_CantDescribeAUnion()
		{
			var shaper = new ServiceCollection().AddQueryShaper<UnionSourcesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

			Assert.Throws<InvalidOperationException>(() => shaper.DescribeSource(Union));
		}
	}
}
