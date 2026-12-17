# Shapely Lens: move to `0.18.1-preview`

A patch with a **security fix**, so take it even if you skip the rest. It also settles your `0.18.0-preview` findings. Published on
nuget.org 2026-12-16:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` |
| Steverzag.QueryShaper | `0.18.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.18.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.SqlServer | `0.18.1-preview` |

## 1. Upgrade

Bump the four packages in `Directory.Packages.props`. Nothing else: no API changed. On a throwaway copy of your working tree it
built with no code change and all tests passed. The saved reports, the `.http` file and the UI weren't run.

## 2. The crash

A selector of about 80 characters, within the default limits, could end the whole process with a stack overflow: twelve nested
calls around a name that doesn't exist. Any client could send it. It's a 400 now. Try it against a running API, then send a
normal report to check that the app still answers:

```json
{ "dataSource": { "source": "Orders" },
  "columns": ["First(First(First(First(First(First(First(First(First(First(First(First(Missing))))))))))))"] }
```

## 3. Your findings

- **R26, fixed (my mistake in the brief too):** the `RoundAway` recipe in `configuration.md` has both overloads. The rule in
  `custom-functions.md` is now exact: a number written as an argument fits a `decimal`, a piped one doesn't (`2.5m` does).
- **R27, fixed:** the changelog and the upgrade guide say that computed digits are a 400 only where .NET rounds. A database applies its
  own rule.
- **R28, fixed:** completion offers nothing inside a function that takes no more arguments (`Count(`), members included.
- **R29, fixed:** "The digits to round to must be from 0 to 28 for a decimal, not -1.", with no function named. A test or a UI that
  matches the old text needs the new one.
- **R30, fixed:** "Several databases" shows the whole context as the store's database, with its cost.

Also new, from the shop's report: when an endpoint's own query can't be translated and it ran with no preset, the exception
names the store to pick (decision 149). Lens names its sources, so it shouldn't meet it.

## 4. Check and report back

Re-run the tests, the 22 saved reports and the `.http` file; expect the same rows. In the designer, type `Count(` in a grouped column
and confirm that the list is empty, and that the UI handles an empty list.

Add "Against `0.18.1-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from R31. Is there anything left that
should stop 1.0?

Your 0.18 work is still uncommitted, the stores included; leave commits to the user, and remind them.
