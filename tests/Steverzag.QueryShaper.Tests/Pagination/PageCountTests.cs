using System.Data.Common;
using System.Text.Json;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Pagination
{
	/// <summary>
	/// Decision 163: a page's rows are read first, and counted only when they don't give the total already; with
	/// <see cref="CountMode.None"/> they never are, and the total is the rows known so far.
	/// </summary>
	public class PageCountTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private const int Total = 4;

		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		public sealed class Configuration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
				=> builder.ConfigureDefaultOrder<Product>([new(nameof(Product.Id))]);
		}

		private sealed class CommandLog : DbCommandInterceptor
		{
			public List<string> Commands { get; } = [];

			public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
			{
				Commands.Add(command.CommandText);
				return result;
			}

			public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
			{
				Commands.Add(command.CommandText);
				return ValueTask.FromResult(result);
			}
		}

		private static IQueryShaper Shaper() => new ServiceCollection().AddQueryShaper<Configuration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private (TestDbContext Context, CommandLog Log) Logged()
		{
			var log = new CommandLog();
			return (new TestDbContext(Database.CreateOptions(o => o.AddInterceptors(log))), log);
		}

		// One query for the rows, and one more for the count.
		private static void AssertCounted(CommandLog log, bool counted)
		{
			Assert.Equal(counted ? 2 : 1, log.Commands.Count);
		}

		// 4 products. The rows end before the page does, or page 1 is empty: the total is known.
		[Theory]
		[InlineData(1, 5, false)]
		[InlineData(2, 3, false)]
		[InlineData(1, 4, true)]
		[InlineData(1, 2, true)]
		[InlineData(2, 2, true)]
		[InlineData(3, 2, true)]
		[InlineData(9, 5, true)]
		public async Task TheCountRuns_OnlyWhenThePageDoesNotGiveTheTotal(int index, int size, bool counted)
		{
			var request = new QueryRequest { Page = new PageRequest(index, size) };
			var (context, log) = Logged();
			using var _ = context;

			var async = await Shaper().PageAsync(context.Products, request);
			AssertCounted(log, counted);
			log.Commands.Clear();
			var sync = Shaper().Page(context.Products, request);
			AssertCounted(log, counted);

			Assert.Equal((Total, true), (async.TotalCount, async.HasExactCount));
			Assert.Equal((Total, true), (sync.TotalCount, sync.HasExactCount));
		}

		[Fact]
		public async Task AnEmptyFirstPage_IsNotCounted()
		{
			var (context, log) = Logged();
			using var _ = context;

			var page = await Shaper().PageAsync(context.Products.Where(p => p.Id < 0), new QueryRequest());

			AssertCounted(log, counted: false);
			Assert.Equal((0, true, 0), (page.TotalCount, page.HasExactCount, page.TotalPages));
		}

		[Theory]
		[InlineData("""{ "columns": ["Id"] }""", 1, 5, false)]
		[InlineData("""{ "columns": ["Id"] }""", 2, 2, true)]
		[InlineData("""{ "groupBy": ["Id"], "columns": ["Count()"] }""", 2, 3, false)]
		[InlineData("""{ "groupBy": ["Id"], "columns": ["Count()"] }""", 1, 4, true)]
		// Next reads one row past the page, so a last page that is full gives the total too.
		[InlineData("""{ "columns": ["Id|Next()"] }""", 2, 2, false)]
		// Previous reads one row before the page, so the page after the last one knows where the rows end.
		[InlineData("""{ "columns": ["Id|Previous()"] }""", 3, 2, false)]
		[InlineData("""{ "columns": ["Id|Previous()"] }""", 4, 2, true)]
		public async Task ATable_IsCountedTheSameWay(string json, int index, int size, bool counted)
		{
			var request = JsonSerializer.Deserialize<TableRequest>(json, Web)! with { Page = new PageRequest(index, size) };
			var (context, log) = Logged();
			using var _ = context;

			var async = await Shaper().TableAsync(context.Products, request);
			AssertCounted(log, counted);
			log.Commands.Clear();
			var sync = Shaper().Table(context.Products, request);
			AssertCounted(log, counted);

			Assert.Equal((Total, true), (async.TotalCount, async.HasExactCount));
			Assert.Equal((Total, true), (sync.TotalCount, sync.HasExactCount));
		}

		public static TheoryData<int, int> Pages()
		{
			var pages = new TheoryData<int, int>();
			for (var index = 1; index <= Total + 2; index++)
				for (var size = 1; size <= Total + 2; size++)
					pages.Add(index, size);
			return pages;
		}

		[Theory]
		[MemberData(nameof(Pages))]
		public async Task WithNoCount_ThePageIsTheSame_InOneQuery(int index, int size)
		{
			var request = new QueryRequest { Page = new PageRequest(index, size) { CountMode = CountMode.None } };
			var (context, log) = Logged();
			using var _ = context;

			var page = await Shaper().PageAsync(context.Products, request);
			AssertCounted(log, counted: false);
			var sync = Shaper().Page(context.Products, request);

			int[] expected = [.. Enumerable.Range(1, Total).Skip((index - 1) * size).Take(size)];
			Assert.Equal(expected, page.Items.Select(p => p.Id));
			Assert.Equal(expected, sync.Items.Select(p => p.Id));
			Assert.Equal(index * size < Total, page.HasNextPage);
			AssertTotal(page.TotalCount, page.HasExactCount, page.HasNextPage, expected.Length, index, size);
			Assert.Equal((page.TotalCount, page.HasExactCount, page.TotalPages), (sync.TotalCount, sync.HasExactCount, sync.TotalPages));
		}

		// A page with rows is exact when it's the last. With more after it, the total is what was seen: this page's rows and one more.
		private static void AssertTotal(int total, bool exact, bool hasNext, int rows, int index, int size)
		{
			Assert.Equal(rows > 0 && !hasNext, exact);
			Assert.Equal(exact ? Total : rows == 0 ? 0 : index * size + 1, total);
		}

		[Theory]
		[MemberData(nameof(Pages))]
		public async Task ATableWithNoCount_IsTheSame_InOneQuery(int index, int size)
		{
			foreach (var json in new[] { """{ "columns": ["Id"] }""", """{ "groupBy": ["Id"] }""", """{ "columns": ["Id", "Id|Previous()", "Id|Next()"] }""" })
			{
				var request = JsonSerializer.Deserialize<TableRequest>(json, Web)!;
				var (context, log) = Logged();
				using var _ = context;
				var counted = await Shaper().TableAsync(context.Products, request with { Page = new PageRequest(index, size) });
				log.Commands.Clear();

				var page = await Shaper().TableAsync(context.Products, request with { Page = new PageRequest(index, size) { CountMode = CountMode.None } });

				AssertCounted(log, counted: false);
				Assert.Equal(counted.Rows, page.Rows);
				Assert.Equal(counted.HasNextPage, page.HasNextPage);
				Assert.True(page.HasExactCount ? page.TotalCount == Total : page.TotalCount <= Total);
				Assert.True(page.TotalCount >= page.Rows.Count);
			}
		}

		[Fact]
		public void TheLargestPageSize_DoesNotOverflow()
		{
			var rows = Enumerable.Range(1, 3).AsQueryable();

			var page = rows.Paginate(new PageRequest(1, int.MaxValue) { CountMode = CountMode.None });
			var far = rows.Paginate(new PageRequest(int.MaxValue, 2) { CountMode = CountMode.None });

			Assert.Equal((3, true, 3), (page.TotalCount, page.HasExactCount, page.Items.Count));
			Assert.Equal((0, false, 0), (far.TotalCount, far.HasExactCount, far.Items.Count));
		}

		[Fact]
		public async Task PagingByCursor_IgnoresIt()
		{
			using var context = Database.CreateContext();

			var page = await Shaper().CursorPageAsync(context.Products, new QueryRequest { Page = new PageRequest(Size: 2) { CountMode = CountMode.None } });

			Assert.Equal(2, page.Items.Count);
			Assert.True(page.HasMore);
		}
	}
}
