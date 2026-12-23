using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// <c>Max</c> and <c>Min</c> of a <see cref="bool"/> (any and all of them) give what they give in memory, in every part of a
	/// request, and of a <see cref="Guid"/> run or are a request error (finding R35).
	/// </summary>
	public abstract class BooleanAggregateProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static IQueryShaper Shaper(QueryPreset? preset) => new ServiceCollection()
			.AddQueryShaper<ScalarTableConfiguration>(o => o.QueryPreset = preset)
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static FilterNode[] Is(string field, FilterCondition condition, bool? value = null)
			=> [new ConditionNode { Field = field, Condition = condition, Value = value is { } flag ? flag : null }];

		private async Task SameAsInMemory<T>(IQueryable<T> database, IEnumerable<T> memory, TableRequest request)
			where T : class
		{
			var actual = await Shaper(fixture.Preset).TableAsync(database, request);
			var expected = Shaper(null).Table(memory.AsQueryable(), request);
			Assert.NotEmpty(expected.Rows);
			Assert.Equal(expected.Rows, actual.Rows);
			Assert.Equal(expected.TotalCount, actual.TotalCount);
			Assert.Equal(expected.TotalCount, (await Shaper(fixture.Preset).TableAsync(database, request.PastTheEnd())).TotalCount);
		}

		[Fact]
		public async Task PerGroup()
		{
			await using var context = fixture.CreateContext();
			await SameAsInMemory(context.Scalars, Scalar.Rows(), new TableRequest
			{
				GroupBy = ["Level"],
				Columns = ["Max(Flag)", "Min(Flag)", "Max(Number > 9)", "Min(Number > 9)", "Max(MaybeAmount > 9)", "If(Max(Flag) == true, 1, 0)"],
				Order = [new TableOrder("Level")],
			});
		}

		[Fact]
		public async Task OverEveryRow()
		{
			await using var context = fixture.CreateContext();
			await SameAsInMemory(context.Scalars, Scalar.Rows(), new TableRequest { GroupBy = ["1"], Columns = ["Max(Flag)", "Min(Flag)", "Max(Id > 100)", "Min(Id > 0)"] });
		}

		[Fact]
		public async Task ANullValue_IsSkipped()
		{
			await using var context = fixture.CreateContext();
			await SameAsInMemory(context.Scalars, Scalar.Rows(), new TableRequest
			{
				GroupBy = ["Level"],
				Columns = ["Max(If(Id == 3, Number / 0 > 1, Flag))", "Max(If(Id < 3, Flag))", "Min(If(Id < 3, Flag))"],
				Order = [new TableOrder("Level")],
			});
		}

		[Fact]
		public async Task InAnOrder_AndAHaving()
		{
			await using var context = fixture.CreateContext();
			await SameAsInMemory(context.Scalars, Scalar.Rows(), new TableRequest
			{
				GroupBy = ["Level"],
				Columns = ["Count()"],
				Having = Is("Min(Number > -100)", FilterCondition.Equals, true),
				Order = [new TableOrder("Max(Flag)"), new TableOrder("Level")],
			});
			await SameAsInMemory(context.Scalars, Scalar.Rows(), new TableRequest
			{
				GroupBy = ["Level"],
				Columns = ["Count()"],
				Having = Is("Max(Flag)", FilterCondition.Equals, false),
				Order = [new TableOrder("Level")],
			});
		}

		[Theory]
		[InlineData(FilterCondition.Equals, true)]
		[InlineData(FilterCondition.Equals, false)]
		[InlineData(FilterCondition.NotEquals, true)]
		[InlineData(FilterCondition.IsEmpty, null)]
		[InlineData(FilterCondition.IsNotEmpty, null)]
		public async Task OverARowsOwnCollection(FilterCondition condition, bool? value)
		{
			await using var context = fixture.CreateContext();
			var leads = await context.Leads.Include(l => l.Contracts).ToListAsync();
			const string any = "Contracts|Max(Amount > 1000)";
			await SameAsInMemory(context.Leads, leads, new TableRequest { Columns = ["Id", any, "Contracts|Min(Amount > 1000)"], Filters = Is(any, condition, value), Order = [new TableOrder("Id")] });
		}

		[Fact]
		public async Task OfAGuid_Runs_OrIsARequestError_AtItsPart()
		{
			await using var context = fixture.CreateContext();
			foreach (var function in new[] { "Max", "Min" })
			{
				var field = $"{function}(Code)";
				await RunsOrIsRefused(context.Scalars, new TableRequest { GroupBy = ["Level"], Columns = [field] }, "columns[0]");
				await RunsOrIsRefused(context.Scalars, new TableRequest { GroupBy = ["Level"], Columns = ["Count()"], Order = [new TableOrder(field)] }, "order[0].field");
				await RunsOrIsRefused(context.Scalars, new TableRequest { GroupBy = ["Level"], Columns = ["Count()"], Having = [new ConditionNode { Field = field, Condition = FilterCondition.IsNotEmpty }] }, "having[0].field");
			}
		}

		private async Task RunsOrIsRefused<T>(IQueryable<T> rows, TableRequest request, string path)
			where T : class
		{
			if (fixture.HasGuidExtremes)
			{
				Assert.NotEmpty((await Shaper(fixture.Preset).TableAsync(rows, request)).Rows);
				return;
			}
			var error = await Assert.ThrowsAsync<QueryRequestException>(() => Shaper(fixture.Preset).TableAsync(rows, request));
			Assert.Equal(path, error.Path);
			Assert.Contains("isn't available for a Guid value", error.Message, StringComparison.Ordinal);
		}
	}
}
