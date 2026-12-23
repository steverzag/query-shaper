# Public endpoint checklist

Before an endpoint that takes a `QueryRequest` or a `TableRequest` faces anyone you don't trust, go through this list.
Each item links to the page that explains it. The [trust model](../concepts/trust-model.md) says why each is yours.

## Setup

- [ ] **The endpoint calls `IQueryShaper`**, never the trusted extension methods (`Where`, `OrderBy`, …) with request
      input. ([trust model](../concepts/trust-model.md#two-layers))
- [ ] **A preset for your database**, narrowed to your model: `o.QueryPreset = XPresets.Default.MappedOnly<AppDb>()`
      for queries the endpoint passes, and on each [store](report-builder.md#stores) for named sources. Without one, what the database can't run is a 500. ([providers](../reference/providers.md))
- [ ] **Sensitive members are hidden** in `o.SelectorPolicy`: password hashes, tokens, costs, personal data. Leaving
      them out of the DTO isn't enough: a filter can recover a value one character at a time. Prefer `Only<T>` for
      entities that grow. ([selector policies](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/selector-policies.md))
- [ ] **Per-caller rules**, if what a client may name depends on who it is: `AddScopedQueryShaper` or
      `IQueryShaperFactory`. ([rules per caller](rules-per-caller.md))

## Rows

- [ ] **Every source is scoped to the caller** (tenant, owner, soft delete), in the query you pass or the `AddSource`
      factory, and so is every relation that reads a function instead of a source.
- [ ] **Navigations out of the scope are closed**: a global query filter (`HasQueryFilter`) on the related entities, or
      the navigations hidden in the policy. Otherwise `Category.Products.Price|Average()` reaches other tenants'
      rows. ([trust model](../concepts/trust-model.md#where-the-promise-stops))
- [ ] **No cursor paging over sensitive order values**: a cursor carries the last row's order values and key, readable
      by whoever holds it. ([cursor paging](cursor-paging.md))

## Cost

- [ ] **A command timeout** on the database (`CommandTimeout`).
- [ ] **Rate limiting** on the endpoint (`AddRateLimiter`).
- [ ] **A body size limit** that fits the endpoint (Kestrel's `MaxRequestBodySize`, 30 MB by default).
- [ ] **Limits you've reviewed**: the defaults are for a typical grid; lower `MaxPageSize`, `MaxFilters` or
      `MaxJoins` where an endpoint needs less, and leave `MaxBlendSides` at 0 unless the endpoint blends.
      ([options and limits](../reference/options-and-limits.md))
- [ ] **Costly members and functions hidden**, if a role shouldn't run them: a large text column, an aggregate over a
      big collection (`Hide`, `ExceptFunctions`).

## Errors

- [ ] **`QueryRequestException` becomes a 400** with `Path` and `Detail`, and `JsonException` from binding a 400 too.
      Everything else stays a 500. ([errors](../concepts/errors.md))
- [ ] **Logs keep the `InnerException`**; the client gets only `Path` and `Detail`.
- [ ] **You can see slow and rejected reads**: listen to the trace and the metric. ([observability](observability.md))
- [ ] **If your model's names are sensitive**, send `Path` and a message of your own instead of `Detail`: messages
      name types and properties.

## Extensions

- [ ] **Every function you registered is safe on client input**, or hidden from clients with `ExceptFunctions`.
- [ ] **Searches are configured from lookups**, not expressions, so the policy applies to them.
