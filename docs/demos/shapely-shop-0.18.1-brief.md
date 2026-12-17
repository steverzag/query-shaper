# Shapely Shop: move to `0.18.1-preview`

A patch with a **security fix**, so take it even if you skip the rest. It also settles your `0.18.0-preview` findings. Published on
nuget.org 2026-12-16:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.1-preview` |
| Steverzag.QueryShaper | `0.18.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.18.1-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.18.1-preview` |

## 1. Upgrade

Bump the four packages in `Directory.Packages.props`. Nothing else: no API changed. On a throwaway copy of your working tree it
built with no code change and all tests passed. The `.http` files weren't run.

## 2. The crash

A selector of about 80 characters, within the default limits, could end the whole process with a stack overflow: twelve nested
calls around a name that doesn't exist. Any client could send it. It's a 400 now. Try it against a running API, then check that
`/health` still answers:

```json
{ "dataSource": { "source": "Orders" },
  "columns": ["First(First(First(First(First(First(First(First(First(First(First(First(Missing))))))))))))"] }
```

## 3. Your findings

- **N27, fixed:** a `groupBy` key that reads no row gives one group: `1 > 0`, `:x` with `let: { "x": "5" }`, also
  `DateTime("2026-01-01")|Year`. One that can't be computed (`3000000000|ToInt()`) is a 400 at `groupBy[0]`.
- **N28, a better error instead of a startup warning** (decision 149): the preset is still only the one you pick. When an endpoint's
  own query can't be translated, no preset was in effect and a store has a source of its rows, the exception says so and names
  the store:

  ```text
  This query of Product ran with no preset, so nothing checked what the database can run. The store 'Shop' has a source of
  Product: to use its preset, call InStore("Shop"), or WithContext with the store's database. For every query in no store, set
  QueryShaperOptions.QueryPreset.
  ```

  It stays a 500: it's for your logs, not the client. A warning would need a logging dependency, and an app that only names
  sources would see it for no reason. `o.QueryPreset = new QueryPreset()` is how an app says it wants no rules.
- **N29, fixed:** PostgreSQL's out-of-range 400 also lists the request's `Round()` calls with computed digits. It still has no path.
- **Why both presets:** there's now a sentence before the table in the upgrade guide's Stores section.

## 4. Check and report back

Re-run the tests and the `.http` files; expect the same results. For N28, remove `o.QueryPreset` in a scratch copy again, group the
aggregate report by `DomainEvents|Count()`, and read the logged exception.

Add "Against `0.18.1-preview`" to `docs/FINDINGS.md`: test totals, regressions, and new findings from N30. Is the N28 message enough
to find the fix without opening the docs? Is there anything left that should stop 1.0?

Your 0.18 work is still uncommitted; leave commits to the user.
