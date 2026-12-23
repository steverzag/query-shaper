using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	public sealed class Tagged
	{
		public int Id { get; set; }
		public List<string> Tags { get; set; } = [];
		public List<int> Numbers { get; set; } = [];
		public List<TaggedReview> Reviews { get; set; } = [];

		public static List<Tagged> Rows() =>
		[
			new() { Id = 1, Tags = ["a", "bb", "a"], Numbers = [1, 2, 2], Reviews = [new() { Id = 1, Stars = 3, Text = "x" }, new() { Id = 2, Stars = 5, Text = "YY" }] },
			new() { Id = 2 },
			new() { Id = 3, Tags = ["c"], Numbers = [3], Reviews = [new() { Id = 3, Stars = 1, Text = "z" }] },
		];
	}

	public sealed class TaggedReview
	{
		public int Id { get; set; }
		public int Stars { get; set; }
		public string Text { get; set; } = "";
	}

	public sealed class TaggedContext(DbContextOptions<TaggedContext> options) : DbContext(options)
	{
		public DbSet<Tagged> Items => Set<Tagged>();

		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			modelBuilder.Entity<Tagged>().Property(t => t.Id).ValueGeneratedNever();
			modelBuilder.Entity<TaggedReview>().Property(r => r.Id).ValueGeneratedNever();
		}
	}

	/// <summary>Selectors over a column that holds a list of values, and over the values of related rows, give what they give in memory.</summary>
	public abstract class ValueListTests<TFixture>(TFixture fixture, Action<DbContextOptionsBuilder, DbConnection> use) : IClassFixture<TFixture>, IAsyncLifetime
		where TFixture : ProviderFixture
	{
		private sealed class Configuration : QueryShaperConfiguration
		{
			protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder.ConfigureDefaultOrder<Tagged>([new(nameof(Tagged.Id))]);
		}

		private readonly MomentContext _outer = fixture.CreateContext();
		private TaggedContext _context = null!;

		public async Task InitializeAsync()
		{
			var options = new DbContextOptionsBuilder<TaggedContext>();
			use(options, _outer.Database.GetDbConnection());
			_context = new TaggedContext(options.Options);
			try
			{
				if (await _context.Items.AnyAsync())
					return;
			}
			catch (DbException)
			{
				await _context.GetService<IRelationalDatabaseCreator>().CreateTablesAsync();
			}
			_context.AddRange(Tagged.Rows());
			await _context.SaveChangesAsync();
			_context.ChangeTracker.Clear();
		}

		public async Task DisposeAsync()
		{
			await _context.DisposeAsync();
			await _outer.DisposeAsync();
		}

		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<Configuration>(o => o.QueryPreset = preset).BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private async Task SameAsInMemory(TableRequest request)
		{
			var expected = Shaper(null).Table(Tagged.Rows().AsQueryable(), request).Rows;
			var actual = (await Shaper(fixture.Preset).TableAsync(_context.Items, request)).Rows;

			Assert.Equal(Lines(expected), Lines(actual));

			// Databases don't agree on where a null key goes.
			IEnumerable<string> Lines(IReadOnlyList<object?[]> rows)
			{
				var lines = rows.Select(row => string.Join("|", row));
				return request.GroupBy.Count > 0 ? lines.Order(StringComparer.Ordinal) : lines;
			}
		}

		// As a column, a filter, an order and a key.
		private async Task SameEverywhere(string selector, ConditionNode condition)
		{
			await SameAsInMemory(new() { Columns = ["Id", selector], Order = [new TableOrder("Id")] });
			await SameAsInMemory(new() { Columns = ["Id"], Filters = [condition], Order = [new TableOrder("Id")] });
			await SameAsInMemory(new() { Columns = ["Id"], Order = [new TableOrder(selector), new TableOrder("Id")] });
			await SameAsInMemory(new() { GroupBy = [selector], Columns = ["Count()"], Order = [new TableOrder(0)] });
		}

		[Theory]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / 0)|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / 0)|Last()")]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / 0)|ElementAt(1)")]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars % 0)|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / (1 - 1))|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / 0)|Take(1)|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(If(1 == 2, Stars))|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(If(1 == 2, Text))|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(If(Id > 1, Stars / 0, Stars % 0))|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / 0)|First() + 1")]
		[InlineData("Tags|Select($|Length / 0)|First()")]
		[InlineData("Numbers|Select($ / 0)|First()")]
		[InlineData("Numbers|Select($ / 0)|ElementAt(1)")]
		public Task OneOfValuesThatAreAlwaysNull_IsNull(string selector)
			=> SameEverywhere(selector, new() { Field = selector, Condition = FilterCondition.IsNotEmpty });

		[Theory]
		[InlineData("Reviews|OrderBy(Id)|Select(Stars / 1)|First()")]
		[InlineData("Reviews|OrderBy(Id)|Select(If(1 == 1, Stars))|First()")]
		[InlineData("Numbers|Select($ / 1)|First()")]
		public Task OneOfValuesThatArent_IsTheValue(string selector)
			=> SameAsInMemory(new() { Columns = ["Id", selector], Order = [new TableOrder("Id")] });

		[Theory]
		[InlineData("Tags|Distinct()|Any($ == $)")]
		[InlineData("Tags|Any($ == $)")]
		[InlineData("Tags|Any($ == $|Substring(0, 1))")]
		[InlineData("Tags|Distinct()|Any($|Substring(0, 1) == $)")]
		[InlineData("Tags|Any($ != $)")]
		[InlineData("Tags|All($ == $)")]
		[InlineData("Tags|Distinct()|All($ != $)")]
		[InlineData("Tags|All($ != $|Substring(0, 1))")]
		[InlineData("Tags|Where($ != \"x\")|Any($ == $)")]
		[InlineData("Tags|Take(2)|Any($ == $)")]
		[InlineData("Numbers|Any($ == $ * 1)")]
		[InlineData("Numbers|Distinct()|All($ != $ + 1)")]
		[InlineData("Reviews|Select(Stars)|Distinct()|Any($ == $ + 0)")]
		[InlineData("Reviews|Select(Text)|Distinct()|Any($ == $|Substring(0, 1))")]
		[InlineData("Tags|Where($ != $)|Any()")]
		[InlineData("Tags|Where($ != $|Substring(0, 1))|Any()")]
		[InlineData("Tags|Where($ == $|Substring(0, 1))|Count() > 1")]
		[InlineData("Numbers|Where($ != $ + 1)|Count() > 1")]
		[InlineData("Reviews|Any(Stars == Id)")]
		[InlineData("Tags|Any($ == \"a\")")]
		[InlineData("Tags|All($ != \"a\")")]
		[InlineData("Numbers|Any($ == $root.Id)")]
		public Task AComparisonOfTheElementWithItself_Runs(string selector)
			=> SameEverywhere(selector, new() { Field = selector, Condition = FilterCondition.Equals, Value = true });
	}

	public sealed class SqliteValueListTests(SqliteFixture fixture) : ValueListTests<SqliteFixture>(fixture, (o, c) => o.UseSqlite(c));

	public sealed class SqlServerValueListTests(SqlServerFixture fixture) : ValueListTests<SqlServerFixture>(fixture, (o, c) => o.UseSqlServer(c));

	public sealed class PostgreSqlValueListTests(PostgreSqlFixture fixture) : ValueListTests<PostgreSqlFixture>(fixture, (o, c) => o.UseNpgsql(c));
}
