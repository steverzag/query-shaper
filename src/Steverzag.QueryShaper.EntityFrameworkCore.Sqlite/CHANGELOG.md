# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.Sqlite

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

The 1.0 release. Moving from a preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package, with
the old and new names side by side.

### Added
- `SqlitePresets.Default`, the SQLite preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.Sqlite`, `ProviderUnsortableTypes.Sqlite` and `ProviderUnsupportedConditions.Sqlite` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
- The preset carries SQLite's versions of the built-ins (decision 097), which `UseDecimalMathAsDouble` and
  `UseDateDifferenceTranslation` gave before: `Round`, `Ceiling`, `Floor`, `Truncate`, `ToInt` and `ToLong` on a
  `decimal` compute in `double`, and the date differences on `DateTime` compute from ticks. The date differences and
  `Add…` functions on `DateTimeOffset` are hidden. `FoldAccents` is `null`: SQLite can't fold accents, so a shaper
  whose configured search ignores accents doesn't start with this preset.
