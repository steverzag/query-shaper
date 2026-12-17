# Shapely Shop: move to `0.18.0-preview`

Probably the last preview before 1.0. It has the fixes from your `0.17.0-preview` report (N24, N25, N26) and one big change to
the configuration: named sources and relations live in a store. Published on nuget.org 2026-12-16:

| Package | Version |
|---|---|
| Steverzag.PropertySelectors | `0.14.0-preview` |
| Steverzag.QueryShaper | `0.18.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore | `0.18.0-preview` |
| Steverzag.QueryShaper.EntityFrameworkCore.PostgreSql | `0.18.0-preview` |

Still `net10.0`, EF Core `10.0.15`, Npgsql provider `10.0.4` or later. Detail: the changelogs' `[0.14.0-preview]` /
`[0.18.0-preview]` entries, decisions 144–148 in `docs/decisions.md`, and the "Stores" section of
`docs/upgrading-to-1.0.md`.

## 1. Upgrade

These steps were tried on a throwaway copy of the shop: it built, and all 124 tests passed. The `.http` files weren't run.

1. Bump the four packages in `Directory.Packages.props`.
2. **Move the nine sources and three relations into a store** in `ShopQueryShaperConfig` (decision 144). The store's database
   is your `ShopReportContext`, so the vendor scoping in `Rows<T>` stays as it is:

   ```csharp
   .Store("Shop", (ShopReportContext c) => c, PostgreSqlPresets.Default.MappedOnly<AppDbContext>(), s => s
       .AddSource("OrderLines", c => c.Rows<OrderLine>(v => l => l.Order.VendorId == v))
       .AddSource("Orders", c => c.Rows<Order>(v => o => o.VendorId == v), out var orders)
       .AddSource("Products", c => c.Rows<Product>(v => p => p.VendorId == v))
       .AddSource("Reviews", c => c.Rows<ProductReview>(v => r => r.Product.VendorId == v), out var reviews)
       .AddSource("Customers", c => c.Rows<Customer>(v => cu => cu.Orders.Any(o => o.VendorId == v)))
       .AddSource("Shipments", c => c.Rows<Shipment>(v => x => x.Order.VendorId == v))
       .AddSource("Returns", c => c.Rows<Return>(v => r => r.Order.VendorId == v), out var returns)
       .AddSource("Categories", c => c.Rows<Category>(_ => _ => true))
       .AddSource("Vendors", c => c.Rows<Vendor>(v => x => x.Id == v))
       .AddRelationMany("Purchases", orders, (Customer c) => c.Id, o => o.CustomerId)
       .AddRelationMany("Reviews", reviews, (Customer c) => c.Id, r => r.CustomerId)
       .AddRelationMany("Returns", returns, (Customer c) => c.Id, r => r.Order.CustomerId))
   ```

   Maps, searches, default orders and the row sets stay on the builder. "Shop" shows as `Store` in source descriptions.
3. **Keep `o.QueryPreset`**, with the same preset. Named sources no longer use it, but your unbound shaper does: the aggregate
   report passes its own query to `shapers.For(caller)`. The grids use `shapers.For(caller, context)`, which is bound to the
   store's database, so they get the store's preset and relations.
4. **Remove the `GetRequiredService<IQueryShaperFactory>()` line from `Program.cs`** (your N24). The host itself now stops when
   the configuration is wrong (decision 145).

Nothing else should need a change: the shop calls none of the methods whose arguments moved.

## 2. Your findings

- **N24:** a wrong map, default order or option stops the host when it starts. Break one on purpose and confirm that the app
  doesn't start, so `/health` never answers.
- **N25:** `Round`'s digits must be in C#'s range everywhere: 0–28 for a `decimal`, 0–15 for the rest (decision 146).
  `Subtotal|Round(-1)`, which worked in SQL, is now a 400 too. For tens: `(Subtotal / 10)|Round() * 10`.
- **N26:** a map or default order that reads a hidden member now says so: "Property 'CostPrice' on 'Product' is not allowed. The
  preset hides it." A client still reads "was not found", so it can't learn what exists (decision 147).
- **Wish 2 (a hint when blends are off):** still docs only. `MaxBlendSides` is in the options reference, the report builder guide
  and the upgrade guide.

## 3. New, if it's useful to the report builder

- `DescribeSource(name, from, depth, grouped: true)` gives a `having` field its type and conditions, and completion offers
  `Count()` and `Sum(` at the start of a grouped selector.
- `CompleteAsync` and `DescribeSource` take the request's `let`, so `:total|` can be completed and described.
- `AddFunction` registers a function of your own as a C# lambda, with a version per database where one is needed (decision 148).

Adopt them only where they replace something the shop does by hand.

## 4. Regression check

Re-run the tests, the `.http` files and the saved views. Expect the same rows. Look closely at the **vendor** side: a vendor must
still see only their own rows through every source, relation and lookup, since all the scoping moved into the store.

## 5. Report back

Under "Against `0.18.0-preview`" in `docs/FINDINGS.md`: what you had to change and whether the guide told you, the test and
`.http` totals, regressions, and new findings numbered from N27. Also:

- Is it clear from the guide why the shop needs both the store's preset and `o.QueryPreset`?
- Is there anything that should stop 1.0?
