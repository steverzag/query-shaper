# Shapely Lens: move to `0.14.0-preview`

Your findings R1–R5 and R11–R17 against `0.13.0-preview` have all shipped. Published on nuget.org 2026-12-08:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.10.1-preview` |
| Steverzag.QueryShaper | `0.14.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.14.0-preview` |

QueryShaper and the EF add-on now target `net10.0` only and depend on EF Core / `Microsoft.Extensions.*` `10.0.15`,
which you already run. Changelogs: `src/*/CHANGELOG.md` in the library repo (upgrade notes under QueryShaper
`[0.14.0-preview]`).

## 1. Upgrade, then the regression check

1. Bump the three packages in `Directory.Packages.props`. Change nothing else yet.
2. Build. Two breaking changes may touch you:
   - A bad describe `depth` (negative, above 5, or 0 with no `from`) is now a `QueryRequestException` at path `depth`
     (a 400), where it was an `ArgumentOutOfRangeException`. If you catch the old type or map it to a 400 yourself,
     drop that. `QueryShaperOptions.MaxDescribeDepth` (default 5) raises the cap.
   - Nothing else in the C# API breaks; new interface members have default bodies.
3. Re-run the 22 saved reports. Expect identical counts and checksums. Report any difference as a finding.
4. Re-run your tests and `.http` files and report the totals.

## 2. Adopt what was built for you

Each item names its finding. Use the docs (`docs/query-shaper.md`) and say where they fell short.

- **R16, `AddScopedQueryShaper`.** Replace `ReportShaper` with
  `services.AddScopedQueryShaper<ReportContext>(sp => FilterFor(sp.GetRequiredService<CurrentUser>()))` after
  `AddQueryShaper<…>()`. Inject `IQueryShaper` into endpoints: it arrives with the role's member filter and bound to
  the request's context. An endpoint that must stay unbound (if any remain) can still use `IQueryShaperFactory`.
  Check that a hidden member (`Employee.Salary`) is still a 400 everywhere it was.
- **R11, relations and unions across contexts.** A relation, join or union branch that crosses `SalesDb` and
  `EventsDb` is now a 400 at the part that crosses, from validation and from a read. `SourceDatabases.CheckUnion`
  should be redundant: remove it and confirm the same requests are refused with a useful message.
- **R17, async source factories.** Move the region-scoped WebEvents to
  `.AddSource("WebEvents", async (ReportContext ctx, CancellationToken ct) => { …await…; return query; })`.
  It's read only through the async entry points (`TableAsync`, `CursorTableAsync`, `ValidateAsync`,
  `DescribeSourceAsync`, `CompleteAsync`); the sync ones throw for it. A relation can't target it (startup throws),
  so if a relation points at WebEvents, keep that one sync or tell us what you needed.
- **R4, cursor tables.** `CursorTableAsync(request)` for a per-row grid with no count; the primary key ends the order.
  Unions, row sets, blends, joins and `groupBy` are 400s there (page those by number).
- **R5, `depth: 0`.** Describes the field at `from` alone, with no `Fields`. Use it where the builder only needs a
  field's type and conditions.
- **R12, unions.** `DescribeSourceAsync` / `CompleteAsync` take a union data source; column types are documented
  under "A column's type" in Unions.
- **R13, joinable fields.** Call `ModelNavigations.NavigationsOf(options, salesDb)` (chained per model) and use
  `FieldDescription.Joinable` in the join picker. Joining `Customer.Contact` is now a 400 that says to read
  `Contact.Email`.
- **R14, limits.** `QueryLimits` carries `MaxRowSetColumns`, `MaxRowSetRows`, `MaxBlendSides`, `MaxBlendSideRows`,
  `MaxBlendRows` and `MaxDescribeDepth`; show them in the builder instead of hard-coding.
- **R15, row sets and blends.** `DescribeSourceAsync` on a row set or blend takes any selector as `from`
  (`Spend|ParseDecimal()`, `s.Spend / o.Orders`), and `QueryDescription.Kind` (`Source`, `Union`, `RowSet`, `Blend`)
  labels what's described. The Parse functions now sit in the Conversion category.
- **R1–R3** were docs only; nothing to change.

## 3. Report back

Follow the usual format in `docs/FINDINGS.md`: what held, any regressions, new findings numbered from R18. Include
the 22-report result, the test and `.http` totals, and a line per adopted item (kept, dropped, or why not).
