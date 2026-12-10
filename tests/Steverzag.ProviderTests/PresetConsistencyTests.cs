using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	public class PresetConsistencyTests
	{
		[Fact]
		public void Portable_AllowsOnlyWhatEveryProviderPresetAllows()
		{
			var presets = new[] { SqlitePresets.Default.Policy, SqlServerPresets.Default.Policy, PostgreSqlPresets.Default.Policy };
			var members = MemberProbe.FrameworkTypes
				.SelectMany(type => MemberProbe.Members(type).Select(member => (type, member)))
				.ToList();

			var tooWide = members
				.Where(m => SelectorPolicy.Portable.Allows(m.type, m.member) && !presets.All(p => p.Allows(m.type, m.member)))
				.Select(m => $"{m.type.Name}.{m.member.Name}");
			// Portable doesn't depend on EF and stays as measured on EF Core 9; these work on every provider since EF Core 10.
			var newerThanPortable = members
				.Where(m => !SelectorPolicy.Portable.Allows(m.type, m.member) && presets.All(p => p.Allows(m.type, m.member)))
				.Select(m => $"{m.type.Name}.{m.member.Name}");

			Assert.Empty(tooWide);
			Assert.Equal(["DateOnly.DayNumber"], newerThanPortable);
		}

		[Fact]
		public void ThePresets_LeaveOtherTypesAlone()
		{
			foreach (var preset in new[] { SqlitePresets.Default.Policy, SqlServerPresets.Default.Policy, PostgreSqlPresets.Default.Policy })
			{
				Assert.True(preset.Allows(typeof(Moment), typeof(Moment).GetProperty(nameof(Moment.At))!));
				Assert.True(preset.Allows(typeof(string), typeof(string).GetProperty(nameof(string.Length))!));
			}
		}
	}
}
