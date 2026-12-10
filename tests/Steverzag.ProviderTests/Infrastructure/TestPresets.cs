using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.ProviderTests.Infrastructure
{
	// The switch an app that picks its database at deploy time writes (decision 109.5). Step 3d moves the preset onto the fixture.
	internal static class TestPresets
	{
		public static QueryPreset For(DbContext context) => context.Database.ProviderName switch
		{
			"Microsoft.EntityFrameworkCore.Sqlite" => SqlitePresets.Default,
			"Microsoft.EntityFrameworkCore.SqlServer" => SqlServerPresets.Default,
			"Npgsql.EntityFrameworkCore.PostgreSQL" => PostgreSqlPresets.Default,
			var name => throw new NotSupportedException($"No preset for {name}."),
		};
	}
}
