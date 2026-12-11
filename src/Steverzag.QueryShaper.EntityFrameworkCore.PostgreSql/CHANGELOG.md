# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

The 1.0 release. Moving from a preview: [Upgrading to 1.0](../../docs/upgrading-to-1.0.md), one guide for every package, with
the old and new names side by side.

### Added
- `PostgreSqlPresets.Default`, the PostgreSQL preset for `QueryShaperOptions.QueryPreset` (decisions 098, 109.5, 109.6). It holds
  what `ProviderMemberFilters.PostgreSql`, `ProviderUnsortableTypes.PostgreSql` and `ProviderUnsupportedConditions.PostgreSql` held in
  Steverzag.QueryShaper.EntityFrameworkCore.
- The preset carries PostgreSQL's versions of the built-ins (decision 097): `Round` on a `double` rounds in
  `numeric`, as `UseDoubleRoundingAsDecimal` did, since PostgreSQL rounds a `double precision` half to even. Accents
  fold through `unaccent()`, as `UseAccentInsensitiveSearch` did; the database needs the `unaccent` extension.
