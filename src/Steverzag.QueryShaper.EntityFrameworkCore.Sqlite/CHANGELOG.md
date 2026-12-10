# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.Sqlite

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

### Added
- `SqlitePresets.Default`, the SQLite preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.Sqlite`, `ProviderUnsortableTypes.Sqlite` and `ProviderUnsupportedConditions.Sqlite` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
