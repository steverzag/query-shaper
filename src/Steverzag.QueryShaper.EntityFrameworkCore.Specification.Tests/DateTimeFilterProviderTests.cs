using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// A filter value for a <see cref="DateTime"/> field works with <c>Z</c>, with an offset and with neither, whatever the
	/// field is computed from, and names the same moment in all three forms (finding N35).
	/// </summary>
	public abstract class DateTimeFilterProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private static readonly string[] Forms = ["2026-01-01T00:00:00", "2026-01-01T00:00:00Z", "2026-01-01T02:00:00+02:00"];

		private IQueryShaper Shaper(MomentContext context) => new ServiceCollection()
			.AddQueryShaper<NoConfiguration>(o => o.QueryPreset = fixture.Preset.MappedOnly(context.Model))
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static FilterNode[] Node(string field, FilterCondition condition, FilterValue value)
			=> [new ConditionNode { Field = field, Condition = condition, Value = value }];

		/// <summary>Fields whose value is read in UTC, so every provider gives the same rows.</summary>
		[Theory]
		[InlineData("At", 1)]
		[InlineData("MaybeAt", 1)]
		[InlineData("At.Date", 1)]
		[InlineData("MaybeAt.Value.Date", 1)]
		[InlineData("At|AddDays(1)", 0)]
		[InlineData("At|AddDays(0)", 1)]
		[InlineData("If(Id > 0, At, At)", 1)]
		[InlineData("MaybeAt|Coalesce(At)", 1)]
		public async Task AField_TakesEveryForm(string field, int equal)
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper(context);
			foreach (var form in Forms)
			{
				async Task<int> Count(FilterCondition condition, FilterValue value)
					=> (await shaper.TableAsync(context.Moments, new TableRequest { Columns = ["Id"], Filters = Node(field, condition, value), Order = [new TableOrder("Id")] })).TotalCount;

				Assert.Equal(equal, await Count(FilterCondition.Equals, form));
				Assert.Equal(equal, await Count(FilterCondition.In, new List<object> { form }));
				Assert.Equal(await Count(FilterCondition.GreaterThan, Forms[1]) + equal, await Count(FilterCondition.GreaterThanOrEqual, form));
			}
		}

		/// <summary>Fields computed from a <see cref="DateTimeOffset"/> or the clock, where the preset allows them.</summary>
		[Theory]
		[InlineData("AtOffset.Date")]
		[InlineData("MaybeAtOffset.Value.Date")]
		[InlineData("AtOffset.DateTime")]
		[InlineData("AtOffset.UtcDateTime")]
		[InlineData("MaybeAtOffset.DateTime")]
		[InlineData("AtOffset.DateTime|AddDays(0)")]
		[InlineData("MaybeAtOffset.DateTime|AddDays(0)")]
		[InlineData("If(Id > 0, AtOffset.DateTime, AtOffset.DateTime)")]
		[InlineData("If(Id > 1, AtOffset.DateTime, AtOffset.Date)")]
		[InlineData("MaybeAtOffset.DateTime|Coalesce(AtOffset.DateTime)")]
		[InlineData("Now()")]
		[InlineData("Today()")]
		[InlineData("UtcNow()")]
		public async Task AComputedField_GivesTheSameRows_InEveryForm(string field)
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper(context);
			if (field.Contains("Offset", StringComparison.Ordinal) && Record.Exception(() => shaper.Policy.Parse<Moment>(field)) is not null)
				return;

			async Task<int> Count(FilterCondition condition, FilterValue value)
				=> (await shaper.TableAsync(context.Moments, new TableRequest { Columns = ["Id"], Filters = Node(field, condition, value), Order = [new TableOrder("Id")] })).TotalCount;

			var counts = new List<(int From, int In)>();
			foreach (var form in Forms)
				counts.Add((await Count(FilterCondition.GreaterThanOrEqual, form), await Count(FilterCondition.In, new List<object> { form })));

			Assert.NotEqual(0, counts[0].From);
			Assert.Single(counts.Distinct());
		}

		[Theory]
		[InlineData("Max(At)")]
		[InlineData("Min(At.Date)")]
		[InlineData("Max(MaybeAt)")]
		public async Task AHaving_TakesEveryForm(string field)
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper(context);
			var counts = new List<int>();
			foreach (var form in Forms)
				counts.Add((await shaper.TableAsync(context.Moments, new TableRequest { GroupBy = ["At"], Columns = ["Count()"], Having = Node(field, FilterCondition.GreaterThanOrEqual, form) })).TotalCount);

			Assert.Equal([2, 2, 2], counts);
		}

		private static readonly Dictionary<string, Func<Moment, DateTime?>> FromOffsets = new()
		{
			["AtOffset.DateTime"] = m => m.AtOffset.DateTime,
			["AtOffset.UtcDateTime"] = m => m.AtOffset.UtcDateTime,
			["MaybeAtOffset.DateTime"] = m => m.MaybeAtOffset?.DateTime,
			["MaybeAtOffset.DateTime|AddDays(1)"] = m => m.MaybeAtOffset?.DateTime.AddDays(1),
			["MaybeAtOffset.DateTime|Coalesce(AtOffset.DateTime)"] = m => m.MaybeAtOffset?.DateTime ?? m.AtOffset.DateTime,
			["Max(AtOffset.DateTime)"] = m => m.AtOffset.DateTime,
			["Min(MaybeAtOffset.DateTime)"] = m => m.MaybeAtOffset?.DateTime,
		};

		/// <summary>
		/// Finding N42: a column or a key computed from a <see cref="DateTimeOffset"/> is a <see cref="DateTime"/> of the clock
		/// time the provider keeps, where the preset allows the field.
		/// </summary>
		[Theory]
		[InlineData("AtOffset.DateTime")]
		[InlineData("AtOffset.UtcDateTime")]
		[InlineData("MaybeAtOffset.DateTime")]
		[InlineData("MaybeAtOffset.DateTime|AddDays(1)")]
		[InlineData("MaybeAtOffset.DateTime|Coalesce(AtOffset.DateTime)")]
		[InlineData("Max(AtOffset.DateTime)")]
		[InlineData("Min(MaybeAtOffset.DateTime)")]
		public async Task AColumnOrKey_OfAnOffsetsDateTime_IsTheDateTimeRead(string field)
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper(context);
			if (Record.Exception(() => shaper.Policy.Parse<Moment>("AtOffset.DateTime")) is not null)
				return;

			var rows = context.Moments.AsEnumerable().OrderBy(m => m.Id).ToList();
			var expected = rows.Select(FromOffsets[field]).ToList();
			var grouped = field.StartsWith('M') && field.Contains('(') && !field.Contains('|');

			var columns = await shaper.TableAsync(context.Moments, grouped
				? new TableRequest { GroupBy = ["Id"], Columns = [field], Order = [new TableOrder("Id")] }
				: new TableRequest { Columns = ["Id", field], Order = [new TableOrder("Id")] });
			Assert.Equal(expected, columns.Rows.Select(r => r[1] is null ? (DateTime?)null : Assert.IsType<DateTime>(r[1])));

			if (!grouped)
			{
				var keys = await shaper.TableAsync(context.Moments, new TableRequest { GroupBy = [field], Columns = ["Count()"] });
				Assert.Equal(expected.Distinct().Order(), keys.Rows.Select(r => r[0] is null ? (DateTime?)null : Assert.IsType<DateTime>(r[0])).Order());
			}
		}

		/// <summary>Finding N37: an aggregate of a <see cref="DateTimeOffset"/>'s clock time, where the preset allows it.</summary>
		[Theory]
		[InlineData("Max(AtOffset.DateTime)")]
		[InlineData("Min(MaybeAtOffset.DateTime)")]
		[InlineData("Max(AtOffset.DateTime)|AddDays(0)")]
		public async Task AHaving_OfAnOffsetsDateTime_TakesEveryForm(string field)
		{
			await using var context = fixture.CreateContext();
			var shaper = Shaper(context);
			if (Record.Exception(() => shaper.Policy.Parse<Moment>("AtOffset.DateTime")) is not null)
				return;

			var counts = new List<int>();
			foreach (var form in Forms)
				counts.Add((await shaper.TableAsync(context.Moments, new TableRequest { GroupBy = ["Id"], Columns = ["Count()"], Having = Node(field, FilterCondition.GreaterThanOrEqual, form) })).TotalCount);

			Assert.NotEqual(0, counts[0]);
			Assert.Single(counts.Distinct());
		}
	}
}
