# Changelog: Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests

The format follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/). The package versions in lockstep with
Steverzag.QueryShaper.EntityFrameworkCore (decision 117) and depends on that same version. Releases are tagged with
the EF family's tag, `queryshaper-entityframeworkcore-v<version>`.

## [Unreleased]

### Added
- The provider test kit (decisions 116, 117.3): `ProviderFixture`, the seed model (`MomentContext`), the probes and the
  abstract xUnit test classes the repository's own provider tests run, after EF Core's `…Specification.Tests`
  packages. A provider subclasses the fixture and each test class; the tests hold it to its preset.
- `PresetDraftProviderTests`: runs the probes without a preset and writes what failed as a draft preset, the
  starting point for a new provider's (decision 116.3). `FunctionProbe` probes the built-in functions.
- `ProviderFixture.Shaper`, a shaper with the fixture's preset. The gap properties (`RoundsDecimals`,
  `DateDifferenceTypes` and the rest) are gone: the tests run through the preset.
