# What is cached

QueryShaper parses and binds every request again: it keeps no cache of parsed requests, selectors or plans. Parsing is
cheap next to a database round trip, and a cache keyed by what a client sends could be grown without bound by a client
sending endless distinct requests.

## What the libraries cache

Only what the app defines, never what a client sends:

- per **type**: its properties, the reflection the expressions need, the null-propagation facts;
- per **registration**: the function tables, the catalog's descriptors, the sorted registry;
- the **configuration**: maps, searches, default orders, stores with their sources, relations and presets.

None of these grows with requests. Each is filled once, the first time a type or a function is used.

## What EF Core caches

EF Core caches each compiled query by the shape of its expression, and bounds that cache itself. The libraries keep
the shapes few by sending client values as **parameters**, not constants:

- a filter value, a list, the search text, a literal in a condition, a literal variable, a cursor's values: all
  parameters. `Price > 137` and `Price > 138` share one compiled query and one database plan.
- a test in the provider kit (`ParameterProviderTests`) sends each kind of request twice with different values and
  checks that the SQL is the same, with neither value in it.

Some shapes change with a value, on purpose:

- **Function arguments and literals outside a condition** stay constants (`Round(Price, 2)`: some databases need the
  `2` inline), and so do date literals (`DateTime("…")`), even in a condition.
- **Page 1** (no offset) and **page 2** (an offset equal to the size, which EF folds into one parameter) are shapes of
  their own; from page 3 on, one shape.
- **Decimals on SQL Server** are written into the query (`SqlServerPresets.Default`), since SQL Server would round a
  `decimal` parameter to two places. Each distinct decimal value compiles its own query; EF's cache bounds them.
- **Lists of `TimeOnly` and `DateTimeOffset`** are written into the query, for correctness on SQLite, whose preset refuses the `DateTimeOffset` ones.

## What's yours

Caching results or descriptions (a field list a UI asks for on every page load) is the app's: the libraries don't know
when your data or your rules change. A description depends only on the type, the policy and the configuration, so it's
safe to cache per role.
