using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		internal string? StoreName => _store?.Name;

		internal static DataSourceKind KindOf(TableDataSource? dataSource) => dataSource switch
		{
			{ Blend: not null } => DataSourceKind.Blend,
			{ RowSet: not null } => DataSourceKind.RowSet,
			{ Union: not null } => DataSourceKind.Union,
			_ => DataSourceKind.Source,
		};

		// The names are the configuration's, as registered: a name no source has is the client's text, and isn't used.
		internal ReadOrigin OriginOf(TableDataSource? dataSource)
		{
			var kind = KindOf(dataSource);
			var named = kind switch
			{
				DataSourceKind.Source => dataSource?.Source,
				DataSourceKind.Union => dataSource!.Union!.Select(b => b?.DataSource?.Source).FirstOrDefault(s => s is not null),
				_ => null,
			};
			var source = named is null ? null : _sources.Find(named);
			return new ReadOrigin(kind, source?.Store.Name, kind == DataSourceKind.Source ? source?.Name : null);
		}
	}
}
