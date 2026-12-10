# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.SqlServer

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

### Added
- `SqlServerPresets.Default`, the SQL Server preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.SqlServer`, `ProviderUnsortableTypes.SqlServer` and `ProviderUnsupportedConditions.SqlServer` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
- The preset carries SQL Server's versions of the built-ins (decision 097): the date differences through
  `DATEDIFF`, as `UseDateDifferenceTranslation` gave before, and `Round` without the midpoint argument, which SQL
  Server's `ROUND` already rounds away from zero. Accents fold through the `Latin1_General_100_CS_AI` collation
  (`SqlServerPresets.AccentInsensitiveCollation`), as `UseAccentInsensitiveSearch` did.
- The preset recognizes SQL Server's data errors (decision 119, `RecognizeDataError`): 8115, 232 and 220 as an
  overflow, 517 as a date out of range. Before, the base add-on recognized the overflow numbers by the exception's
  type name.
