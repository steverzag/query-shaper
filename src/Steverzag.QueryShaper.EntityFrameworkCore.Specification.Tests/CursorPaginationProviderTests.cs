using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// Cursor paging (decision 081) on each provider: walking every page one row at a time gives the rows in the order the
	/// database sorts them, for every column type, nullable ones included. Each page's start is a comparison against the
	/// previous page's last values, so this also checks that each type's values survive the cursor's round trip.
	/// </summary>
	public abstract class CursorPaginationProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{

		private static IQueryShaper Shaper(NullsPosition nulls) => new ServiceCollection()
			.AddQueryShaper<NoConfiguration>(o => o.OrderNulls = nulls)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		private bool Unsortable(Type type) => (Nullable.GetUnderlyingType(type) ?? type) is var t && (fixture.Preset.UnsortableTypes.Contains(t) || (t == typeof(decimal) && !fixture.ComparesComputedDecimals));

		private async Task<List<int>> Walk<T>(Func<MomentContext, IQueryable<T>> source, Func<T, int> id, QueryRequest request, NullsPosition nulls)
		{
			var shaper = Shaper(nulls);
			var ids = new List<int>();
			string? after = null;
			for (var pages = 0; pages < 10; pages++)
			{
				await using var context = fixture.CreateContext();
				var page = await shaper.CursorPageAsync(source(context), request with { Page = new PageRequest(Size: 1) { After = after } });
				ids.AddRange(page.Items.Select(id));
				if (page.NextCursor is null)
				{
					return ids;
				}
				after = page.NextCursor;
			}
			throw new Xunit.Sdk.XunitException("The cursor never reached the end.");
		}

		private async Task<List<int>> Sorted<T>(Func<MomentContext, IQueryable<T>> source, Func<T, int> id, QueryRequest request, NullsPosition nulls)
		{
			await using var context = fixture.CreateContext();
			var rows = await Shaper(nulls).Query(source(context), request with { Order = [.. request.Order, new("Id")] }).ToListAsync();
			return [.. rows.Select(id)];
		}

		public static TheoryData<string> ScalarFields() =>
		[
			nameof(Scalar.Flag), nameof(Scalar.Tiny), nameof(Scalar.Small), nameof(Scalar.Number), nameof(Scalar.Big),
			nameof(Scalar.Huge), nameof(Scalar.Single), nameof(Scalar.Real), nameof(Scalar.Amount), nameof(Scalar.MaybeAmount),
			nameof(Scalar.Letter), nameof(Scalar.Text), nameof(Scalar.Code), nameof(Scalar.Level),
		];

		public static TheoryData<string> MomentFields() =>
		[
			nameof(Moment.At), nameof(Moment.MaybeAt), nameof(Moment.AtOffset), nameof(Moment.MaybeAtOffset),
			nameof(Moment.Day), nameof(Moment.MaybeDay), nameof(Moment.Time), nameof(Moment.MaybeTime),
			nameof(Moment.Duration), nameof(Moment.MaybeDuration), "MaybeAt|AddDays(1)", "At > DateTime(\"2025-01-01T00:00:00Z\")",
		];

		[Theory]
		[MemberData(nameof(ScalarFields))]
		public async Task Scalars_WalkInTheDatabasesOrder(string field)
		{
			if (Unsortable(typeof(Scalar).GetProperty(field)!.PropertyType))
			{
				return;
			}
			foreach (var direction in new[] { OrderDirection.Ascending, OrderDirection.Descending })
			{
				foreach (var nulls in new[] { NullsPosition.First, NullsPosition.Last })
				{
					var request = new QueryRequest { Order = [new OrderParameters(field, direction)] };
					var expected = await Sorted(c => c.Scalars, s => s.Id, request, nulls);
					Assert.Equal(expected, await Walk(c => c.Scalars, s => s.Id, request, nulls));
				}
			}
		}

		[Theory]
		[MemberData(nameof(MomentFields))]
		public async Task Moments_WalkInTheDatabasesOrder(string field)
		{
			if (typeof(Moment).GetProperty(field) is { } property && Unsortable(property.PropertyType))
			{
				return;
			}
			foreach (var direction in new[] { OrderDirection.Ascending, OrderDirection.Descending })
			{
				foreach (var nulls in new[] { NullsPosition.First, NullsPosition.Last })
				{
					var request = new QueryRequest { Order = [new OrderParameters(field, direction)] };
					var expected = await Sorted(c => c.Moments, m => m.Id, request, nulls);
					Assert.Equal(expected, await Walk(c => c.Moments, m => m.Id, request, nulls));
				}
			}
		}

		[Fact]
		public async Task SeveralOrders_WalkTogether()
		{
			var request = new QueryRequest
			{
				Order = [new OrderParameters(nameof(Scalar.Flag), OrderDirection.Descending), new OrderParameters(nameof(Scalar.Text))],
			};
			var expected = await Sorted(c => c.Scalars, s => s.Id, request, NullsPosition.Last);
			Assert.Equal(expected, await Walk(c => c.Scalars, s => s.Id, request, NullsPosition.Last));
		}

		[Theory]
		[InlineData(nameof(Scalar.MaybeAmount))]
		[InlineData(nameof(Moment.MaybeAt))]
		public async Task TheTrustedMethod_WalksInTheDatabasesOrder(string field)
		{
			foreach (var direction in new[] { OrderDirection.Ascending, OrderDirection.Descending })
			{
				OrderParameters[] order = [new(field, direction), new("Id")];
				var request = new QueryRequest { Order = [order[0]] };
				var expected = field == nameof(Moment.MaybeAt)
					? await Sorted(c => c.Moments, m => m.Id, request, NullsPosition.Last)
					: await Sorted(c => c.Scalars, s => s.Id, request, NullsPosition.Last);

				var ids = new List<int>();
				string? after = null;
				do
				{
					await using var context = fixture.CreateContext();
					if (field == nameof(Moment.MaybeAt))
					{
						var page = await context.Moments.CursorPaginateAsync(order, 1, after);
						ids.AddRange(page.Items.Select(m => m.Id));
						after = page.NextCursor;
					}
					else
					{
						var page = await context.Scalars.CursorPaginateAsync(order, 1, after);
						ids.AddRange(page.Items.Select(s => s.Id));
						after = page.NextCursor;
					}
				}
				while (after is not null && ids.Count <= expected.Count);

				Assert.Equal(expected, ids);
			}
		}

		[Fact]
		public async Task NoOrder_WalksByThePrimaryKey()
		{
			Assert.Equal([1, 2, 3, 4], await Walk(c => c.Moments, m => m.Id, new QueryRequest(), NullsPosition.Last));
		}

		[Fact]
		public async Task BinaryValues_CantPageByCursor()
		{
			await using var context = fixture.CreateContext();
			var request = new QueryRequest { Order = [new OrderParameters(nameof(Scalar.Blob))] };
			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(NullsPosition.Last).CursorPageAsync(context.Scalars, request));
			Assert.Equal("order[0].field", ex.Path);
		}
	}
}
