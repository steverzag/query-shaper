using Microsoft.Extensions.DependencyInjection;
using Steverzag.ProviderTests.Infrastructure;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Filtering;

namespace Steverzag.ProviderTests
{
	/// <summary>
	/// <see cref="ProviderUnsupportedConditions"/> against a real database: each provider's set is exactly the value conditions
	/// that fail or return other rows than in memory, and with it every filter through <see cref="IQueryShaper"/> is either
	/// rejected as a request error or returns the right rows.
	/// </summary>
	public abstract class ConditionGuardProviderTests<TFixture>(TFixture fixture) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private IReadOnlySet<UnsupportedCondition> Unsupported()
		{
			using var context = fixture.CreateContext();
			return ProviderUnsupportedConditions.For(context);
		}

		private static IEnumerable<(ConditionProbe.Column Column, FilterCondition Condition)> Cases()
			=> ConditionProbe.Columns().SelectMany(c => ConditionProbe.ConditionsFor(c).Select(condition => (c, condition)));

		[Fact]
		public void TheSet_IsExactlyTheConditionsTheDatabaseCantRun()
		{
			var failing = Cases()
				.Where(c => ConditionProbe.Run(fixture, c.Column, c.Condition).Outcome != ProbeOutcome.Ok)
				.Select(c => new UnsupportedCondition(c.Column.Type, c.Condition))
				.ToHashSet();

			Assert.True(failing.SetEquals(Unsupported()),
				$"Can't run: {string.Join(", ", failing.Select(u => $"{u.Type.Name} {u.Condition}").Order())}. " +
				$"The set: {string.Join(", ", Unsupported().Select(u => $"{u.Type.Name} {u.Condition}").Order())}.");
		}

		[Fact]
		public void WithTheSet_EveryFilterIsRejectedUpFront_OrReturnsTheRightRows()
		{
			var shaper = new ServiceCollection()
				.AddQueryShaper<NoConfiguration>(o => o.UnsupportedConditions.UnionWith(Unsupported()))
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			var failures = new List<string>();

			foreach (var (column, condition) in Cases())
			{
				var result = ConditionProbe.Run(fixture, column, condition, shaper);
				var inSet = Unsupported().Contains(new(column.Type, condition));
				var rejected = result.Outcome == ProbeOutcome.Error && result.Detail!.StartsWith("QueryRequestException", StringComparison.Ordinal);

				if (inSet ? !rejected : result.Outcome != ProbeOutcome.Ok)
					failures.Add($"{result.Selector}: {result.Outcome} {result.Detail}");
			}

			Assert.True(failures.Count == 0, string.Join(Environment.NewLine, failures));
		}
	}

	public sealed class SqliteConditionGuardTests(SqliteFixture fixture) : ConditionGuardProviderTests<SqliteFixture>(fixture);

	public sealed class SqlServerConditionGuardTests(SqlServerFixture fixture) : ConditionGuardProviderTests<SqlServerFixture>(fixture);

	public sealed class PostgreSqlConditionGuardTests(PostgreSqlFixture fixture) : ConditionGuardProviderTests<PostgreSqlFixture>(fixture);
}
