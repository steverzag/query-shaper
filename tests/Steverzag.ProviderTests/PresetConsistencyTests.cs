using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure;

namespace Steverzag.ProviderTests
{
	public class PresetConsistencyTests
	{
		[Fact]
		public void ThePresets_LeaveOtherTypesAlone()
		{
			foreach (var preset in new[] { SqlitePresets.Default.Policy, SqlServerPresets.Default.Policy, PostgreSqlPresets.Default.Policy })
			{
				Assert.True(preset.Allows(typeof(Moment), typeof(Moment).GetProperty(nameof(Moment.At))!));
				Assert.True(preset.Allows(typeof(string), typeof(string).GetProperty(nameof(string.Length))!));
			}
		}

		[Fact]
		public void OnlySqlite_CantFoldAccents()
		{
			Assert.Null(SqlitePresets.Default.FoldAccents);
			Assert.NotNull(SqlServerPresets.Default.FoldAccents);
			Assert.NotNull(PostgreSqlPresets.Default.FoldAccents);
		}
	}
}
