# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.SqlServer

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

### Added
- `SqlServerPresets.Default`, the SQL Server preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.SqlServer`, `ProviderUnsortableTypes.SqlServer` and `ProviderUnsupportedConditions.SqlServer` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
