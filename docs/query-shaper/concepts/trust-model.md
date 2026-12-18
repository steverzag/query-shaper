# Trust model

What QueryShaper and PropertySelectors promise about input from clients, and where the promise stops on purpose. Read
this before an endpoint faces anyone you don't trust; the [public endpoint checklist](../guides/public-endpoint-checklist.md)
turns it into steps.

## Who is trusted

**Your code and your configuration are trusted. Nothing in a request is.** A client controls which fields a request
filters, orders and groups by, the conditions and values, the search text, the variables, the columns and the page. It
doesn't control the source query the endpoint passes, the sources it registered, the configured search, the maps, the
policy, the preset or the options.

## Two layers

QueryShaper has two public layers, and only one of them checks:

- **`IQueryShaper`** is for client requests. It validates everything, reports where a request is wrong, applies the
  policy, the preset and the limits. Register it with `AddQueryShaper` and inject it.
- **The extension methods** in `Steverzag.QueryShaper.Linq` (`Where`, `WhereSearch`, `OrderBy`, `GroupBy`, `Having`,
  `SelectValues`, `Paginate`, `CursorPaginate`) are for input your code builds. They need no dependency injection, and
  they have no options, no policy and no limits. **Don't pass client input to them**: that skips what `IQueryShaper`
  checks. They're kept out of the root namespace so an endpoint that imports only `Steverzag.QueryShaper` isn't offered
  them.

Likewise in PropertySelectors: `policy.Parse<T>(text)` checks a policy; a plain conversion
(`PropertySelector<T> s = text`) checks only the grammar and the [limits](https://github.com/steverzag/property-selectors/blob/main/docs/property-selectors/reference/errors-and-limits.md#limits).

## What the libraries promise for client input

Through `IQueryShaper`, configured with a preset for your database:

1. **Only what the policy allows is reachable**, on every path client input takes: filters, orders, columns, keys,
   `having`, variables, function arguments, joins, relations, completion and descriptions.
2. **A hidden member reads as a missing one**: the same message, position and token as a name that doesn't exist, and
   no case hint that points at it. The real reason is in the `InnerException`, for your logs.
3. **The limits hold**: request size, list size, value and search length, selector length and depth, page size,
   columns, keys, joins, blend rows. See [options and limits](../reference/options-and-limits.md).
4. **No SQL text is built from a request.** Selectors become expression trees, only registered functions can be
   called, and client values are query parameters (or, for a type the preset names, constants EF writes itself).
5. **Only the libraries' messages reach a client.** A .NET exception's own text never reaches `Detail`, so it can't
   carry a stack frame, a type's full name or your data.
6. **With a preset, a request runs right or is a 400.** What the database can't run, or runs wrong, is refused before
   the query is sent.

## Where the promise stops

These are on purpose; each is yours.

- **Row-level access.** QueryShaper has no notion of who is asking. Scope each source to the caller (tenant, owner, soft
  delete) in the query you pass, in the `AddSource` factory, or in a relation's own function: `shaper.PageAsync(db.Orders.Where(o => o.TenantId ==
  tenant), request, ct)`. A request's `Or` can't widen that scope: its filters are added after yours.
- **Navigations leave the scope.** A `Where` on the source limits the root rows only. A client can walk from an
  in-scope row to rows outside it and filter, order or aggregate over them: with `db.Products.Where(p => p.VendorId ==
  me)`, `Category.Products.Price|Average()` is the competitors' average price, and ordering by such a value leaks it
  without returning it. EF Core's global query filters (`HasQueryFilter`) apply inside navigations, so a tenant filter
  there closes this. Otherwise hide every navigation that leads out of the scope in your policy
  (`Hide<Category>(c => c.Products)`, or an `Only<T>` allow-list).
- **Hiding from the DTO isn't hiding.** A filter or an order reveals values without returning them: `PasswordHash`
  `StartsWith` `"a"`, then `"ab"`, recovers it one character at a time. Hide such members in the policy. An allow-list
  (`Only<T>`) is safer than a deny-list for entities that grow.
- **Query cost.** A valid request can still be expensive: a string condition on an unindexed column, an aggregate over
  a collection navigation (a correlated subquery), a function that stops the database from using an index. Set a
  command timeout and rate limits; hide what's costly in the policy.
- **Custom functions** registered in the main registry can be used by every client. Register only functions that are
  safe on client input.
- **A search written as an expression** (`ConfigureSearch<T>((x, s) => …)`) can read anything, so the shaper can't
  tell what it reveals. A search configured from lookups looks only in the lookups the caller's policy allows.
- **Maps aren't filtered.** A DTO map is server configuration; map each role to its own DTO to drop a member from the
  output.
- **Cursors aren't secret.** A cursor is base64 of JSON with the last row's order values, the default order's and the
  primary key's included, whatever the policy hides. Editing one only moves where the page starts. Don't page by cursor
  over a field whose values are sensitive.
- **Messages name your model.** They name types, properties and functions ("Property 'Missing' was not found on type
  'Product'."). If your entity names are sensitive, return `Path` and a message of your own instead of `Detail`.
- **HTTP** is the host's: turning exceptions into responses, body size, timeouts, rate limits.

## Rules per caller

When what a client may name depends on who it is (a role, a tenant), give each request its own policy on top of the
global one; a member must pass both. See [rules per caller](../guides/rules-per-caller.md).
