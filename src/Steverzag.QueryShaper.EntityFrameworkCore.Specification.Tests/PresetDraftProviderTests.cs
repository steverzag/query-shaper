using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;
using Steverzag.QueryShaper;
using Xunit.Abstractions;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests
{
	/// <summary>
	/// Runs the probes without a preset and writes what failed as a draft preset (decision 116.3): the members to allow,
	/// the types the database can't sort, the conditions it gets wrong and the functions to hide or give a version. Start a
	/// new provider's preset from it; the other tests then hold the database to the preset.
	/// </summary>
	public abstract class PresetDraftProviderTests<TFixture>(TFixture fixture, ITestOutputHelper output) : IClassFixture<TFixture>
		where TFixture : ProviderFixture
	{
		private void Line(string text) => output.WriteLine($"DRAFT|{fixture.Name}|{text}");

		[Fact]
		public void Draft()
		{
			Line("new QueryPreset");
			Line("{");
			Line("    Policy = SelectorPolicy.All");
			foreach (var type in MemberProbe.FrameworkTypes)
			{
				var passing = MemberProbe.Members(type)
					.Where(member => !MemberProbe.ZoneDependent.Contains(member))
					.Where(member => MemberProbe.Columns(type).All(column => MemberProbe.Run(fixture, $"{column}.{member.Name}").Outcome == ProbeOutcome.Ok))
					.Select(member => $"x => x.{member.Name}")
					.ToList();
				Line(passing.Count == 0
					? $"        .Except((type, _) => type == typeof({type.Name}))"
					: $"        .Only<{type.Name}>({string.Join(", ", passing)})");
			}

			var failures = FunctionProbe.Probes()
				.Select(probe => (probe, result: FunctionProbe.Run(fixture, probe)))
				.Where(p => p.result is { Outcome: not ProbeOutcome.Ok })
				.GroupBy(p => (p.probe.Function, p.probe.PipedType));
			foreach (var failure in failures)
			{
				var selectors = string.Join(", ", failure.Select(p => p.result!.Detail is null ? p.result.Selector : $"{p.result.Selector} ({p.result.Detail})"));
				Line($"        // {selectors}: hide it, or give it a version with RewriteBuiltIn.");
				Line($"        .ExceptFunctions(f => f.IsBuiltIn && f.Name == \"{failure.Key.Function}\" && f.PipedType == typeof({failure.Key.PipedType.Name}))");
			}
			Line("        ,");

			var unsortable = OrderProbe.Columns()
				.Where(column => OrderProbe.Run(fixture, column).Outcome != ProbeOutcome.Ok)
				.Select(OrderProbe.ColumnType)
				.Distinct()
				.Select(type => $"typeof({type.Name})");
			Line($"    UnsortableTypes = new HashSet<Type> {{ {string.Join(", ", unsortable)} }},");

			var conditions = ConditionProbe.Columns()
				.SelectMany(column => ConditionProbe.ConditionsFor(column).Select(condition => (column, condition)))
				.Where(c => ConditionProbe.Run(fixture, c.column, c.condition).Outcome != ProbeOutcome.Ok)
				.Select(c => $"new(typeof({c.column.Type.Name}), FilterCondition.{c.condition})")
				.Distinct();
			Line($"    UnsupportedConditions = new HashSet<UnsupportedCondition> {{ {string.Join(", ", conditions)} }},");
			Line("}");
		}
	}
}
