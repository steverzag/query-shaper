using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// EF Core 10 doesn't translate <c>DistinctBy</c>, so each preset hides it. If <see cref="WithoutThePreset_EFCantTranslateIt"/>
	/// fails after an EF Core update, that provider's preset can offer it.
	/// </summary>
	public abstract class DistinctByTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private const string Column = "DistinctBy(Number)|Count()";

		private static readonly TableRequest Request = new() { GroupBy = ["Level"], Columns = [Column] };

		private static IQueryShaper Shaper<TConfiguration>(QueryPreset? preset)
			where TConfiguration : QueryShaperConfiguration, new()
			=> new ServiceCollection().AddQueryShaper<TConfiguration>(o => o.QueryPreset = preset)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		[Fact]
		public async Task WithoutThePreset_EFCantTranslateIt()
		{
			await using var context = fixture.CreateContext();

			var error = await Assert.ThrowsAsync<InvalidOperationException>(() => Shaper<ScalarTableConfiguration>(null).TableAsync(context.Scalars, Request));

			Assert.Contains("could not be translated", error.Message, StringComparison.Ordinal);
		}

		[Fact]
		public async Task ThroughThePreset_ItIsARequestError()
		{
			await using var context = fixture.CreateContext();

			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper<ScalarTableConfiguration>(fixture.Preset).TableAsync(context.Scalars, Request));

			Assert.Equal("columns[0]", error.Path);
			Assert.Contains(SelectorDefaults.FilterDistinctBy, error.Message, StringComparison.Ordinal);
		}

		private sealed record Holder(List<Scalar> Items);

		[Fact]
		public void ThePreset_KeepsItOutOfCompletion()
		{
			string[] Offered(QueryPreset? preset)
				=> [.. Shaper<ScalarTableConfiguration>(preset).Complete<Holder>("Items|").Functions.Select(f => f.Text)];

			Assert.Contains(Offered(null), text => text.StartsWith(SelectorDefaults.FilterDistinctBy, StringComparison.Ordinal));
			Assert.DoesNotContain(Offered(fixture.Preset), text => text.StartsWith(SelectorDefaults.FilterDistinctBy, StringComparison.Ordinal));
		}

		[Fact]
		public async Task ThroughThePreset_ItStillRunsOnARowSet()
		{
			var shaper = Shaper<DataErrorProviderTests<TFixture>.RowSetOnly>(fixture.Preset)
				.WithContext(new RowSet(["A"], [["a"], ["b"], ["a"]]));

			var table = await shaper.TableAsync(new TableRequest
			{
				DataSource = new TableDataSource { RowSet = "texts" }, GroupBy = ["1"], Columns = ["DistinctBy(A)|Count()"],
			});

			// The group key is the first column.
			Assert.Equal(2, Assert.Single(table.Rows)[1]);
		}
	}

	public sealed class SqliteDistinctByTests(SqliteFixture fixture) : DistinctByTests<SqliteFixture>(fixture);

	public sealed class SqlServerDistinctByTests(SqlServerFixture fixture) : DistinctByTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlDistinctByTests(PostgreSqlFixture fixture) : DistinctByTests<PostgreSqlFixture>(fixture);
}
