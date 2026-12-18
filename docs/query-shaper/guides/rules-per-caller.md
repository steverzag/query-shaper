# Rules per caller

`QueryShaperOptions.SelectorPolicy` is one set of rules for every caller. When what a client may name depends on who it
is (a role, a tenant), give each request a policy of its own on top of it.

## One endpoint: the factory

`AddQueryShaper` also registers `IQueryShaperFactory`. Create a shaper for the request:

```csharp
// startup: the rules every caller shares
builder.Services.AddQueryShaper<AppQueryShaperConfig>(o => o.QueryPreset = PostgreSqlPresets.Default.MappedOnly<AppDb>());

// what vendors may not reach
static readonly SelectorPolicy Vendor = SelectorPolicy.All
    .Hide<Product>(p => p.CostPrice)
    .Hide<Customer>(c => c.Email, c => c.Phone)
    .Hide<Category>(c => c.Products);

app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaperFactory shapers, ClaimsPrincipal user,
    CancellationToken ct) =>
{
    var shaper = shapers.Create(user.IsInRole("admin") ? SelectorPolicy.All : Vendor);
    return shaper.PageAsync<Product, ProductRow>(db.Products, request, ct);
});
```

- **The policy adds to the global one.** A member must pass both, and the preset, so a per-caller policy can only hide
  more. `Create(SelectorPolicy.All)` is the same as the injected `IQueryShaper`.
- **Everything else is shared:** options, caps, maps, searches and default orders.
- **It covers everything a client names:** filters, orders, columns, keys, `having`, variables, joins, relations, the
  configured search's lookups (a hidden one is skipped), descriptions and completion. The maps aren't filtered: for
  output, map each role to its own DTO.
- Creating a shaper is cheap. Create one per request; cache one per role only if the policies are fixed.

## Several endpoints: register it once

`Create` in every endpoint works until an endpoint injects `IQueryShaper` instead: it runs with the global policy
only, and nothing fails. `AddScopedQueryShaper` makes the injected `IQueryShaper` the request's own, so every endpoint
gets the caller's policy:

```csharp
builder.Services
    .AddQueryShaper<ReportConfig>()   // its stores have their presets
    .AddScopedQueryShaper<ReportContext>(sp => RolePolicies.For(sp.GetRequiredService<CurrentUser>()));

app.MapPost("/reports/table", (TableRequest request, IQueryShaper shaper, CancellationToken ct) =>
    shaper.TableAsync(request, ct));   // the caller's policy, bound to the request's ReportContext
```

- **`AddScopedQueryShaper<TContext>(policy)`** also binds the shaper to the request's `TContext` (resolved from the
  request's services), so endpoints read [named sources](report-builder.md#named-sources) without `WithContext`.
  **`AddScopedQueryShaper(policy)`** only adds the policy.
- Call it after `AddQueryShaper` (before it, it throws). It replaces the singleton registration;
  `IQueryShaperFactory` stays, for code that wants another policy.
- A singleton that injects `IQueryShaper` can't use the scoped one: with scope validation on (the default in
  Development) the app fails at startup, naming it. Inject the factory there.
- **Binding changes what a typed endpoint accepts.** Bound to a store's database, a shaper checks a query the endpoint
  passes against that store's preset and offers its relations
  ([which store](report-builder.md#a-query-of-your-own-in-a-store)). Use the unbound form, or the factory, where an
  endpoint shouldn't offer them.
- **Cost:** a few microseconds a request, against a database round trip in milliseconds.

## Writing the policies

A policy is PropertySelectors' `SelectorPolicy`; [selector policies](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/guides/selector-policies.md)
covers what it can say. For an entity that grows, prefer an allow-list (`Only<T>`) to a deny-list: a property added
later stays hidden until you allow it. Hide navigations that lead out of the caller's scope (see the
[trust model](../concepts/trust-model.md#where-the-promise-stops)), and functions a role shouldn't run
(`ExceptFunctions`).
