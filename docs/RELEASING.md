# Releasing QueryShaper

How a change reaches nuget.org: what CI checks on every pull request, and the steps of a release.

Two lines are released, each with its own version and tag (decisions 037 and 117):

| Line | Tag | Packages |
|---|---|---|
| Core | `queryshaper-v1.1.0` | `Steverzag.QueryShaper` |
| EF family | `queryshaper-entityframeworkcore-v10.1.0` | `Steverzag.QueryShaper.EntityFrameworkCore`, `.Sqlite`, `.SqlServer`, `.PostgreSql` and `.Specification.Tests`, all at one version |

The order is always PropertySelectors, then the core, then the EF family. PropertySelectors has
[its own guide](https://github.com/steverzag/property-selectors/blob/main/docs/RELEASING.md).

## What CI checks

`.github/workflows/ci.yml` runs on every pull request and every push to `main`: restore, build, test (SQL Server and
PostgreSQL in containers), then **pack**. Package validation runs only on pack: a change that removes or changes public API
compared with `PackageValidationBaselineVersion` fails with a `CP…` error. The packages are uploaded as the run's `packages`
artifact.

CI restores from nuget.org, so a change that needs a new PropertySelectors fails until that version is published.

### When the break is intended

A break is allowed only in a major release (032), and it goes under **Breaking** in the changelog. To accept it, run
`dotnet pack src/<project> -c Release -p:GenerateCompatibilitySuppressionFile=true`, check that every entry of the new
`CompatibilitySuppressions.xml` is a break the changelog lists, and commit the file with the change.

## Releasing a version

1. **Set the versions** in `src/Directory.Build.props`: the first `VersionPrefix` is the core's, the second the EF family's.
   For a pre-release, add a `VersionSuffix`.
2. **Raise the minimum versions** when the line below has a new release that this one needs:
   - PropertySelectors: the `PackageReference` range in `Steverzag.QueryShaper.csproj`. It must be on nuget.org first.
   - The core: `PinnedMinVersion` in `Steverzag.QueryShaper.EntityFrameworkCore.csproj`. When the core's version changes it
     must be raised in the same commit, or the EF base doesn't pack.
3. **Date the changelogs**: rename `## [Unreleased]` to `## [1.1.0] - YYYY-MM-DD` and open a new empty `## [Unreleased]` above
   it. Every EF family package needs an entry, also one with no changes of its own. The release notes are taken from them.
4. **Merge to `main`** and wait for CI.
5. **Tag the merged commit and push the tags**, one or both lines:

   ```shell
   git tag queryshaper-v1.1.0
   git tag queryshaper-entityframeworkcore-v10.1.0
   git push origin queryshaper-v1.1.0 queryshaper-entityframeworkcore-v10.1.0
   ```

6. **The release workflow** (`.github/workflows/release.yml`) runs once per tag. Its build job fails, and nothing is published,
   unless:
   - the tagged commit is on `main`;
   - the tag's version is the version its packages pack as;
   - every package has a dated changelog entry for it;
   - for the EF family, the core at `PinnedMinVersion` is tagged and its code hasn't changed since. The EF packages compile
     against the core in this repository, so anything newer would be missing for whoever installs them;
   - build, tests (with the long `Fuzz` runs) and pack pass.
7. **Approve the publish jobs** in the Actions runs, the core's first. The EF family's job waits up to 30 minutes for nuget.org to
   serve the core. Each job publishes through Trusted Publishing and creates the GitHub Release, with the changelog
   entries and the packages. Reject a job to stop its release.
8. **Raise the baselines** once nuget.org serves the new versions: `PackageValidationBaselineVersion` in
   `src/Directory.Build.props`, one per line, and delete any `CompatibilitySuppressions.xml`.

The checks of step 6 can be run before pushing a tag: `bash .github/scripts/check-release.sh <tag> artifacts`. For the EF
family, the core's tag must exist locally.

### If the publish job fails

Use **Re-run failed jobs**, not "Re-run all jobs": it publishes the packages already built. A re-run skips the packages nuget.org
already has, so an EF family release that stopped halfway can finish. A first attempt doesn't skip: it fails on a version that
already exists. A published version can't be replaced; fix it with a new patch version.

## One-time setup

- **nuget.org:** a Trusted Publishing policy for repository `steverzag/query-shaper`, workflow `release.yml`, environment
  `nuget`. No API key is stored in the repository.
- **GitHub environment `nuget`**, with the owner as required reviewer. Create it before the first tag: GitHub creates a missing
  environment by itself, with no reviewer.
- **Repository secret `NUGET_USER`**: the nuget.org profile name that `NuGet/login` signs in as.
