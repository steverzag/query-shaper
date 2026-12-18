# Decision log

Short records of architecture decisions. Add new entries at the bottom; never rewrite old ones.
Supersede them with a new entry instead.

---

### 001: PropertySelectors has zero external dependencies
**Status:** accepted
**Why:** it is the foundation library. Any dependency it takes is forced on every consumer and on DataWorker.

### 002: DataWorker depends on PropertySelectors, never the reverse
**Status:** accepted
**Why:** this keeps the selector language reusable outside of data fetching (mapping, reporting, UI metadata).

### 003: Function dispatch through an attribute-based `SelectorRegistry` (2026-07-19)
**Status:** accepted
**Context:** string → selector resolution used hardcoded switches in the implicit operators.
**Decision:** each function selector carries `[SelectorToken(...)]` and is discovered by assembly scan.
External assemblies call `RegisterAssembly`. Instantiation uses compiled factory delegates cached per closed type.
`[ModuleInitializer]` registration was evaluated and dropped.
**Not covered:** arithmetic, value literals and plain paths keep hardcoded dispatch on purpose. They work on
different axes (structural grammar, ordered fallbacks, terminal default).
**Future:** a source generator is the eventual answer for trimming/AOT.

### 004: The repository is a lab, and libraries are carved out of it
**Status:** accepted (2026-11-22)
**Decision:** `Data/`, the sandbox app and benchmarks stay here and are never packed. Library code moves to
`src/` (roadmap Phase 1).

### 005: Package naming uses the author prefix `Steverzag.` (2026-11-22)
**Status:** accepted
**Context:** the two libraries are separate products. A shared product prefix (e.g. `Refinery.Selectors` /
`Refinery.Query`) would wrongly present them as one product family.
**Decision:** use the author prefix `Steverzag.`, following the NuGet convention that package ID = assembly name = root namespace:
- `Steverzag.PropertySelectors`
- `Steverzag.QueryShaper`, with integrations as suffixes, e.g. `Steverzag.QueryShaper.EntityFrameworkCore`

**Follow-ups:**
- ~~Choose the query product name~~: **QueryShaper** (2026-11-22).
- ~~Decide the prefix casing~~: **PascalCase, `Steverzag.`** (2026-11-22).
- Check that the IDs are available on nuget.org.
- Request ID-prefix reservation once the first package is published.

**Casing:** NuGet IDs are case-insensitive, but the first publish fixes how the ID is displayed. The .NET namespace
convention is PascalCase (`Steverzag.PropertySelectors`). Lowercase `steverzag.` matches the GitHub handle but
breaks that convention, which is why PascalCase was chosen.
**Revisit:** a product may move to a standalone brand at 1.0 if it outgrows the prefix (deprecate the old ID and
point it to the new one).

### 006: EF Core lives in a separate add-on package (2026-11-22)
**Status:** accepted
**Decision:** `Steverzag.QueryShaper` depends only on `IQueryable` (plus DI abstractions). EF Core-specific code goes in
`Steverzag.QueryShaper.EntityFrameworkCore`, which today holds only `PaginateAsync`. Add-on extension methods share
the core's namespaces (e.g. `Steverzag.QueryShaper.Pagination`), so consumers need no extra `using`.
**Why:** this keeps the core usable with any LINQ provider, and keeps EF Core version churn out of the core package.

### 007: Filter nodes combine strictly left to right, with no precedence (2026-11-22)
**Status:** accepted
**Context:** each `FilterNode` carries its own `And`/`Or` connector. `A`, `Or B`, `And C` can be read
left to right as `(A or B) and C`, or with SQL/C# precedence (AND before OR) as `A or (B and C)`.
**Decision:** keep left to right, which is how the code was built. Each node's connector joins it to everything
before it, and the first node's connector is ignored. A node with child `Filters` is a group (parentheses), and
groups are how a client overrides the order. The rules are documented in `query-shaper.md` → "Combining filters" and
pinned by `FilterNodeLogicTests`.
**Considered:** AND-before-OR precedence, which matches what readers of the JSON expect from SQL/C#. It was rejected
in favour of the as-built "running total" model, which maps directly onto a row-by-row filter-builder UI.
**Consequence:** the docs must state the rule clearly, because it differs from SQL.
**Follow-up (2026-11-22):** when QueryShaper gets its configuration approach, add a switch between this behaviour and
AND-before-OR precedence. Proposed name: `FilterEvaluationOrder { LeftToRight, AndBeforeOr }`, defaulting to `LeftToRight`.
**Follow-up deferred (2026-11-27):** the switch is not part of `0.1.0-preview`. Reasons:
- It isn't a gate. With `LeftToRight` as the default, adding the switch later is purely additive, so nothing breaks.
- The rule is documented, and groups already express every SQL-style reading (`A`, `Or GroupNode [B, And C]`).
- A server-wide switch would make the same JSON mean different things on different servers, and a client can't
  tell from the request which reading applies. That needs its own design, not a quick option.

If it is picked up, settle these first:
- Where the default lives: `QueryShaperOptions`, next to the other settings (041.8), not `IQueryShaper`.
- An optional parameter on the public extension methods (`ApplyLogicsFilter`, `ApplyFilters`), which never see the
  options.
- Whether a request may state its own order (a `QueryRequest` field), which makes requests self-describing but adds
  to the wire contract.

Building it: split the list at each `Or`, AND the nodes within each run, then OR the runs together. Groups use the
same rule inside. Run `FilterNodeLogicTests` under both modes; only the ordering tests should differ. Tracked in
ROADMAP Phase 6.

### 008: How filter values are interpreted (2026-11-22)
**Status:** accepted; implemented (2026-11-23)
**Context:** the Phase 2 tests pinned several rules that were never chosen on purpose, and some disagree
with each other: single values accept any integer size but lists don't, and enum names work in lists but not
in `Equals`.
**Decision:**
1. **`IsEmpty` on a nullable number matches null or 0. Kept as is.** It follows the same rule as strings
   (null or `""`) and non-nullable numbers (0): "empty" means "no meaningful value", not just "null".
2. **Undefined enum values are rejected** with `FilterConditionAndValueNotSupportedException`
   (e.g. `Status = 99`). Exception: enums marked `[Flags]`, where combinations of defined values are valid.
3. **List values are converted safely to the target type.** `In`, `ContainsAny` and `ContainsAll` accept any
   numeric value that fits (e.g. a `long` for an `int` property), with overflow checks. Values that don't fit, or
   aren't numeric, still throw. This matches single values, which already accept any integer size. Converting
   JSON-bound values (`JsonElement`) belongs to the Phase 4 request contract.
4. **Enum names are accepted everywhere** (`Equals`/`NotEquals` as well as lists), in addition to underlying numbers.
**Cleanups that come with it:**
- Bad enum or null input throws `FilterConditionAndValueNotSupportedException`, not a plain `System.Exception`.
- `ApplyLogicsFilter` no longer writes every expression to `Console`.

### 009: Invalid requests are rejected up front, not silently reinterpreted (2026-11-22)
**Status:** accepted; implemented (2026-11-23). 5 via decision 011.
**Context:** the tests found inputs that are silently ignored, produce nonsense, or crash deep inside EF Core.
Requests come from untrusted clients (see the Phase 4 guard rails), so a clear error is safer than a guess.
**Decision:**
5. **A group node with its own condition is rejected.** If a `FilterNode` has child `Filters`, its
   `FieldSelector`/`FilterCondition`/`SearchValue` must be unset. Today they are silently ignored (see 007).
6. **Grouping with no keys is rejected** with `ArgumentException`. Today EF Core crashes while translating it.
   "Aggregate the whole table" may be added later as an explicit feature.
7. **Pagination arguments are validated.** Page < 1 or size < 1 throws `ArgumentOutOfRangeException`. Today
   page 0, size 0 and size −1 return nonsense, and size −1 returns every row on SQLite. `PaginatedList`
   also gains `TotalCount` and `PageSize`; adding them breaks nothing.
**Cleanup that comes with it:** more than 21 grouping keys throws a descriptive `ArgumentException`, not a bare
`ArgumentNullException` from `Expression.Bind`.

### 010: Mapper and base search fail at configuration time, not silently at query time (2026-11-22)
**Status:** accepted; implemented (2026-11-23)
**Decision:**
8. **A non-blank base search on a type with no configuration throws** `InvalidOperationException`, the same as
   `GetSearchPredicate` already does. Today the query is returned unfiltered, which hides a misconfiguration.
   A blank search still leaves the query unchanged.
9. **Mapping a nullable source into a non-nullable destination is rejected when the map is registered**
   (e.g. `int?` → `int`). The error suggests making the destination nullable. Today the map registers fine and
   then fails on the first row with a null.
10. **The same-name rule stays case-sensitive. Kept as is.** These are C# property names, and ignoring case could
    match two properties.

### 011: A filter node is either a condition or a group (2026-11-23)
**Status:** accepted; implemented (2026-11-23)
**Context:** `FilterNode` carried a condition (`FieldSelector`, `FilterCondition`, `SearchValue`) and child `Filters`
on one type. Decision 009.5 then needed a runtime check that a group sets no condition, and that check couldn't see
`FilterCondition.Equals`, the enum's default. `FieldSelector` was `= null!`, so a condition without a field failed
deep inside `CreateMemberAccess`. A node with an empty `Filters` list silently became a plain filter.
**Decision:** `FilterNode` is an abstract record with exactly two kinds: `ConditionNode` (required `FieldSelector`,
plus `FilterCondition` and `SearchValue`) and `GroupNode` (required, non-empty `Filters` with no nulls, copied).
`FilterLogicOption` stays on the base. The constructor is `private protected`, so no other assembly can add a node
kind (C# has no closed unions, so a `switch` over nodes still needs a default arm). The property names are unchanged;
renaming them is part of the Phase 4 API audit.
**Considered:** keeping one type and making `FilterCondition` nullable, which closes only the `Equals` gap.
**Consequence:** a breaking change, made while nothing is released. System.Text.Json can't bind `FilterNode` yet.
That was true before the split as well (`ValueResult2` and `PropertySelector` have no converters). The Phase 4
request contract adds a converter that tells the two kinds apart by shape: a node with `filters` is a group,
anything else is a condition, and a node with both is rejected. The JSON needs no `"type"` discriminator.

### 012: A page is a read-only list (2026-11-23)
**Status:** accepted; implemented (2026-11-23)
**Context:** `PaginatedList<T>` inherited from `List<T>`, so callers could `Add`, `Remove`, `Clear` or replace items,
and the page would then disagree with its own `TotalCount` and `TotalPages`. `List<T>` has no virtual members, so a
subclass can't guard them.
**Decision:** `PaginatedList<T>` is a `sealed` class that implements `IReadOnlyList<T>` over a private copy of the
items, with get-only paging properties. It stays a collection, so `foreach`, LINQ, `Count` and the indexer keep working.
**Considered:** not being a collection at all, with an `Items` property. That serializes with the paging properties
included, where a collection serializes as a bare JSON array. Rejected: callers that want the paging properties in a
response wrap the page in their own type, and the library doesn't impose a response shape.
**Consequence:** a breaking change for code that mutated the page or relied on it being a `List<T>`; none in this
repository did. `Count` is the number of items on the page; `TotalCount` is the number across all pages.

### 013: Single filter values follow the same rules as lists (2026-11-23)
**Status:** accepted; implemented (2026-11-23)
**Context:** writing down decision 008 found two inconsistencies. A single number had to be the same kind as the
property (`1` for a `double` property threw `InvalidCastException`), while lists converted any number that fits.
And a missing value (`SearchValue = null`) meant different things per type: strings and enums threw a filter error,
numbers, `bool` and `Guid` compared with the default (`Quantity = null` matched `Quantity = 0`), and dates threw a bare
`InvalidOperationException`.
**Decision:**
1. **A single number converts like a list value.** Any number that fits the property is accepted, with the same
   `ConvertNumber` rules: `1` for a `double` or `decimal`, `50.0` for an `int`. A fractional part, NaN, infinity or an
   out-of-range value for an integer property throws `FilterConditionAndValueNotSupportedException`. A non-number
   (a numeric string, `bool`) still throws `InvalidCastException`.
2. **A condition that compares with a value needs one, for every type.** `null` (or a `ValueResult2` holding null)
   with `Equals`, `NotEquals` or a comparison throws `FilterConditionAndValueNotSupportedException`. This also applies to
   nullable properties: to match nulls, use `IsEmpty`. A client that means 0 or `false` sends 0 or `false`.
**Consequence:** a behaviour change. Requests that relied on `null` meaning 0 or `false` now fail. Clients sending
JSON numbers no longer need to match the property's number kind. The seven numeric branches in `FilteringExtensions`
became one. 008.3's statement that lists "match single values" now holds.

### 014: Min, Max and Avg are nullable, so an empty collection gives null (2026-11-24)
**Status:** accepted; implemented (2026-11-24)
**Context:** over a collection of non-nullable values, `AGGR_MIN`, `AGGR_MAX` and `AGGR_AVG` declared a non-nullable
type (`int`, `double`). An empty collection broke that in two ways. In memory, `Enumerable.Min/Max/Average` threw
"Sequence contains no elements". In SQL the aggregate is `NULL`, so mapping it into an `int` property registered fine
and then failed when EF materialized the row ("Nullable object must have a value"). `ApplySelect` and ordering already
worked, because they box the value or let SQL sort `NULL`.
**Decision:** lift a non-nullable value element to its nullable form before aggregating
(`x.Select(e => (int?)e).Max()`) and declare the nullable result type: `int` → `int?`, `DateTime` → `DateTime?`,
`AVG` of `int` → `double?`. An empty collection gives `null` in memory and in SQL. `AGGR_SUM` is unchanged: an
empty sum is 0 in memory, and EF Core wraps `SUM` in `COALESCE(…, 0)`. Reference elements (`string`) are unchanged;
their `Min`/`Max` already return `null`.
Rejected: turning an empty collection into `default(T)` (0 stars for a product with no reviews) is the kind of silent
reinterpretation that 009 and 013 removed.
**Consequence:** a breaking change in declared types. Code that reads these aggregates as non-nullable must use the
nullable type. Mapping rule 010.9 now rejects `MIN`/`MAX`/`AVG` into a non-nullable destination at registration,
instead of failing on the first row with an empty collection. Arithmetic on them stays nullable
(`Numbers|$FN_AGGR_MAX + 1` is `int?`).

### 015: `$FN_COALESCE` is a variadic function whose piped value is the first operand (2026-11-24)
**Status:** accepted; implemented (2026-11-24)
**Context:** since 014, `MIN`, `MAX` and `AVG` are nullable, so mapping `Reviews.Stars|$FN_AGGR_MAX` into an `int`
property is rejected at registration (010.9). The selector language had no way to say "or 0 if empty", so the only
workaround was an `int?` destination coalesced after the query. The same need shows up outside aggregates: "the last
update, or the creation date if there was none".
**Decision:**
1. **One token, `$FN_COALESCE`, written in the dependent form.** The piped value is the first operand, and the
   arguments are the fallbacks in order: `a|$FN_COALESCE(b, c, 0)` means `a ?? b ?? c ?? 0`.
   - `Reviews.Stars|$FN_AGGR_MAX|$FN_COALESCE(0)` → `p.Reviews.Select(r => (int?)r.Stars).Max() ?? 0`, declared `int`.
   - `LastUpdated|$FN_COALESCE(Created)` → `p.LastUpdated ?? p.Created`.
2. **Every argument is a selector.** A default is just a value selector (`0`, `"n/a"`, `$VAL_DATETIME:…`), and a
   fallback can be a property, a chain or a nested function. Arguments are resolved against the scope root, like the
   arguments of the instance string functions (`STR_CONTAINS`).
3. **Nullability.** Every operand except the last must be able to be null (`Nullable<>` or a reference type).
   Otherwise the selector is rejected, because the operands after it can never be reached. This includes a
   non-nullable piped value: `Quantity|$FN_COALESCE(0)` on an `int` is an error, not a no-op. C# rejects the same thing
   (CS0019), and a silent no-op would hide a wrong assumption about the field.
4. **Result type.** The underlying types are unified the way C#'s `??` does it. Numbers widen with
   `GetWiderNumericType` (`int? ?? long` → `long`, `decimal? ?? 0` → `decimal`). Other types must match exactly
   (`DateTime?` with `DateTime`, `string` with `string`). Anything else is rejected. The result is nullable if, and only
   if, the last operand is nullable, so `a ?? b` with both nullable stays nullable and 010.9 still rejects it into a
   non-nullable destination.
5. **Expression shape.** A right fold, `Coalesce(o0, Coalesce(o1, … on))`, with each operand converted to the unified
   type first. EF translates it to `COALESCE(a, COALESCE(b, 0))`, and in memory it short-circuits the same way.
6. **Collections are rejected** as operands (`Phones.Number|$FN_COALESCE(…)`): coalescing a sequence has no meaning.
7. **Delivery: literal defaults first, typed arguments later.** Function arguments are parsed as non-generic
   selectors, so a property fallback has no type until the expression is built. With a literal last operand (the
   main case) the declared type is exact when the selector is parsed. With a property fallback the declared type
   (`Type`) is `null` until the expression is built, except for a reference-type subject such as `string`, whose
   type can't change. 010.9 is unaffected, because the mapper checks the built expression's type. What the
   limitation does block is chaining a function after a value-type coalesce with a property fallback, in the generic
   form. Typed arguments (the root type passed down to argument parsing) are a separate roadmap item, shared with
   type-aware overload resolution.

**Considered:**
- **The static form, `$FN_COALESCE(a, b, 0)`.** It reads like SQL, but the dependent form is enough: it covers every
  case (each argument is a full selector, so `$FN_MATH_MAX(A|$FN_COALESCE(0), B)` works). It also fits the pipe, so a
  default goes after an aggregate without wrapping it in parentheses, and the subject's type comes from the chain.
  Allowing the static form at the head, as sugar for the same rule, is left open: it makes the token depend on its
  position, and the language has no consistent rule yet for when a function takes its subject from the pipe or from
  an argument (see 016).
- **A mapper-only `ForMember(…, defaultValue: 0)`.** Simpler, but it only helps mapping, not filters, ordering or
  `ApplySelect`.

**Consequence:** the caller writes the default explicitly, which fits 009, 013 and 014: they removed *silent*
defaults, not explicit ones. 010.9 accepts `…|$FN_COALESCE(0)` into a non-nullable destination. The function works
anywhere a selector does. It is the first variadic function: one overload for any count ≥ 1, instead of listing each
count by hand as `STR_CONCAT` does.

### 016: When a function takes its subject from the pipe or from an argument (2026-11-24)
**Status:** accepted and implemented (2026-11-24), as proposed below except §7 (revised) and §10 (deferred)
**Context:** a function can get the value it operates on in two ways:
- **Dependent:** the subject is the piped value, and the arguments are the extra inputs.
  `Name|$FN_STR_CONTAINS("x")` → `p.Name.Contains("x")`. The arguments are resolved against the scope root
  (`FindRootParameter`).
- **Static:** the subject is one of the arguments, and the function is usually the head of its chain.
  `$FN_MATH_ROUND(Price, 2)` → `Math.Round(p.Price, 2)`. The arguments are resolved against the target, which is the
  root when the function is the head of the chain.

There is no written rule for which a function uses. The functions as they stand:

| Form | Functions |
|---|---|
| Dependent | aggregation (`AGGR_*`), element (`ELM_*`), ordering (`ORDER_*`, `THEN_ORDER_*`), `STR_LENGTH`, `TOUPPER`, `TOLOWER`, `TRIM`, `TRIMSTART`, `TRIMEND`, `SUBSTRING`, `INDEXOF`, `REPLACE`, `CONTAINS`, `STARTSWITH`, `ENDSWITH`, and `COALESCE` (015) |
| Static | every `MATH_*`, `STR_CONCAT`, `STR_JOIN`, `STR_COMPARE`, `STR_ISNULLOREMPTY`, `STR_ISNULLORWHITESPACE`, `DT_ADD*` |
| No subject | `DT_NOW`, `DT_UTCNOW`, `DT_TODAY` |

The pattern behind it is "follow the shape of the .NET call": instance and extension methods are dependent, and
static methods are static. `DT_ADD*` breaks that pattern: `DateTime.AddDays` is an instance method, but
`$FN_DT_ADDDAYS(Created, 3)` takes its subject as an argument, while `Name|$FN_STR_TRIM` doesn't. A caller can't
predict the form from the function's name, and `Price|$FN_MATH_ROUND` and `Created|$FN_DT_ADDDAYS(3)` look valid but
are not supported.
**To decide:**
1. **The criterion.** Options: (a) follow .NET (then `DT_ADD*` becomes dependent); (b) follow the language's own
   rule: anything with a single natural subject is dependent, and only functions whose operands are symmetric are
   static (`CONCAT`, `MATH_MAX`, `MATH_POW`, `STR_COMPARE`); (c) support both forms for every function, with the rule
   from 015: in the dependent form the piped value is the first argument (`Price|$FN_MATH_ROUND(2)` ≡
   `$FN_MATH_ROUND(Price, 2)`).
2. **If both forms are allowed, how the parser tells them apart.** At the head of a chain the target is the root
   parameter, which must not become an operand. The selector needs to know whether it is the head; today it can't.
3. **Typing.** In the dependent form the subject's type comes from the chain, but the arguments' types are unknown
   when they're parsed. At the head of the chain the root type is known, so the arguments could be typed. Whatever
   is chosen should fit typed arguments and type-aware overload resolution.
4. **Migration.** Which existing functions change form, and whether the old form is kept as an alias until the
   grammar is frozen.

**Decision (proposed and accepted 2026-11-24):** option (c) in one direction only. Every function that has a subject accepts the piped
form. The static form stays where it exists today and is not added anywhere else.
1. **The rule: the piped value is the first argument.** This is 015's rule applied to every function.
   `Price|$FN_MATH_ROUND(2)` ≡ `$FN_MATH_ROUND(Price, 2)`, and `Created|$FN_DT_ADDDAYS(3)` ≡
   `$FN_DT_ADDDAYS(Created, 3)`. A caller who knows the static form knows the piped one: take the first argument
   out and put it in front of `|`. The two forms build the same expression.
2. **Which functions gain the piped form:** every function in the static row of the table that has a subject: all of
   `MATH_*`, `STR_CONCAT`, `STR_COMPARE`, `STR_ISNULLOREMPTY`, `STR_ISNULLORWHITESPACE` and `DT_ADD*`. Symmetric
   functions are included, even though they have no natural subject, because the rule is mechanical and needs no
   exceptions: `A|$FN_MATH_MAX(B)` is `Math.Max(A, B)`, and `First|$FN_STR_CONCAT(" ", Last)` is
   `string.Concat(First, " ", Last)`.
3. **Which functions reject the piped form:**
   - functions with no subject: `DT_NOW`, `DT_UTCNOW`, `DT_TODAY`;
   - the literal constructors `DT_DATETIME`, `DT_DATEONLY`, `DT_TIMEONLY` (017.5), whose argument must be a string
     literal;
   - `STR_JOIN`. Its first argument is the separator, so the mechanical rule would make `Tags|$FN_STR_JOIN(", ")`
     mean `string.Join(Tags, ", ")`. Rejected, not reordered: a special case would break the "take the first
     argument out" reading.

   The error says the function takes no piped value and shows its static form.
   - *Implemented as (2026-11-24):* the `[SelectorToken]` attribute declares each function's piped form with a
     `PipedForm` enum: `Target` (the default, the dependent functions), `FirstArgument` (§2) or `Rejected` (§3), plus
     an optional `PipedHint` sentence for the rejection message. External selectors default to `Target`, which is
     the behaviour they had before 016.
4. **Dependent functions do not gain a static form.** `$FN_STR_TRIM(Name)` stays invalid. At the head of a chain a
   dependent function takes the root as its subject, and QueryShaper relies on that (grouped `ApplySelect` writes
   `$FN_AGGR_COUNT` to count the group). With a static form as well, the head would be ambiguous for overloaded
   functions: on a `string` root, `$FN_STR_SUBSTRING(1, 2)` could be `root.Substring(1, 2)` or a subject `1` with
   start `2`. Telling them apart needs typed arguments and type-aware overload resolution. This direction can be
   reconsidered once both exist. The grammar freeze doesn't need it, because adding a form later breaks nothing.
5. **Arguments resolve against the scope root in both forms.** In the piped form only the subject comes from the
   pipe. The other arguments resolve the way a dependent function's arguments do (`FindRootParameter`):
   `Details|$FN_MATH_ROUND(Precision)` reads `p.Precision`, not `p.Details.Precision`. Today a static function chained
   after a `|` resolves its arguments against the piped value (`ExpressionUtils.CreateMemberAccess(target, …)`). No
   test covers that, and it disagrees with every dependent function, so it changes.
6. **How the parser tells the forms apart.** By position, not by argument count: a function that is not the first
   part of its chain is piped. The chain loops in both implicit operators already know this (`result is null`), and
   they pass it through `TryResolveGeneric`/`TryResolveNonGeneric`. A piped function gets a placeholder that stands
   for the piped value as argument 0, so the existing overloads match unchanged.
7. **Arguments are resolved by one shared helper, `ExpressionUtils.ResolveArgument`** (revised 2026-11-24 while
   implementing). The placeholder becomes the piped value, and every other argument resolves against the scope root
   recovered from the target with `FindRootParameter`, the way dependent functions already do it. The overload
   signature (`Func<Expression, Expression>`) is unchanged, and so are the function files. The static helpers resolve
   their arguments in only 8 places, all in the math, date and string `Implementations.cs`.
   - *Originally proposed:* a new overload signature that receives the piped value and the root separately, a
     one-line change in each of the 61 function files. Dropped because the helper does the same with 8 edits and no
     mutable state.
   - *Also rejected:* capturing the piped value in the base class for each build. It puts mutable state in records
     that may be cached and shared.
   - *Limit, shared with dependent functions:* the root is recovered from the target, so it is lost when the target
     doesn't come from a parameter. In `$FN_DT_NOW|$FN_DT_ADDDAYS(Days)`, `Days` is looked up on `DateTime`.
     Passing the real root down through `PropertyAccess` would fix both kinds, but it is a larger change.
8. **Typing.** In the generic form the subject's type is the piped type (`currentIterationType`), which is known when
   the selector is parsed. So `Created|$FN_DT_ADDDAYS(3)` declares its real type (`DateOnly`, `DateTimeOffset`)
   right away. The static form still waits on typed arguments for that.
9. **`ToString()` writes the form that was parsed.** Both forms are canonical, and the text round-trips as written.
   Normalizing to one form would rewrite what a caller saved, for no gain.
10. **The metadata tree** shows the piped form on every function that accepts it, so a UI can offer
    `Price → Round` the same way it offers `Name → Trim`.
    - *Deferred (2026-11-24):* the metadata tree lists only properties, not functions, so there is nothing yet to
      add the piped form to. Moved to the Phase 4 item "Function metadata for UIs", which includes it.
    - *Done (2026-11-26, decision 035):* the piped form comes from `FunctionCatalog.After(type)`, not from the tree.
11. **The new date functions follow the same rule.** The parts (`DT_YEAR` …) and truncations (`DT_DATE` …) have
    one natural subject, so they are written piped first, `Created|$FN_DT_YEAR`, with the static form
    `$FN_DT_YEAR(Created)` as well, matching `DT_ADD*`. Two-date differences are symmetric, like `MATH_MAX`.

**Considered:**
- **(a) Follow .NET.** It's predictable for .NET developers, but `DT_ADD*` would have to move to the dependent form,
  breaking `$FN_DT_ADDDAYS(Created, 3)`. And `Math.Round` stays static, so `Price|$FN_MATH_ROUND` would still fail.
  The caller still needs to know where each .NET method lives.
- **(b) Dependent for anything with one natural subject.** It reads best, but it moves most of `MATH_*` and
  `DT_ADD*` to a new form, and "natural subject" is a judgement call the caller has to share (`MATH_POW`? `MATH_LOG`
  with a base?).
- **(c) in both directions.** It gives the most freedom, but it needs typed arguments to resolve the head ambiguity
  (§4), so the grammar freeze would wait on that work. It can be added later without breaking anything.

**Consequence:** a caller can write every function with a subject left to right: `Price|$FN_MATH_ROUND(2)`,
`Created|$FN_DT_ADDDAYS(3)`, `Reviews.Stars|$FN_AGGR_MAX|$FN_COALESCE(0)`. Nothing that parses today stops parsing,
except a static function chained after a `|` that relied on resolving its arguments against the piped value (§5),
which no test covers. Work: the piped flag through the registry, the placeholder argument, a shared argument
resolver in the static helpers (§7), `ToString()` and the metadata tree, and tests for each function in both forms,
generic and non-generic. It does not depend on typed function arguments.

### 017: Literals are written plainly; `$VAL_*:` specifiers are removed (2026-11-24)
**Status:** accepted; implemented (2026-11-24)
**Context:** a literal can be written in two ways. The original form is a specifier, `$VAL_INT:5` or
`$VAL_DATETIME:2024-01-01T00:00:00`. Bare literals (`5`, `1.5`, `true`, `"text"`) came later, and the two now coexist.
Fixing `ToString()` (Phase 3) showed what the specifier form costs:
- **Its value has no end marker.** Everything after `$VAL_X:` belongs to the literal, so `$VAL_INT:10 - A` is read
  as the int `10 - A`, and `-(A - $VAL_INT:10) / 2` fails the same way. As a function argument it can't contain a
  comma or parentheses. Every place that scans structure (the pre-scan, the argument splitter, the arithmetic
  tokenizer) would need its own rule for where the value ends.
- **Two forms with different rules.** `$VAL_` values are read with the invariant culture, while bare numbers are read
  with the current culture. So `A * 1.5` means `A * 15` on a machine set to es-ES, but `A * $VAL_DOUBLE:1.5` doesn't.

Nothing outside PropertySelectors uses the specifiers (QueryShaper and the metadata tree don't), and nothing has
shipped, so removing them costs only work, not compatibility.

Specifiers really give only two things: an explicit type, and a value that may hold any character. Everything else is
better done by bare literals, except dates and times. They can't be written bare: `2024-01-01` reads as subtraction,
and a date-time and a date-only value would look the same.

**Decision:**
1. **Numbers are bare and read with the invariant culture.** An integer is `int` if it fits and `long` otherwise, as
   in C#. A number with a `.` or an exponent is `double`. Suffixes pick other types: `L` for `long`, `m` for
   `decimal`. `long` and `decimal` literals are new.
2. **A minus sign directly in front of a number is part of the literal** wherever a unary minus could stand:
   `A * -2` holds the int `-2`. Today it becomes a negation, which is typed `double` like all arithmetic. A minus
   before anything else (`-A`, `-(A + B)`) is still negation.
3. **Booleans are `true` and `false`.** Parsing stays case-insensitive, as today. `ToString()` writes lowercase.
4. **Strings are quoted, and a `"` inside is doubled**: `"say ""hi"""` is `say "hi"`. The scanners that skip quoted
   text need no change: a doubled quote closes the literal and reopens it at once, so the characters inside stay
   skipped. Only the literal's value has to turn `""` into `"`.
5. **Dates and times are constructor functions taking one quoted string**: `$FN_DT_DATETIME("2024-01-01T08:30:00")`,
   `$FN_DT_DATEONLY("2024-01-01")` and `$FN_DT_TIMEONLY("08:30")`. They are named after the .NET types, not
   `DT_DATE`/`DT_TIME`, so that those names stay free for the parts of a date (§9: `DT_DATE` as `DateTime.Date`). The
   string is read with the invariant culture, and a date-time keeps its kind (`DateTimeStyles.RoundtripKind`: a
   trailing `Z` stays UTC instead of being converted to local time). The argument must be a string literal, and it is
   checked when the selector is parsed, so a bad date fails then and not when the expression is built. The result is
   a constant, like any other literal.
6. **`$VAL_*:` is removed, with no alias.** That means `ValueStart`, `ValuePrefix`, the seven value specifiers, and
   the code paths that treat a `$VAL_` value as opaque. `SpecifierStart` and the non-generic parser's unused specifier
   branch go too, which settles D5.
7. **`ToString()` writes these forms** (§1–5). Every literal then reparses wherever it stands, which closes the
   round-trip gap that the `ToString()` fix left open for doubles and dates.
8. **The library formats literals for callers.** A public helper (name to be chosen, e.g.
   `SelectorLiteral.Format(object)`) turns a .NET value into its literal text, so .NET code that builds selectors never
   writes quoting or date formatting by hand. `ToString()` uses the same code.
9. **Dates and times are a function family, and the goal is a broad catalog.** The three constructors are the first
   step. The family should end up covering most of what callers do with dates in .NET, under the `DT_` prefix:
   - **Construct:** `DT_DATETIME`, `DT_DATEONLY`, `DT_TIMEONLY` (this decision).
   - **Current time:** `DT_NOW`, `DT_UTCNOW`, `DT_TODAY` (they exist).
   - **Add:** `DT_ADDYEARS` … `DT_ADDMILLISECONDS` (they exist; their form, piped or static, waits for 016).
   - **Parts:** `DT_YEAR`, `DT_MONTH`, `DT_DAY`, `DT_HOUR`, `DT_MINUTE`, `DT_SECOND`, `DT_MILLISECOND`,
     `DT_DAYOFWEEK`, `DT_DAYOFYEAR`.
   - **Truncate and convert:** `DT_DATE` (`DateTime.Date`), `DT_TIMEOFDAY`, `DT_TODATEONLY`, `DT_TOTIMEONLY`.
   - **Differences:** days, hours and so on between two dates.

   Each function should work on `DateTime`, `DateOnly` and `TimeOnly` wherever .NET has the member, and must
   translate to SQL. Differences need care: the core can't reference EF Core (006), and providers translate
   `(a - b).TotalDays` differently. The list is a target, not a contract, and it grows on the roadmap.

**Considered:**
- **Keep `$VAL_` and give its value an end** (stop at the operand's boundary). Rejected: each new context, such as
  arguments, arithmetic or a future grammar feature, would need the boundary defined again. That is the class of bug
  this decision removes.
- **Keep `$VAL_` for code that generates selectors.** The argument for it: a client that builds selector text from a
  value, such as a grid whose date picker writes `"$VAL_DATETIME:" + date.toISOString()`, only joins two strings. It
  needs no escaping and no knowledge of the grammar. Rejected, for three reasons:
  - **The ease is only apparent.** Because the value has no end, the generated text breaks as soon as it is not the
    last token: inside arithmetic, or as an argument containing a comma or parenthesis. A generator has to know those
    rules anyway.
  - **Generating the new forms is just as easy.** A date is `'$FN_DT_DATETIME("' + iso + '")'`, and an ISO date never
    contains a quote. A string needs one rule (double every `"`), and .NET callers get §8.
  - **Values typed by end users don't belong in selector text.** A selector names *what* to read (fields, functions,
    the occasional fixed constant). The values users type, such as a search term or a filter bound, travel as
    QueryShaper filter values (`SearchValue`), which are never parsed as grammar. Building selector text from user
    input is an injection risk under any literal syntax. The Phase 4 security note should say so.
- **A prefix on the quote** (`d"2024-01-01"`, `t"08:30"`). It's shorter, but it is new grammar for the tokenizer and
  the metadata tree. Constructor functions reuse the registry, argument parsing and metadata that already exist.
- **Escaping with `\"`.** Rejected: it brings backslash rules (`\\`, and what `\n` means), and the scanners would have
  to track escapes. Doubling needs neither.

**Consequence:** a breaking change in the selector grammar, made before any release. Selectors using `$VAL_` must be
rewritten (`$VAL_INT:5` → `5`, `$VAL_STR:x` → `"x"`, `$VAL_DATETIME:…` → `$FN_DT_DATETIME("…")`,
`$VAL_DATE:…` → `$FN_DT_DATEONLY("…")`, `$VAL_TIME:…` → `$FN_DT_TIMEONLY("…")`). A bare number now
means the same on every machine. The tests that pin `$VAL_` forms (mainly `ValueSelectorTests`, `SelectorDefaultsTests`
and `DateSelectorTests`) are rewritten to the new forms.

### 018: Function arguments are typed when the selector is parsed (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** every function argument was parsed in the non-generic form (`TryGetParameters` cast each one to
`PropertySelector`), so in the generic form a property argument had no type until the expression was built. Effects:
`$FN_DT_ADDDAYS(Day, 3)` declared `DateTime` while building `DateOnly` (and `DateTimeOffset` on a `DateTimeOffset`);
`COALESCE` with a property fallback declared `null`, so a function chained after it failed in the generic form;
`MATH_MAX`/`MATH_MIN` with a property argument declared `null`. It also blocks type-aware overload resolution and
function metadata (Phase 4). Arguments don't all resolve against the same type: most functions resolve them against
the scope root (`ExpressionUtils.ResolveArgument`), while the ordering functions resolve them against the element of
their target inside a lambda.

**Decision:**
1. **In the generic form, arguments are parsed in the generic form against their scope type.** The registry parses
   each argument as `PropertySelector<TScope>` through a delegate cached per scope type. Nested arguments,
   arithmetic and literals inside an argument are typed by the same code that types the rest of the generic form.
2. **Each function declares its argument scope** on `[SelectorToken]`: `Arguments = ArgumentScope.Root` (the
   default) or `ArgumentScope.TargetElement` (the four ordering functions). The scope root is the generic form's
   `T`, which `TryResolveGeneric` now receives next to the piped type. Inside an ordering argument the element
   becomes the root for anything nested in it. If the target of a `TargetElement` function isn't a collection, its
   arguments are parsed untyped, as before.
3. **The non-generic form is unchanged.** It has no root type, so its property arguments stay untyped until the
   expression is built. `ToGeneric<T>()` reparses the text and types them.
4. **Errors move earlier in the generic form.** An unknown property inside an argument fails when the selector is
   parsed (`InvalidOperationException`, "Property 'X' was not found on type 'T'"), like the head of a generic chain
   already did. A coalesce mismatch with a property fallback is also rejected then.
5. **Structural errors come first.** If typing an argument fails, the function is still built from the untyped
   argument, so the argument-count and piped-form checks run and report their own messages. Only if the function is
   valid is the argument error rethrown. Without this, `Inner|$FN_MATH_MAX(A, 1)` would report that `A` isn't on the
   root, which hides the real mistake (the subject repeated as an argument).
6. **No guessed types.** `DT_ADD*` declared `Parameters[0].Type ?? typeof(DateTime)`. It now declares the
   subject's type or `null`, so the declared type is never wrong.
7. **Type-aware overload resolution is a separate step.** Overloads still match by argument count. Typed arguments
   are its prerequisite.

**Considered:**
- **Probe-building** each argument against `Expression.Parameter(scopeType)` and reading `.Type`. It's exact by
  construction and a small change, but it builds expression trees while parsing, and stores the type next to the
  argument instead of in it, so the argument is still an untyped selector.
- **A separate type-inference pass.** It doesn't build anything, but it duplicates the builder's rules, and that
  drift has already caused three bugs in Phase 3 (aggregates, math, arithmetic).
- **Leaving arguments untyped** and only removing the `DateTime` guess. Fixes one bug and blocks the rest.

**Consequence:** in the generic form every built-in function declares the type it builds, in both the piped and
static forms (tests check declared = built for each). `ElementAt` reads its index through an `IIntegerLiteralSelector`
interface, because the literal is now the generic record. External selectors default to `ArgumentScope.Root`, which
matches `ResolveArgument`. A selector that resolves arguments elsewhere must declare its scope, or its arguments are
typed against the wrong type and may be rejected when parsed.

### 019: Function overloads are declared in signature tables and resolved by type (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** each function built only the overload for the argument count it was given (`InitializeOverloads`
branched on `Parameters.Count`), and every parameter was declared as `typeof(PropertySelector)`. So nothing could
list a function's overloads (Phase 4 metadata), type errors surfaced only at build time from helper-specific checks,
and two overloads with the same count couldn't coexist. That last point is needed for a static form of the dependent
functions (016.4), a `DT_ADD` taking a `TimeSpan`, date differences, and possibly `STR_CONTAINS(char)`. No built-in
function has same-count overloads yet. Each function also computed its declared type by hand, separately from what it
builds, and that drift had already caused several bugs.

**Decision:**
1. **Each function declares all its overloads up front** in a static table of `FunctionSignature`s, shared by the
   generic and non-generic records. A signature has parameter constraints, an optional `Target` constraint (for
   functions that work on the piped value), an optional variadic `Rest`, a result-type rule
   `(targetType, argumentTypes) → Type?`, and `Bind`, which turns the arguments into the behaviour. `Bind` runs when
   the overload is resolved, so it can also validate (the date literals parse their text there).
2. **Constraints are kinds, not exact types:** `Any`, `Numeric`, `Integer`, `String`, `Bool`, `DateLike`,
   `Collection`, `Of(type)`, and the literal-only `StringLiteral` and `IntegerLiteral`. A nullable type matches like
   its underlying type.
3. **Resolution:** by count first (no match → `ArgumentException`, now saying which counts are accepted), then by
   constraints (no match → `InvalidOperationException` naming the argument, its type and what was expected). If one
   candidate is left, it wins. Otherwise the C#-like rule applies: for each argument, an exact match beats an implicit
   one (a C# implicit numeric conversion, or membership of a kind), which beats `Any`. The candidate that is no worse
   anywhere and better somewhere wins. A remaining tie is an `InvalidOperationException` that names the candidates,
   never "first declared wins".
4. **When it runs:** when the selector is parsed if the known types settle it; otherwise, when the expression is
   built, from the built argument types (the non-generic form, with candidates that constrain an untyped argument
   differently). An unknown type doesn't defer resolution where every candidate has the same constraint.
5. **The declared type comes from the table's result rule**, so it can't drift from the behaviour. The per-function
   `SelectorType` and `InitSelectorTypeToApply` overrides are gone.
6. **The build-time checks in the `Implementations` helpers stay** as a backstop until the tables are trusted, and
   for the non-generic form.
7. **Functions without a table keep count matching.** `InitializeOverloads` is now virtual with an empty default, so
   external selectors written for the old model still work. *Superseded by 034 (2026-11-26): every function declares a
   table, and the count-matching model is removed.*

**Considered:**
- **Constraints on the existing count-based overloads.** A smaller change per file, but it keeps the duplicated
  generic/non-generic overload code and the hand-written declared types.
- **Binding against .NET method groups** (`Math.Round`, `string.Substring`) with a binder. The smallest change for the
  math, string and date functions, but it doesn't cover LINQ, the aggregates, `COALESCE` or custom functions. It also
  works against deliberate deviations from .NET (decimals go through `double` because SQLite can't translate them).
- **Deferring** until the first same-count overload is needed. Nothing breaks today, but the Phase 4 metadata and the
  016.4 static form both wait on it.

**Consequence:** in the generic form, type errors are reported when the selector is parsed, with messages that name
the argument, the piped value or the target. Every built-in function's declared type is its built type. Writing the
tables found three more declared-type bugs: ordering (`IOrderedQueryable` vs `IOrderedEnumerable`), generic
`ElementAt` (the collection type instead of the element), and `DT_ADD*` on a nullable subject. A custom function
declares a table by overriding `Signatures`. The tables are the input for the function metadata (Phase 4).

### 020: `AGGR_COUNTDISTINCT` counts distinct non-null values; `SyntheticFunction` is removed (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** `$FN_AGGR_COUNTDISTINCT` was declared in `SelectorDefaults` with no selector behind it. The natural
expression, `x.Distinct().Count()`, counts `null` as one value. EF Core translates it in two ways. Over a group it
emits `COUNT(DISTINCT x)`, which skips `NULL`, so the same selector gave 2 in memory and 1 on SQLite for
`[null, 200]`. Over a navigation it runs a `DISTINCT` subquery. `SyntheticFunction` was an empty internal record that
nothing used, in the misspelt `SyntheticFuncions` folder.
**Decision:** `AGGR_COUNTDISTINCT` takes no arguments, applies to a collection, returns `int`, and counts **distinct
non-null values**, like SQL's `COUNT(DISTINCT x)`. When the element type can be null it builds
`x.Where(e => e != null).Distinct().Count()`. For other element types it builds `x.Distinct().Count()`. Distinct
values on a projection are written with the projection (`Reviews.Stars|$FN_AGGR_COUNTDISTINCT`), so there is no form
that takes a selector argument. `SyntheticFunction` and its folder are deleted for now, because the stub had no design
behind it. The feature itself is wanted: synthetic (composed) functions are planned for later, and the open questions
are listed in the roadmap (Phase 6, "Synthetic functions"). The stub can be recovered from `f98d935`.
Rejected: keeping .NET's semantics (null counts once). Grouped queries would disagree with memory on every provider,
because `COUNT(DISTINCT)` skipping nulls is standard SQL.
**Consequence:** in memory, `COUNTDISTINCT` differs from `Distinct().Count()` for nullable elements. That is
documented in `property-selectors.md`. Tests cover both selector forms, nullable values and references, the
per-row and grouped SQLite paths, and declared type = built type.

### 021: Selector errors are `SelectorParseException`s with a position and token (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** a bad selector string failed with whichever exception the code that noticed it threw: `ArgumentException`
for counts and literals, `InvalidOperationException` for types and unknown properties, `NotSupportedException` for
unknown functions, and a bare `Exception` from the arithmetic tokenizer and parser ("Invalid char: #", "Missing ')'").
Only the unbalanced-parenthesis check gave an index. A caller had to catch four types to turn a bad client selector
into a 400, and couldn't tell the client where the problem was. An unknown property also read differently in the two
forms: "was not found" when the generic form parsed it, and `Expression.PropertyOrField`'s "'X' is not a member of
type …" when the non-generic form built it. The review also found input that was silently accepted: leftover
arithmetic operands (`A * 2 3` dropped the `3`), unterminated strings, empty chain parts (`A||B`), empty arguments
(`f(a,,b)`) and text after a function's closing parenthesis.
**Decision:**
1. A public `SelectorParseException : ArgumentException` (the same base as .NET's `RegexParseException`), with
   `Detail`, `Selector`, `Position` (0-based, nullable) and `Token`. `Message` is `Detail` followed by
   "Position N in '…'.", and names the token when `Detail` doesn't already. No error-code enum yet; one can be added
   with the Phase 4 function metadata if UIs need it.
2. **Everything found while parsing** is a `SelectorParseException`: syntax errors, unknown functions and properties,
   literals, argument count and type errors, ambiguity and rejected pipes. Errors that helpers throw as
   `ArgumentException`, `InvalidOperationException`, `NotSupportedException` or `FormatException` are converted
   where the parser knows the position, so their wording is unchanged (`Detail`). `ArgumentNullException` and any
   other exception type are not converted, because they mean a bug, not bad input.
3. **Positions compose.** The chain split records each part's offset, function arguments record theirs, and
   arithmetic tokens carry their position. An error from a nested parse is shifted into the outer text as it passes
   through, so `$FN_MATH_MAX(Amount, $FN_MATH_SQRT(Missing))` points at `Missing` (35). Count and type errors point
   at the function.
4. **The non-generic form's unknown property** is found only when the expression is built. It is a
   `SelectorParseException` with the generic form's message, with `Selector` set to the property path, since the
   full text isn't available then.
5. The silently accepted input above is now rejected, each with its own message.
Rejected: deriving from `InvalidOperationException` (kept more existing tests passing, but a malformed string is an
argument error) or `FormatException`; converting only syntax errors (callers would still catch several types).
**Consequence:** a breaking change in exception types. Code that caught `InvalidOperationException` or
`NotSupportedException` for a bad selector must catch `SelectorParseException` (or `ArgumentException`). Tests that
compared exact messages now compare `Detail`. Build-time errors other than an unknown property, which only the
non-generic form can hit, stay `InvalidOperationException`; making them `SelectorParseException`s too is a possible
follow-up. A lone `"` used to be read as a property name and is now an unterminated string.

### 022: A pipe separates selectors; the selector after it resolves against the piped value (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** the two forms disagreed on a property after a pipe. The non-generic form built each part on the
expression so far, so `Created|$FN_DT_ADDDAYS(3)|Year` gave `x.Created.AddDays(3).Year`. The generic form created
every property part as `PropertySelector<T>`, so it looked the property up on the root type: "Property 'Year' was
not found on type 'Item'". That has been true since the generic form was added (`5e831bb`, 2026-05-24), and it has
failed outright since `GetPropertyType` started throwing (`a8c7538`, 2026-06-07). A test pinned it as a known
limitation (`ElementSelectorTests`), and another pinned its message (`SelectorParseExceptionTests`, "'Missing' was
not found on type 'Order'" for `Lines|Missing`). `.` after a function was rejected with a generic message.
`Phones|Number` failed in both forms: the generic form when it parsed the selector, the non-generic form when it
built the expression.
**Decision:**
1. **`.` navigates inside one property selector**: member access, with projection over collections and lifting
   over nullable structs. **`|` separates two selectors.** It exists because a function isn't a member of the value
   before it (`Phones|$FN_AGGR_COUNT`), and a property after a function isn't part of a path
   (`Phones|$FN_ELM_FIRST|Id`). The model was reviewed and kept. It keeps navigation, which always translates,
   apart from operations, and it needs no method-call syntax.
2. **A selector after `|` is resolved against the piped value's type, exactly as if that type were the root.** In
   the generic form, a property part is a `PropertySelector<TPiped>`, created through a delegate cached per type.
   If the piped type isn't known when the selector is parsed, the part is untyped and resolved when the expression
   is built.
3. Because of rule 2, `Address|City` is allowed and builds the same as `Address.City`. A collection piped into a
   property projects: `Phones|Number` builds `Phones.Number` in both forms. `.` is the preferred way to write
   navigation. Allowing these only turns errors into results, so nothing that worked before changes.
4. `.` after a function (`$FN_ELM_FIRST.Number`, `$FN_DT_ADDDAYS(3).Year`) is rejected with a
   `SelectorParseException` that points at the `.` and shows the piped form.
5. Function arguments are unaffected: they still resolve against the scope root (016), or against the element for
   the ordering functions (018).
Rejected: allowing `.` after a function as well. It would give two spellings for the same step and mix navigation
with operations. It could still be added at the Phase 4 grammar freeze without breaking anything. Also rejected:
refusing a member after a function, which would remove chains that worked in the non-generic form.
**Consequence:** `Lines|Missing` now reports the element type ("not found on type 'Line'"). The two tests that
pinned the old behaviour were rewritten. In the non-generic form, an unknown property in a later part is reported
when the expression is built, with a position relative to that part (021.4).

### 023: At the start of a part, a collection's own members come before its elements (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** when a part started on a collection, the generic type resolver (`GetPropertyType`) always went to the
element type first. The expression builder (`CreateMemberAccessRec`) tried the collection's own member first and
only then projected. For a grouping this meant `PropertySelector<IGrouping<K, T>>` couldn't resolve `Key` ("not
found on type 'Product'"), so QueryShaper's grouped `ApplySelect` used the non-generic form as a workaround and
lost errors at parse time. With 022 a piped collection became reachable, and `Names|Length` on a `string[]`
declared `IEnumerable<int>` but built the array's `int` length.
**Decision:** the resolver follows the builder. At the **start of a part** (the root, or a piped value), a member is
looked up on the value itself first. If it isn't there and the value is a collection, it's looked up on the
elements, which projects. So `Key` on a grouping is its key, `Quantity` projects the rows, `Names|Length` is the
array length and `Phones|Count` is the list's `Count`. **Inside a dotted path**, a collection still projects:
`Names.Length` is each name's length. Grouped `ApplySelect` parses with `PropertySelector<IGrouping<GroupByKeys, T>>`.
Rejected: element-first everywhere. It would mean changing the builder, which would break `Key` in the non-generic
form and every grouped select. Also rejected: member-first inside dotted paths, which would change what
`Names.Length` means today.
**Consequence:** 022's "`Phones|Number` ≡ `Phones.Number`" holds only when the collection itself has no member with
that name. When both have one (`Length`, `Count`), the piped and dotted forms differ, as documented in
`property-selectors.md` ("Dot and pipe"). Nothing that worked changes: the generic form gains `Key` and collection
members, and one wrong declared type is corrected. Grouped select errors now come from the generic parser, with
positions in the whole selector.

### 024: Decimal rounding is exact; SQLite gets an opt-in fallback through `double` (2026-11-25)
**Status:** accepted; implemented (2026-11-25)
**Context:** `ROUND`, `CEILING`, `FLOOR`, `TRUNCATE`, `MAX` and `MIN` on a `decimal` went through `double` (decided
2026-11-24 while implementing 016), because EF's SQLite provider can't translate `Math` over `decimal`. That loses
precision for money (`Math.Round(0.5015m, 3)` is 0.502, through `double` 0.501) and declares `double`. A provider
check (EF Core 9.0.10, Npgsql 9.0.4; table in the roadmap) found more. The `double` path doesn't translate
`Round(x, digits)` on PostgreSQL, so `Price|$FN_MATH_ROUND(2)` failed there. The `decimal` rounding functions
translate exactly on SQL Server and PostgreSQL. `Math.Max`/`Min` over `decimal` on SQLite compare as text and return
wrong results with no error (`max(9, 10)` is 9). And `Math.Max`/`Min` don't translate on SQL Server below
compatibility level 160, whatever the type.
**Decision:**
1. On a `decimal` (or `decimal?`) operand, `ROUND`, `CEILING`, `FLOOR` and `TRUNCATE` use `Math`'s `decimal` overloads
   and declare `decimal`. This is done in `ForOperandType`, which already picks the overload for the operand type,
   so the signature tables don't change. Other operand types are unchanged.
2. `MAX`/`MIN` on a `decimal` stay on `double`. Changing them would only gain the declared type, and it would add
   silently wrong results on SQLite. A conditional form that would fix them everywhere is a roadmap follow-up.
3. `Steverzag.QueryShaper.EntityFrameworkCore` adds `UseDecimalMathAsDouble()`, an opt-in `IQueryExpressionInterceptor`
   for providers that can't translate the `decimal` overloads (SQLite). It rewrites
   `Math.Round/Ceiling/Floor/Truncate(decimal…)` to `(decimal)Math.X((double)…)` before EF compiles the query. The core
   stays provider-agnostic (006), and it needs no configuration hook, so it doesn't wait for D4.
Rejected: a global or per-call setting in the core (needs D4, and every caller would have to know their provider);
keeping `double` as the default (wrong values on the providers that can do better, and broken on PostgreSQL);
moving `MAX`/`MIN` to `decimal` now (silent wrong results on SQLite).
**Consequence:** a breaking change in declared and built types. `Price|$FN_MATH_ROUND(2)` is `decimal` instead of
`double`, so a mapping into a `double` destination now converts. On SQLite without the fallback, these four functions
over `decimal` fail with "could not be translated", which is an error rather than a wrong value. With the fallback
they have `double` precision on SQLite, as before.

### 025: `MAX`/`MIN` are a conditional that ignores nulls (2026-11-25)
**Status:** accepted; implemented (2026-11-25). Supersedes 024.2.
**Context:** `MATH_MAX`/`MATH_MIN` called `Math.Max`/`Min`. EF translates those to `GREATEST`/`LEAST`, which SQL
Server only has from 2022 (compatibility level 160), so they didn't translate on older SQL Server whatever the type.
SQL Server's `MAX` is an aggregate over rows, not a two-argument function. Over `decimal` they went through `double`
(024.2), because SQLite's `decimal` `max()` compares text and returns wrong values with no error. Nulls behaved
differently everywhere: a nullable operand was converted to non-nullable (throws in memory), PostgreSQL's
`GREATEST` ignores nulls, and SQLite's `max()` returns null.
**Decision:**
1. `MAX`/`MIN` are built as a conditional, `a >= b ? a : b` (`<=` for `MIN`), over the operands widened to their
   common numeric type as in arithmetic. Providers translate it as `CASE WHEN`, and on SQLite EF compares decimals with
   `ef_compare`, so decimals are exact everywhere.
2. **Nulls are ignored:** a null operand gives the other one, and the result is null only when both are. This matches
   `GREATEST`/`LEAST` on SQL Server and PostgreSQL and the `AGGR_MAX`/`AGGR_MIN` aggregates. The null checks are only
   built for a nullable operand.
3. The result type is the common type, nullable only when both operand types are nullable.
Rejected: keeping `Math.Max` and documenting SQL Server 2022+ (excludes a large share of SQL Server installs, and
doesn't fix decimals); null if either is null, like arithmetic (less useful for "the later of two optional dates",
and still reachable with `COALESCE`).
**Consequence:** breaking changes in types and values. `MAX` on a `decimal` is `decimal` instead of `double`,
`MAX(int?, int)` is `int`, and a null operand gives the other operand instead of throwing (in memory) or depending on
the provider. Each operand appears twice in the SQL (three times when nullable), so an expensive operand such as a
subquery may be evaluated more than once. In memory, `NaN` isn't propagated as `Math.Max` does it.

### 026: A parenthesized group can start a chain; `|` binds tighter than arithmetic (2026-11-25)
**Status:** accepted; implemented (2026-11-25).
**Context:** `(Age + 1)|$FN_MATH_ROUND` failed in both forms, because the `(Age + 1)` part was read as a property
name. The informal grammar already gave `|` a tighter binding than `+ - * /` (arithmetic operands are paths,
literals or chains, so `A + B|$FN_X` is `A + (B|$FN_X)`), but it said nothing about a group in front of a pipe. The
static form (`$FN_MATH_ROUND(Age + 1)`) covers functions that have one, but dependent functions (`COALESCE`) and a
property after the value (`(A + B)|…|Member`) have no other way to receive a computed value.
**Decision:**
1. A parenthesized group is a primary, like a path or a literal, and a primary can start a chain:
   `(Age + 1)|$FN_MATH_ROUND` ≡ `$FN_MATH_ROUND(Age + 1)`, `(Price * 3)|$FN_MATH_ROUND(2)` ≡ `$FN_MATH_ROUND(Price * 3, 2)`.
2. Precedence is unchanged: `|` binds tighter than every arithmetic operator, so `A + B|$FN_X` stays `A + (B|$FN_X)`.
   Groups nest: `((A + B)|$FN_MATH_ROUND) * 2`.
3. The parts after the group follow decision 022: each one resolves against the type of the value piped into it.
4. Both forms (generic and non-generic) accept it, with the same declared and built type.
Rejected: static form only (dependent functions and members after the value would have no way to receive a
computed value, and the error would only point to a workaround).
**Consequence:** additive; nothing that parsed before changes meaning. A selector that starts with `(` is now always
arithmetic, so one wrapped entirely in parentheses (`((Amount + 2) * 2)`), which used to fail as a property name, now
works. An arithmetic segment followed by a pipe prints in parentheses, so `ToString()` round-trips. To freeze in the
Phase 4 grammar spec.

### 027: Arithmetic stays numeric-only; date and duration math goes through functions (2026-11-25)
**Status:** accepted.
**Context:** arithmetic accepts only numeric operands (`GetWiderNumericType` throws "Type DateTime is not numeric").
The open question was whether to follow .NET's operator rules for dates and durations (`End - Start` → `TimeSpan`,
`Start + Duration`, `Duration * 2`) before the Phase 4 grammar freeze. `TimeSpan` has no support yet (no literal, no
parts), and translation varies by provider: without `EF.Functions` (006), plain date subtraction doesn't translate
everywhere, and the grammar has no way to say so.
**Decision:**
1. For `0.1.0-preview`, `+ - * /` and unary `-` accept numeric operands only. A date or duration operand is
   rejected, as today.
2. Date math goes through functions in the date catalog: differences (`DT_DIFF*`), and an add that takes a
   `TimeSpan` once that sub-family exists. Each function documents how providers translate it.
3. Allowing date and duration operands later only relaxes a rule that throws today, so it can be revisited after the
   preview as an additive change, once `TimeSpan` support and provider checks are in place.
Rejected for now: operators with .NET's rules (depends on `TimeSpan` support that doesn't exist, and would freeze
translation behaviour we haven't checked; taking operators back after release would be breaking).
**Consequence:** no code change. The grammar spec states that arithmetic is numeric-only. The error for a date
operand could point to the date functions once `DT_DIFF*` exists.

### 028: Client filter values are query parameters; time-typed lists stay inlined (2026-11-25)
**Status:** accepted; implemented (2026-11-25).
**Context:** filters and the base search embedded each client value with `Expression.Constant`. EF Core makes
constants part of the query-cache key and inlines them into the SQL, so every distinct value compiled a new query
and the cache grew with each one. A value list was inlined element by element, and `ContainsAny` had one shape per
list length.
**Decision:**
1. Every value that comes from the client is read from a closure-style holder (`FilterValue<T>.Value`), which EF Core
   sends as a SQL parameter. Values the filter fixes itself (`0`, `null`, `""`, `true`/`false` in `IsEmpty` and
   friends) stay constants.
2. A value list (`In`, `NotIn`, `ContainsAny`, `ContainsAll`) is one parameter, which EF Core 8+ sends as JSON
   (`json_each` on SQLite, `OPENJSON` on SQL Server). `ContainsAny` is built as `collection.Any(y => values.Contains(y))`.
3. **Exception:** a list whose element type is `TimeOnly`, `TimeSpan` or `DateTimeOffset` stays inlined. On SQLite,
   EF Core writes `TimeOnly`/`TimeSpan` JSON elements in a different text format from the column (`0:00:00` vs
   `00:00:00`), so a parameterized `In` silently matches nothing. `DateTimeOffset` isn't in the test model, so it
   can't be checked and stays on the old, correct path.
**Consequence:** one compiled query per filter shape instead of per value. A list compiles once whatever its length,
except for the three inlined element types. The SQL now shows `@__Value_N` instead of the literal, which matters
for anyone reading logs. Revisit the exception when EF Core fixes the provider, or when SQL Server/PostgreSQL get
their own test run.

### 029: `ValueResult2` becomes `FilterValue`; an invalid `Guid` string is rejected (2026-11-25)
**Status:** accepted; implemented (2026-11-25).
**Context:** `ValueResult2` (file `Utils/SearchValue.cs`) and `ResultValueKind` were temporary names, and
`ConditionNode.SearchValue` used "search" for a filter value while the base search uses it for its text. The type also
reported only some of its kinds: every integer was `Integer` and `float` was `Double`, so `Byte`, `Short`, `Long` and
`Float` were never produced. A `Guid` cast from an unparseable string returned `Guid.Empty` (or null for `Guid?`).
**Decision:**
1. `ValueResult2` → `FilterValue`, `ResultValueKind` → `FilterValueKind`, both in `Steverzag.QueryShaper.Filtering`.
   `ConditionNode.SearchValue` → `ConditionNode.Value`. "Search" now means only the base search.
2. `FilterValueKind` lists only the kinds `FilterValue` produces: `Integer` for every integer type, `Double` for `float`
   and `double`. Consumers only need the category; the exact type is converted against the property (013).
3. An unparseable string cast to `Guid` or `Guid?` throws `FormatException`; a filter reports it as
   `FilterConditionAndValueNotSupportedException`. A valid string still works.
Rejected: `SearchValue` (keeps "search" ambiguous); `FilterOperand` (precise, but less familiar); reporting the four
extra kinds (nothing reads them).
**Consequence:** breaking renames before the first release. `FilterValueKind`'s numeric values change. A filter that
used to match `Guid.Empty` or null on a bad `Guid` string now throws. The JSON contract for `QueryRequest` will bind a
condition's value as `value`.

### 030: Lexical rules for the grammar freeze: limits, case, `$`, escapes, the root (2026-11-25)
**Status:** accepted; implemented (1–5); versioning settled by 032 (roadmap Phase 4, "Grammar freeze: lexical rules").
**Context:** before freezing the grammar, its open points were checked against the parser and probed with about
120 selectors through both forms. Most rules were already settled by the code. Five weren't, and the probe found that
a long or deeply nested selector overflows the stack: 2,000 nested parentheses (4 KB), 1,000 nested functions
(15 KB) or a flat sum of 3,000 terms (18 KB) crash the process, and .NET can't catch a stack overflow.
**Decision:**
1. **Limits, checked when the selector is parsed:** a maximum length (default 2,000 characters) and a maximum depth of
   the selector tree (default 32), configurable, with the defaults in PropertySelectors itself so they hold without
   QueryShaper. Depth counts the tree, not the parentheses, so a flat sum of n terms (a left-deep tree) has depth n.
   The length is checked before anything else is scanned. Exceeding either is a `SelectorParseException`.
2. **Property names and function tokens are case-sensitive**, in both forms. Today property lookup ignores case
   (`age` finds `Age`), and two properties that differ only by case throw a raw `AmbiguousMatchException`.
3. **`$` is reserved.** Anything starting with `$` that isn't a registered function is "Unknown function '…'", never
   a property lookup. This also covers a wrongly cased token (`$fn_str_trim`) and the removed `$VAL_` forms.
4. **A property name can be escaped**, so a property whose name is also a literal (`True`, `false`) is reachable.
   Proposed form: a leading `@`, as with C# verbatim identifiers (`@True`). The arithmetic tokenizer already
   accepts `@` at the start of an operand. To confirm when implemented.
5. **Function arguments always resolve against the scope root, even when the chain starts with a literal or a
   function without a subject.** Today `5|$FN_MATH_MAX(Age)`, `"x"|$FN_STR_CONCAT(Name)` and
   `$FN_DT_NOW|$FN_DT_ADDDAYS(Age)` look the argument up on the piped value's type, because the root is searched for
   inside the piped expression and a constant has none. Fix by passing the root down instead of searching for it;
   if that turns out not to be possible, document it as a limit of the spec.
**Consequence:** breaking for any caller that relied on case-insensitive property names, and for selectors longer or
deeper than the limits. Still open for the freeze: what "frozen" promises for `0.1.0-preview` (versioning).
**Implementation note (2026-11-25), 030.1:** implemented as `SelectorLimits` (`MaxLength`, `MaxDepth`). Three details
were settled while building it:
- **Parentheses count toward depth**, although they add no node to the tree. Otherwise nesting could hide in redundant
  parentheses, which only the parser sees. The parentheses the tokenizer adds around a negated operand don't count.
- **`MaxDepth` can't be set above 256** (`MaxDepthCeiling`). An error found deep down has to travel back up through
  every level, and that has to fit on the stack too.
- **A limit error carries the whole selector and no position**, instead of being re-wrapped at each level with an
  offset. The text at fault is the selector as a whole.

**Implementation note (2026-11-25), 030.3:** both chain loops (`PropertySelector.Chain`, `PropertySelector<T>.Chain`)
now send any part that starts with `SelectorDefaults.ComplexSelectorStart` (`$`) to the registry, not only `$FN_`, so
an unregistered token is `UnknownFunction` wherever it appears. Two details:
- **A wrongly cased token names the registered one** ("Function names are case-sensitive: '$FN_STR_TRIM'."), found
  with an ordinal-ignore-case scan of the registry that runs only on the error path.
- **`SelectorDefaults.ArithmeticStart` and `ArithmeticOperation` are now `internal`.** `$ARITH_OPERATION` is only the
  `PlainValue` sentinel of an arithmetic node; nothing parses or compares it, and it can no longer be written in a
  selector. Breaking only for code that read the constants.

**Implementation note (2026-11-25), 030.2:** both forms now look a member up through one resolver,
`TypesExtensions.FindProperty`: public instance, non-indexed properties, exact (ordinal) name, walking from the type
up its base types (and, for an interface, its inherited interfaces) and taking the first match. The generic form used
it already, with `IgnoreCase`; the non-generic build (`ExpressionUtils.CreateMemberAccessRec`) used
`Expression.Property(expression, name)`, which ignores case too. Three details:
- **The two forms disagreed on visibility.** `Expression.Property(expression, name)` falls back to non-public
  properties, so an `internal` property was reachable in the non-generic form only. Both forms now reject it.
- **Walking the hierarchy fixes `new`.** A property hidden with `new` (same name in a base and a derived class) made
  `GetProperty` and `Expression.Property` throw a raw `AmbiguousMatchException`; the most derived one wins now, as in
  C#. Two properties that differ only by case did the same, and are now simply two properties.
- **A wrongly cased name names the real one** ("Property names are case-sensitive: 'Age'."), like a wrongly cased
  function token (030.3). The ignore-case scan runs only on the error path, in `TypesExtensions.PropertyNotFound`.

**Implementation note (2026-11-25), 030.4:** the `@` form is confirmed (`SelectorDefaults.PropertyNameEscape`).
Four details:
- **The escape stays in `PlainValue` and is removed where a name is looked up.** Both lookups (`GetPropertyType`
  in the generic form, `CreateMemberAccessRec` in the non-generic build) go through
  `TypesExtensions.UnescapePropertyName`. So `ToString()` round-trips with no extra code, and error positions point
  at the name itself, one past the `@`. The parser needs no change: a part starting with `@` is never a literal and
  never a function, so it already reaches the property path.
- **Per segment, not per part.** `Inner.@True` and `@Inner.@True` are allowed, as in C# (`a.@class`). Only the first
  segment of a part can collide with a literal, but allowing it everywhere keeps the rule one sentence.
- **Allowed on any name.** `@Age` is `Age`. Rejecting a "needless" escape would make callers know the literal list.
- **Known gap:** a selector built in code with a literal-looking name (`new PropertySelector<T>("True")`) prints
  `True`, which parses back as the literal. `ToString()` doesn't add the escape, because the base `SegmentToString`
  is shared with the value selectors. Parsed selectors aren't affected.

### 031: Function arguments resolve against the scope root; `:` is reserved for aliases (2026-11-25)
**Status:** accepted. Part 1 confirms what is implemented; part 2 implemented (2026-11-25); part 3 is an experiment for later.
**Context:** after the root-lost fix (030.5), the question was what an argument should resolve against when the chain
has moved into something else: in `Phones|$FN_ELM_FIRST|Id|$FN_MATH_MIN(Id)` on `AppPerson`, is the argument's `Id`
the phone's or the person's? The generic chain carries two types: the piped value's type (`currentIterationType`),
which is the function's subject, the type of the piped placeholder and what a property part after `|` is looked up on
(022); and the root type (`T`), which the arguments are typed against (018). Three options were weighed: (A)
arguments against the root, (B) arguments against the piped value, (C) A plus an explicit way to name a value from
the chain.
**Decision:**
1. **Keep A.** The chain moves the subject; every function argument resolves against the scope root, which is the
   query's row type, wherever the function sits in the chain. The ordering functions are the exception: their arguments
   resolve against the collection's element (018, `ArgumentScope.TargetElement`). So in the example above the
   argument's `Id` is `AppPerson.Id`, and the phone's `Id` is reached through the chain (`…|Id|$FN_MATH_MIN(5)`).
   Why: it keeps D7's equivalence `X|$FN_F(a)` ≡ `$FN_F(X, a)` (in the static form `a` can only mean the root's `a`),
   and it serves the common case of combining a value with another column of the row (`Created|$FN_DT_ADDDAYS(TrialDays)`).
   B was rejected: it breaks that equivalence and makes the column case impossible.
2. **Reserve `:`** outside quoted strings, before the grammar freeze, so that aliases can be added later without
   changing what any valid selector means. Today an unquoted `:` has no meaning (it is read as part of a property name
   and fails as "not found").
3. **Experiment for later: aliases** (option C). A chain step could be named and an argument could start from it, for
   example `Phones|$FN_ELM_FIRST:a|Id|$FN_MATH_MIN(:a|Id - 1)`: `:a` after a step names its value, and `:a` at the start
   of an argument refers to it. To settle when it's tried: the exact syntax, the scope of a name (inside the chain only,
   or also in nested arguments), name rules, interaction with the ordering element scope, how the declared type flows
   to the generic form, `ToString()`, and whether EF translates the repeated subexpression well (an alias is
   re-evaluated, not stored, unless it's built with a `let`-style projection).
**Consequence:** no behaviour change from part 1. Part 2 adds one rejection to the freeze work. The unused public
`SelectorDefaults.ArithmeticOperationEncloser` (`"::"`) should go in the public-API audit, so it isn't mistaken for a
use of the reserved character.

### 032: What the grammar freeze promises: versioning for `0.1.0-preview` (2026-11-25)
**Status:** accepted (2026-11-25). Closes the versioning point left open by 030.
**Context:** the lexical rules (030) are implemented, and the grammar spec is to be written next. "Frozen" needs a
definition before the spec is written, so the spec can say what it guarantees. Selectors are a wire format: they're
stored in saved reports and sent by clients that upgrade on their own schedule, so a change in what a selector
*means* is worse than a C# compile error, because nothing catches it.
**Decision:**
1. **SemVer per package, with the 0.x convention made explicit.** PropertySelectors and QueryShaper version
   independently (D6). While the major version is 0, a release that breaks anything bumps the **minor** (`0.1` → `0.2`),
   and an additive or fix-only release bumps the **patch**. Pre-release builds (`0.1.0-preview.N`) may break between
   each other, but every break is listed in the CHANGELOG under "Breaking".
2. **The grammar contract is the selector text and what it builds.** For a selector that parses today, these are the
   contract: whether it parses, the expression's result value, the declared type (generic form) and the built type,
   and `ToString()` round-tripping. Changing any of them is breaking. So are: removing or renaming a function token,
   changing a function's argument meaning or order, lowering a limit default (`SelectorLimits`), and changing the
   exception type or `Position`/`Token` of an error.
3. **Additive, so allowed in a patch:**
   - a new built-in function, a new overload, or a new literal form, **as long as every selector that already parses
     resolves exactly as before** (an overload that makes an existing call ambiguous or pick a different overload is
     breaking, 019);
   - giving meaning to text that's rejected today. This is what `$` (030.3), `:` (031.2) and `@` (030.4) are reserved
     for, and why the reserved forms reject instead of falling through;
   - raising a limit default;
   - a different SQL shape for the same result.
4. **Not part of the contract:** the wording of error messages (`Detail`/`Message`), the exact shape of the
   expression tree (as long as value, types and provider translation hold), and anything `internal`.
5. **Third-party function tokens.** A new built-in token can collide with one an application registered, and the
   registry throws on a collision at start-up. To keep this additive, built-ins never use a vendor-scoped name: the
   built-in families are `AGGR_`, `ELM_`, `ORDER_`/`THEN_ORDER_`, `MATH_`, `STR_`, `DT_` and the bare `COALESCE`, and
   applications are told to use `$FN_<VENDOR>_…` (already the advice on `SelectorRegistry`). A new built-in family
   prefix is a breaking change.
6. **The grammar spec is versioned with the package.** The "Grammar" section of `property-selectors.md` states the
   version it describes, and the CHANGELOG lists grammar changes separately from C# API changes.
7. **QueryShaper pins a PropertySelectors minor.** It depends on `[0.1.0, 0.2.0)`, since a 0.x minor may break.
   **Note (2026-11-27), as implemented:** `[0.1.0-preview, 0.2.0-a)`. A pre-release sorts below its release, so
   `[0.1.0, …` would reject `0.1.0-preview`; and `0.2.0)` would still admit `0.2.0-preview.N`, which may break, while
   `0.2.0-a` sorts below every `0.2.0` pre-release (`-alpha`, `-preview`, …). It was `0.2.0-0` at first, the true
   minimum, but nuget.org rejects a release label that doesn't start with a letter, and `a` is the lowest it accepts.
   The minimum is the released version QueryShaper is built against
   (the pack checks it), and it moves up with each PropertySelectors release. The EF add-on pins its QueryShaper
   minor the same way, `[0.1.0-preview, 0.2.0-a)`, since rule 1 lets a QueryShaper 0.x minor break it too.
**Consequence:** the reserved-prefix rules become load-bearing: anything that falls through to a property lookup
today can't be given meaning later without a breaking release. The public-API audit (Phase 4) should run before
`0.1.0-preview`, because whatever is public then is under rule 2 from 0.1 onwards.

### 033: A literal can't follow `|` (2026-11-25)
**Status:** accepted and implemented (2026-11-25).
**Context:** writing the grammar spec (grammar 0.1) showed that a literal after a pipe was accepted in both forms and
silently replaced the piped value: `Age|5` built `5`, `Name|"x"` built `"x"`. Nothing used it, and a selector like
that is almost certainly a mistake (a missing function, or a value meant as an argument). Under 032, rejecting
accepted text after `0.1.0-preview` would be breaking, so it had to be settled before the release.
**Decision:** a literal (number, string or boolean) can only start a chain. After `|` it's a `SelectorParseException`,
"A literal can't follow '|': it would discard the value before it.", positioned at the literal. This holds wherever
a chain appears: at the top level, after a group (`(Age + 1)|5`), as an arithmetic operand (`Age + Name|"x"`) and as an
argument (`$FN_MATH_MAX(Age|2, 1)`). A literal at the head of a chain keeps working (`5|$FN_MATH_SQRT`), and a property
named like a literal is reached with `@` (`Inner|@True`, 030.4).
**Implementation:** both chain loops (`PropertySelector.Chain`, `PropertySelector<T>.Chain`) throw
`PropertySelectorUtils.LiteralAfterPipe` when a part after the first classifies as a literal. Group tails go through
the same loops, so they need nothing extra. Tests: 36 in `LiteralAfterPipeTests`, both forms (all 22 rejections
failed on the old code; the 14 allowed cases pass on both).
**Consequence:** breaking only for selectors that relied on the replacement, which no test or doc example did.
Giving a literal after `|` a meaning later stays possible as an additive change.

### 034: A function's signatures are a static contract, and the table is the only model (2026-11-26)
**Status:** accepted and implemented (2026-11-26).
**Context:** the function metadata for UIs (Phase 4) has to list each function's overloads without creating it. The
table was a `protected virtual` instance property, and the parameterless constructor runs overload resolution, so it
throws for a function like `MATH_ROUND` that needs arguments. The built-ins kept the table in an `internal static
Table`, a convention that external selectors couldn't follow. The count-matching model from before 019
(`Overloads`, `InitializeOverloads`, `FunctionPropertySelectorOverload`) was still public, but no built-in used it.
**Decision:**
1. A public `IFunctionSignatures` interface with one `static abstract IReadOnlyList<FunctionSignature> Signatures`.
   Both records of a function implement it and return the same table.
2. The base records read the table through `FunctionSignatures.Of(GetType())`, cached per closed type. A selector
   without the interface throws `InvalidOperationException` when constructed.
3. `SelectorRegistry.Register` (and so `RegisterAssembly`) rejects a type without the interface with an
   `ArgumentException`, before anything is registered.
4. The count-matching model is removed: `Overloads`, `InitializeOverloads()` and `FunctionPropertySelectorOverload`.
   This supersedes 019.7. `SelectorType` always comes from the table's result rule.
**Considered:**
- **A static `Signatures` found by naming convention.** No compile-time check, and a typo would only show at runtime.
- **Creating the selector without running its constructor** (`RuntimeHelpers.GetUninitializedObject`) and reading the
  virtual property. It works, but it relies on the property not touching instance state.
- **Keeping the old model for external selectors.** Nothing outside the lab uses it before `0.1.0-preview`, and every
  function in the catalog would then need an "unknown signatures" case.
**Consequence:** breaking for an external selector written against the old model, which is acceptable before the first
release. The function catalog (Phase 4) can read every registered function's table from its type alone. Tests: 70 in
`FunctionSignaturesTests` (one table shared by both forms for every built-in, readable without an instance, the
resolved `Signature` comes from it, and rejection at registration and construction). The `Overloads` asserts in the
element and ordering tests now check `Signature`.

### 035: The function catalog, function categories, and exact targets for `DT_ADD*` and `THEN_ORDER_*` (2026-11-26)
**Status:** accepted and implemented (2026-11-26).
**Context:** the Phase 4 item "Function metadata for UIs" (design agreed 2026-11-26). The property tree can't hold
functions: they apply to a value's type, not to a property path, and a chain has no fixed length. Building the
catalog showed that two tables accepted more than the functions support. Each `DT_ADD*` took any date-like type, so
`Day|$FN_DT_ADDHOURS(1)` on a `DateOnly` and `$FN_DT_ADDSECONDS(OpensAt, 30)` on a `TimeOnly` failed only when built,
with an `InvalidOperationException`. `THEN_ORDER_*` took any collection, so `Lines|$FN_THEN_ORDER_ASC(Amount)` failed
when built with a raw `ArgumentException` from `Expression.Call`. A catalog read from those tables would offer them.
**Decision:**
1. **`FunctionCatalog`** (namespace `MetaData`), a static class over the registry:
   - `All`: every registered function, ordered by token. `Find(token)`: one, or `null` (exact token, case-sensitive).
   - A `FunctionDescriptor` has the token, category, piped form and hint, argument scope, which forms are registered,
     and the signatures. The signatures are the non-generic record's table, or the generic one closed over `object`
     when only that form is registered.
   - `After(Type)`: the overloads that can follow a value of that type with `|`, as `FunctionMatch`es. Each match has
     the arguments still to write (without the piped one) and the result type from the table's rule, given the piped
     type and unknown other arguments; `null` when it depends on them. The rules are the parser's: the target must
     match; for `PipedForm.FirstArgument` argument 0 must match too; `PipedForm.Rejected` is never listed; an overload
     whose result rule rejects the type is left out.
2. **`FunctionCategory`** on `[SelectorToken]` (`Category = …`): `Aggregation`, `Element`, `Ordering`, `Math`,
   `String`, `Date`, `Null`, and `Other` as the default for custom functions. Every built-in sets one.
3. **Each `DT_ADD*` accepts only the date types that have that method**, found by reflection the same way the call
   is built. Its description lists them, so the parse error says what was expected ("must be a DateTime or
   DateTimeOffset, not a TimeOnly").
. **`ArgumentConstraint.Accepts(Type)`** (added the same day): true unless the constraint rejects the type, so a UI
   can pick the properties that fit an argument. Literal-only constraints accept no type (`IsLiteral` says why).
   `FunctionCatalog.After` uses it. `Match` stays public for now; whether it and `ConstraintMatch` become internal
   is left to the public-API audit. Tests: 33 in `ArgumentConstraintAcceptsTests`.
**Considered:**
- **Functions as nodes of `SelectorsMetaDataTree`.** The tree would need every function under every node, and again
  under each result, without end.
- **Leaving the tables as they were and filtering in the catalog.** The catalog would then hold its own copy of the
  rules, and the parse errors would stay late and raw.
**Consequence:** 3 and 4 move errors from build time to parse time and make them `SelectorParseException`s. No selector
that used to work is rejected. Tests: 43 in `FunctionCatalogTests`, including a cross-check that every match for
twelve subjects (numbers, nullables, strings, dates, collections, an ordered collection) parses with sample arguments
and declares the type the catalog reported. The two `THEN_ORDER_*` tests and the `DT_ADDSECONDS`-on-`TimeOnly` test
that pinned the build-time error now expect the parse-time one, in both forms.

### 036: The property tree follows the parser, flags collections, and carries display names (2026-11-26)
**Status:** accepted and implemented (2026-11-26).
**Context:** the last step of "Function metadata for UIs". A probe of `PropertiesExplorer<T>` showed that the tree
didn't list what a selector can reach. Under a `List<Phone>` it listed `Capacity`, `Count` and the indexer `Item`
(and `Item`'s properties); under an `int[]`, `Length`, `Rank` and `SyncRoot`. None of these parse: after the first
segment a path projects over the elements (`Phones.Count` is "Property 'Count' was not found on type 'Phone'").
Under a `DateTime?` it listed `HasValue` and `Value`, with the date parts under `Value`, while `Deleted.Year` is
the form that works. Each node's `SelectorType` was the property's own type, but the parser lifts and projects:
`Deleted.Year` declares `int?`, `Phones.Number` `IEnumerable<string>`, `Orders.Lines.Notes` `IEnumerable<string>`.
A property whose type was already on the path (`Friends: List<Person>` on `Person`, `Deleted.Date`) was dropped.
Nodes had no path, and `System.Type` doesn't serialize.
**Decision:**
1. Children follow the parser's lookup: a collection node lists its element's properties, a nullable node its
   underlying type's. Indexers are skipped. Fields stay out (properties only, as for the non-generic form).
2. Each node gets its `Path`, the selector text. A name that reads as a literal (`true`/`false` in any case) gets the
   `@` escape (030.4).
3. `SelectorType` is the type the path declares, computed by `TypesExtensions.GetPropertyType`, the same code the
   parser uses, so the two can't drift.
4. `IsCollection` and `ElementType` describe the node's own type, so `Phones.Number` is a collection of `string`.
5. The cycle guard ends the walk instead of hiding the property: a type already on the path is listed as a leaf.
6. Display names: a public `TypeDisplay.Name(Type)` writes C#-style names with keyword aliases (`int?`,
   `List<Phone>`, `string[,]`). Nodes have `TypeName` and `ElementTypeName`, and `FunctionMatch` has
   `ResultTypeName`. No built-in JSON shape: a caller maps to its own DTO. Error messages keep .NET names
   (`String`, `Int32`), since they're read by developers.
**Considered:**
- **Keeping the property's own type on each node and adding the declared type beside it.** Two types per node, and
  `After` needs the declared one anyway.
- **Using .NET names (`Int32`) for display too**, to match the error messages. Names a UI shows its users should
  read like the C# that declared the properties.
**Consequence:** the tree's shape and types change for collections and nullable values, which nothing outside the
tests used. Tests: 46 in `PropertiesExplorerTests` and `TypeDisplayTests`, including a cross-check that every
node's path parses (generic form) and builds (both forms) to the node's type, and that every collection node is
offered `AGGR_COUNT` by the catalog.

### 037: Target frameworks and the production versioning model (2026-11-26)
**Status:** accepted (2026-11-26). Settles D2.
**Context:** every project targets `net9.0` (`Directory.Build.props`), with EF Core and DI abstractions 9.x. The
roadmap recommended `net8.0` + `net9.0`. Both reached end of support on 2026-11-10; .NET 10 is the current LTS.
EF Core releases a major per .NET release, but its target framework doesn't always match it (EF Core 9 targets
`net8.0`), and `Microsoft.Extensions.*` keep the yearly numbering while multi-targeting.
**Decision:**
1. **`0.1.0-preview` ships on `net9.0`**, as the projects are today. No retargeting before the preview.
2. **From 1.0, a hybrid model:**
   - `Steverzag.QueryShaper.EntityFrameworkCore`: its major follows EF Core's major (EF Core 11 → 11.x), and it
     targets what that EF Core major targets. This is where the coupling is real: what translates changes per EF
     major.
   - `Steverzag.PropertySelectors` and `Steverzag.QueryShaper`: independent SemVer (032), multi-targeting every
     supported .NET version, adding and dropping targets on Microsoft's support schedule. Expression trees and
     `IQueryable` change little between releases, so a yearly major would announce changes that didn't happen.
   - Only the newest major of each package receives fixes.
3. The mapping between the EF add-on's major and the QueryShaper/PropertySelectors versions it pins (032) is
   written down per release, in the add-on's CHANGELOG.
**Considered:**
- **`net8.0` + `net9.0`** (the old recommendation). Both are out of support.
- **`net10.0` only for the preview.** Clean, but a retarget (and EF Core 10 for the lab migrations) isn't needed to
  ship a preview.
- **Every package's major follows .NET.** Clear support story, but it forces a yearly major on PropertySelectors
  with no breaks, makes a mid-year break wait for November or break the scheme, and conflicts with 032's
  "a break bumps the version".
- **Servicing several majors at once, as EF does.** Too much branch work for a solo maintainer.
**Consequence:** the preview runs on an out-of-support runtime; the README says so and names 1.0 as the point the
targets move. Phase 6 carries the move to the hybrid model.

### 038: No ambient configuration registry; an injected entry point is the direction (2026-11-26)
**Status:** accepted (2026-11-26). Settles D4.
**Context:** `AddQueryShaper<T>()` registers the `Mapper` and `BaseSearchConfiguration` in the container and also
copies them into the static `QueryShaperServices`, which `ApplySelect` and `ApplyBaseFilter` fall back to when no
instance is passed. The aim was an AutoMapper-like call site (configure once, call without passing it). The static
follows whichever container called `AddQueryShaper` last (`ConfigurationTests.TheStaticFallback_FollowsTheLastServiceCollection`),
so parallel test hosts, several hosts in one process and per-tenant configuration silently share or swap it; a
"nothing registered" test can't be written reliably; the plain `Dictionary` is written while other hosts read it.
The configuration itself is a snapshot that will be redesigned.
**Decision:**
1. **For `0.1.0-preview`: remove `QueryShaperServices`.** The `IMapper` parameter of `ApplySelect` and the
   `IBaseSearchConfiguration` parameter of `ApplyBaseFilter` become required. `AddQueryShaper` keeps registering
   both in the container, so callers inject them.
2. **Direction: one injected entry point, `IQueryShaper`**, carrying the mapper, the search configuration and future
   settings (guard rails, And/Or evaluation order). It's designed with the configuration redesign and the
   `QueryRequest` `Apply(request)` item, not before.
3. **A static default stays possible later, as an explicit opt-in** (e.g. `UseQueryShaperDefaults()`, Mapster's
   global-settings model), added only on demand. Adding it doesn't break anyone; removing a fallback after release
   would.
**Considered:**
- **Keep the static as a fallback** (the old recommendation). Easiest call site, but none of the problems go away,
  and removing it after release is breaking.
- **Design `IQueryShaper` now.** The configuration it would carry isn't settled yet.
- AutoMapper, the model the call site was based on, removed its static `Mapper` in v9 for the same reasons; its
  `IQueryable` projection (`ProjectTo`) has always taken the configuration explicitly.
**Consequence:** call sites that relied on the fallback pass the instance. `TheStaticFallback_FollowsTheLastServiceCollection`
becomes a check that the configuration is taken from what's passed. Unblocks the configurable And/Or evaluation
order, whose global setting goes on `IQueryShaper`.

### 039: One repository for the preview, one repository per product for production (2026-11-26)
**Status:** accepted (2026-11-26). Settles D6.
**Context:** both libraries share one repository and one solution (`Steverzag.Lab.sln`) by history, not by choice:
the work started as QueryShaper and PropertySelectors turned out to be a product of its own. `QueryShaper`
references PropertySelectors as a project, and the EF add-on references QueryShaper the same way. Most of the
remaining Phase 4 work touches both libraries.
**Decision:**
1. **`0.1.0-preview` ships from this repository.** Cross-library changes keep landing in one commit, tested together.
2. **When going to production (1.0), split into two repositories**, one per product: PropertySelectors in one;
   QueryShaper and its EF add-on in the other. QueryShaper then takes PropertySelectors as a package reference,
   so a change that needs both is a PropertySelectors release followed by a QueryShaper update. Each repository
   keeps the history of its own files, and `decisions.md` and the product docs are split along the same line
   (cross-cutting decisions are copied into both).
3. **For the preview, QueryShaper's package declares its PropertySelectors dependency explicitly** (a version range on
   the released minor, per 032), so packing never produces a dependency on an unreleased in-repo version.
**Considered:**
- **One repository for good** (as dotnet/efcore or `Microsoft.Extensions.*` in dotnet/runtime). Fewer moving parts,
  but the products have separate audiences (README, issues, NuGet project URL).
- **Split before the preview.** Every remaining cross-library change would become two releases while the APIs are
  still moving.
**Consequence:** Phase 5 gets the explicit dependency range; Phase 6 carries the split. The lab (`lab/`) is not a
product and goes to neither by default; where it lives after the split is decided then.
**Note (2026-11-27):** the preview packages point at this repository (`RepositoryUrl`, `PackageProjectUrl`, the
package READMEs, SourceLink), so it was made public and renamed from `exp-demo-worker` to
`steverzag/steverzag-dotnet-querying`, a name neutral between the two products. At the split, each new repository
sets its own URLs in its `Directory.Build.props`; versions already published keep pointing here.

### 040: Base search lookups must be strings (2026-11-26)
**Status:** accepted (2026-11-26). Settles D8.
**Context:** the base search runs `Contains(search)` on each lookup and calls `ToString()` first on a lookup that
isn't a `string` (`FilteringExtensions.CreateContainsExpression`), pinned for numbers by
`BaseSearchTests.NonStringLookup_IsSearchedAsText`. On a database column that's the provider's conversion, not the
text a user sees: a `DateTime` reads differently on SQLite, SQL Server and in memory, a `Guid`'s case varies, and
`bool`, `double` and enums depend on the provider too. A search can then match on one provider and silently match
nothing on another. (The filter conditions aren't affected: they take the text path only for `string` properties,
and reject `Contains` on dates.)
**Decision:**
1. **A base search lookup must declare `string` (or `string?`).** Any other type, a collection of strings included,
   is rejected with a clear message where the lookups are given: when the search is configured
   (`BaseSearchConfiguration.Configure<T>` / `ConfigureSearch`), and when `ApplyBaseFilter` receives lookups
   directly. A selector that produces a string (`Description|$FN_COALESCE("")`) is a string lookup.
2. The `ToString()` fallback is removed.
3. Integers are rejected too, although their text is stable: matching "20" against 200 isn't what a search box
   should do. Other types can be allowed later after a provider check; that's additive.
**Considered:**
- **Keep it and document the provider dependence.** The silent mismatches stay.
- **Strings and integers.** Stable text, but substring matching on numbers surprises more than it helps.
- **Date-aware search** (search text that reads as a date matches a range on date lookups). Useful, but needs
  format and culture rules; kept as a Phase 6 enhancement.
**Consequence:** `NonStringLookup_IsSearchedAsText` becomes a rejection test. Anyone who wants a non-string
property in the search writes a lookup that produces a string.

### 041: The `QueryRequest` contract and the `IQueryShaper` entry point (2026-11-27)
**Status:** accepted (2026-11-27). Builds on 038.2; settles the JSON conversion that 008.3 deferred.
**Context:** a client can't send a query today. Nothing binds from JSON: `PropertySelector` only has implicit
operators, `FilterValue` has private fields and constructors, `FilterNode` is abstract, and the enums bind as numbers.
Calling code chains `ApplyBaseFilter`, `ApplyLogicsFilter`, `ApplyOrder`, `ApplySelect` and `Paginate` itself and
passes the mapper and the search configuration by hand (038.1). `PaginationParameters` (default 10, max 50, clamping)
is internal and unused. A JSON value carries no .NET type: `"2026-11-01"` is a string, but `FilterValue`'s `DateTime`
cast only accepts the `DateTime` kind, so today a date can't be filtered from JSON at all.
**Proposal:**
1. **One non-generic request type**, the same for every entity, bindable with `[FromBody]`:
   ```csharp
   public sealed record QueryRequest
   {
       public string? Search { get; init; }
       public IReadOnlyList<FilterNode> Filters { get; init; } = [];
       public IReadOnlyList<OrderParameters> Order { get; init; } = [];
       public PageRequest? Page { get; init; }
   }
   public sealed record PageRequest(int Index, int Size);
   ```
   ```json
   {
     "search": "phone",
     "filters": [
       { "field": "Price", "condition": "GreaterThan", "value": 10 },
       { "connector": "Or", "filters": [
           { "field": "Created", "condition": "GreaterThanOrEqual", "value": "2026-11-01" },
           { "field": "Tags", "condition": "ContainsAny", "value": ["new", "sale"] } ] }
     ],
     "order": [ { "field": "Created", "direction": "Descending" } ],
     "page": { "index": 2, "size": 20 }
   }
   ```
   - `search` uses only the **configured** base search for the type (`IBaseSearchConfiguration`). The client can't
     send lookups, because choosing which columns are searched is the server's job (see the Phase 6 note on
     searching every string property). `FilterParameters.SearchLookups` stays for use from code.
   - Grouping and aggregation (`ApplyGrouping`/`ApplySelect` → `SelectResult`) are **out**. They change the result
     type, and their request shape is a separate design. They can be added later as `QueryRequest.Aggregate`
     without breaking anything.
2. **The JSON names are the C# names, and the C# names get shorter.** This is pre-release, and Phase 4 is where
   the surface is shaped. `ConditionNode.FieldSelector` → `Field`, `ConditionNode.FilterCondition` → `Condition`,
   `FilterNode.FilterLogicOption` → `Connector`, and `OrderParameters(OrderBy, OrderDirection)` →
   `(Field, Direction)`. They're serialized in camelCase under ASP.NET's web defaults. `connector` defaults to `And`
   and is ignored on the first node (as in `CombineNodes`). `direction` defaults to `Ascending`.
3. **The converters live in QueryShaper and are attached with `[JsonConverter]`**, so ASP.NET binds the request
   with no setup:
   - `PropertySelector`, on `Field` (a property-level attribute): read from a JSON string through the non-generic
     implicit operator. A `SelectorParseException` is rethrown as `JsonException` with the selector's message, so
     the client gets a 400 with a JSON path rather than a 500. PropertySelectors itself stays untouched (001). A
     converter there can be added later.
   - `FilterNode`: the two kinds are told apart by shape, as planned. If `filters` is present it's a `GroupNode`,
     otherwise a `ConditionNode`. A node with both `filters` and `field` is rejected. No `"type"` discriminator is
     needed. `GroupNode`'s existing guards (an empty group, null nodes) surface as `JsonException`.
   - `FilterValue`: read from the JSON token alone.
     - A string becomes `String`.
     - A number that fits `long` and has no fraction becomes `Integer`. Any other number becomes `Decimal`, or
       `Double` if it's outside `decimal`'s range.
     - `true`/`false` becomes `Bool`.
     - An array of those becomes `Enumerable`.
     - `null` becomes a null `Value`.
     - An object or a nested array is rejected.
   - The request's own enums (`FilterCondition`, `LogicalConnector`, `OrderDirection`) are read by name, through
     `JsonStringEnumConverter<T>` on the enum. Numbers are rejected (`allowIntegerValues: false`). This doesn't
     touch filter **values**: an enum property still accepts its underlying number (008.4). Why names only:
     - The members have implicit values, so a number follows their order. Inserting a member (say `Between` after
       `LessThanOrEqual`) would shift every later one, and `"condition": 6` would silently change meaning. With
       names, a new member is additive, as 032 requires.
     - System.Text.Json binds an undefined number (`"condition": 99`) without complaint, and it would fail later,
       deep in the builder. That's the silent reinterpretation 009 removed.
     - Names are readable in logs and bug reports.
     **Note (2026-11-27):** as implemented, the converter is `NameOnlyEnumConverter<T>`, on the enum **and on the
     request shapes' properties** (`condition` and `connector` in `FilterNodeJsonConverter`, `direction` in
     `OrderParametersJsonConverter`). With the attribute only on the enum, an app that added `JsonStringEnumConverter`
     to its JSON options (a common line in ASP.NET apps) replaced it, because a converter in the options outranks one on
     a type: numbers were accepted again, a bad name got System.Text.Json's message naming
     ``System.Nullable`1[…FilterCondition]``, and a camelCase policy changed the written names. A converter on a property
     outranks the options. Pinned by `JsonBindingTests` under a global `JsonStringEnumConverter`, plain and camelCase.
     - Accepting numbers later (explicit, frozen member values, with undefined numbers rejected) is additive;
       removing them after release would be breaking.
4. **A string is converted to the property's type when the filter is built** (target typing, 008.3). The converter
   can't see the property, so the filter builder converts a `String` value when the property is `DateTime`,
   `DateOnly`, `TimeOnly`, `TimeSpan`, `DateTimeOffset` or `char`. That's how `Guid` (029) and enum names (008.4)
   already work, and it applies to single values and list elements alike.
   - Parsing is strict and culture-invariant, ISO 8601 only: `yyyy-MM-dd`,
     `yyyy-MM-ddTHH:mm:ss[.fffffff][Z|±hh:mm]`, `HH:mm[:ss[.fffffff]]`, and the constant `c` format for `TimeSpan`.
     A `char` comes from a one-character string.
   - A string that doesn't parse throws `FilterConditionAndValueNotSupportedException` naming the field.
   - This is additive: values that are already typed in code behave as before. What a `Z` or an offset means for a
     `DateTime` property is settled, with tests, when this is built.
5. **`IQueryShaper`, registered by `AddQueryShaper`**, carries the mapper, the search configuration and the options.
   It's granular: each part of a request can be applied on its own, and `Apply` is just those parts in order.
   ```csharp
   public interface IQueryShaper
   {
       IQueryable<T> ApplySearch<T>(IQueryable<T> source, string? search);
       IQueryable<T> ApplyFilters<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters);
       IQueryable<T> ApplyOrder<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order);
       IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source);
       PageRequest ResolvePage(PageRequest? page);                                       // defaults and limits

       IQueryable<T> Apply<T>(IQueryable<T> source, QueryRequest request);               // search → filters → order
       IQueryable<TOut> Apply<TIn, TOut>(IQueryable<TIn> source, QueryRequest request);  // … then map
   }
   // core: Paginate(this IQueryable<T>, PageRequest), plus ApplyPaged<T> / <TIn, TOut> as extensions on IQueryShaper
   // EF:   PaginateAsync(this IQueryable<T>, PageRequest, ct), plus ApplyPagedAsync<T> / <TIn, TOut>
   ```
   - The order of operations is base search → filters → order (all on `TIn`) → map → page. Selectors name the
     **source** type's properties, as they do today, and that's what EF translates. Letting clients use the DTO's
     names is a later feature: an allow-list with aliases belongs with the guard rails.
   - An empty request is valid: no search, no filters, no order, and the default page. An empty part is a no-op,
     so a request with only filters only filters.
   - Each granular method validates its input and applies the options exactly as `Apply` does for that part, so
     every route through `IQueryShaper` gets the same checks and, later, the same guard rails.
   - The interface's methods share names with the extensions (`ApplyFilters`, `ApplyOrder`). That's acceptable:
     one is an instance method, the other an extension in another namespace (`Configuration` vs. `Filtering`).
6. **Two public layers: the extensions are the trusted layer, `IQueryShaper` the guarded one.**
   - The extension methods (`ApplyBaseFilter`, `ApplyLogicsFilter`, `ApplyOrder`, `ApplySelect`, `Paginate`)
     stay public. They turn values built in code into expressions, with no dependency injection, no options and
     no guard rails. That keeps today's lightweight use, and the lab and the tests keep using them directly.
   - `IQueryShaper` is a thin layer over them: it validates, reports paths, applies the options and the guard
     rails, then calls the extensions. No filtering, ordering or paging logic lives in it, so a change lands in one
     place. Both layers fall under 032's contract.
   - The README and the extensions' XML docs say it plainly: the extensions are for trusted input built in code;
     client requests go through `IQueryShaper`. Passing client input straight to an extension bypasses the
     guard rails.
   - Later, additive: extension overloads that take the guard-rail options explicitly
     (`query.ApplyFilters(filters, options)`), for callers who want the protection without dependency injection.
7. **`IQueryShaper` validates its whole input before building anything, and reports where each problem is.**
   - Each selector is first parsed again against the source type (`PropertySelector<TIn>`), so the generic form's
     parse-time typing (018) catches unknown properties and type mismatches, with their positions.
   - Every failure, in a selector or a filter value, is thrown as a new `QueryRequestException`. It carries a `Path`
     in the request (`filters[1].filters[0].field`, `order[0].field`, `page.size`) and the original exception as its
     `InnerException`. A server maps that one type to a 400.
   - The path is relative to what the method received: `filters[1].field` from `Apply`, `[1].field` from
     `ApplyFilters`.
   - A non-blank `search` on a type with no search configured stays `InvalidOperationException` (010.8). That's a
     server bug, not a bad request.
8. **Options go through `Microsoft.Extensions.Options`.** `AddQueryShaper<TConfiguration>(Action<QueryShaperOptions>?
   configure = null)` calls `services.Configure`, so several calls compose in the standard way.
   - For this decision the options hold only the paging settings: `DefaultPageSize` (10) and `MaxPageSize` (100).
   - A requested size above the maximum is **rejected** (`QueryRequestException` at `page.size`), not clamped, in
     line with 009.
   - A request with no `page` gets index 1 and the default size, so a request can never return every row.
   - The guard rails (the allow-list, depth, the filter count) and the evaluation order (the 007 follow-up) become
     properties on the same options class later.
9. **`PaginationParameters` is deleted.** `PageRequest` and the options replace it.
**Considered:**
- **A generic `QueryRequest<T>`** whose converters parse typed selectors at bind time. Errors would come with a
  JSON path for free, but `FilterNode` would need a generic twin and every endpoint a type argument. Point 7 gets
  the same typing at `Apply` time.
- **Only a global `Apply` on `IQueryShaper`.** A caller who wants only the filters would have to use the raw
  extensions and lose the validation and, later, the guard rails, which would be a security gap.
- **Making the extensions internal**, so `IQueryShaper` is the only way in. Every user would need dependency
  injection just to filter a query, and the lab and the tests would have to go through the container.
- **Verb-only names on the interface** (`Filter`, `Order`, `Search`) to tell it apart from the extensions. Possible,
  but different names for the same operation are harder to learn than the same name on two layers.
- **Enum numbers on the wire.** See point 3: they follow member order and let undefined values through.
- **A `"type"` discriminator with `[JsonPolymorphic]`.** It's built in, but clients have to write
  `"type": "condition"` on every node, and it has to come first in the object.
- **`FilterValue` holding a `JsonElement`**, converted when the filter is built. It keeps the JSON exactly, but it
  ties the filter builder to System.Text.Json, and values built in code and from JSON would follow two paths.
- **Clamping an oversized page** (GitHub's model). Friendlier, but a client that asks for 500 and silently gets 100
  can't tell it has missed rows.
- **GET, with the request in the query string.** Not for the preview: the filter tree doesn't fit query-string
  binding. A single `?q=` JSON parameter can be added later on top of the same converters.
**Consequence:**
- Point 2 is a breaking rename. It touches every test and lab call site that builds a `ConditionNode` or
  `OrderParameters`.
- New dependency: `Microsoft.Extensions.Options`, a framework package like the DI abstractions already referenced.
- The EF add-on gains `PaginateAsync(PageRequest)` and `ApplyPagedAsync`.
- Tests:
  - converter round-trips and rejections for each shape and each value kind;
  - string-to-type conversion for each date/time type, with valid and invalid input;
  - `Apply` on SQLite producing the same SQL as the hand-chained extensions;
  - `Path` for each place a failure can happen, from `Apply` and from each granular method;
  - each granular method producing the same SQL as its part of `Apply`;
  - paging defaults, the cap and the empty request.
- Docs: the README and the extensions' XML docs state the two-layer rule (point 6). This is the one exception to
  holding XML docs back until the Phase 4 pass, since it's a security note.

**Implemented (2026-11-27).** As written, with these details settled while building it:
- **Where things live.** `IQueryShaper`, `QueryRequest`, `PageRequest` and `QueryShaperOptions` are in the root
  namespace `Steverzag.QueryShaper`, not `Configuration` (point 5's note on names still holds: the extensions are in
  `Filtering`, `Ordering`, …). `QueryRequestException` is in `Exceptions`. The implementation, `DefaultQueryShaper`,
  is internal; the converters are internal in `Serialization`.
- **`PageRequest(int Index = 1, int? Size = null)`**, not `(int Index, int Size)`. A client can send
  `{ "page": { "index": 3 } }` and get the default size, instead of a 0 that would have to mean "default".
  `Paginate(PageRequest)` and `PaginateAsync(PageRequest)` need a size, and say to use `ResolvePage` if it's missing.
- **The JSON path of a binding error.** A custom converter can't see the path above it, and a nested `Deserialize`
  restarts at `$`. So `JsonException.Path` points at the **top-level** filter (`$.filters[1]`), and the message
  names the place inside it (`… (at 'filters[0].condition' in this filter)`). The converter reads the whole node into
  a plain recursive shape in one call, so the inside paths are System.Text.Json's own. Errors in `order` and `page`
  have their exact path.
- **`condition` is required in JSON.** Leaving it out would otherwise default to `Equals` (the enum's 0), the kind
  of silent reinterpretation 009 removed. A null node in a group is "A filter can't be null." with its place.
- **`OrderParameters` has a converter too**, so a missing `field` is a `JsonException`, not an
  `ArgumentNullException` from the constructor (a 500). Its `Field` stays a string; it's parsed when ordered.
- **Text conversion.** A `DateTime` with `Z` or an offset becomes UTC; one without is taken as written (Kind
  `Unspecified`). `DateTimeOffset` requires `Z` or an offset. `Guid` text is now accepted in lists too (it already was
  for single values), since JSON can only send a Guid as a string. `TimeSpan`, `DateTimeOffset` and `char` have no
  single-value filter branch, so their text conversion applies in lists only.
- **Error mapping in `IQueryShaper`.** `SelectorParseException` → `.field`; `FilterNotSupportedException` →
  `.condition`; `FilterConditionAndValueNotSupportedException`, `InvalidCastException`, `FormatException` and
  `ArgumentException` (an empty list) → `.value`. Anything else passes through unwrapped: it's a bug, not a bad
  request. The extensions still throw their own exceptions.
- **Options are validated when `IQueryShaper` is first resolved** (`InvalidOperationException`: a size below 1, or a
  default above the maximum), not at `AddQueryShaper`, because the standard options pattern lets later calls change
  them.
- **Enums.** A small name-only converter instead of `JsonStringEnumConverter`, which can't be told through an
  attribute to reject numbers, and which would also accept comma lists (`"Equals, NotEquals"`).
- Tests: 152 in `tests/Steverzag.QueryShaper.Tests/Requests/`. 58 in `JsonBindingTests`: shapes, rejections, value
  kinds, enums, paths, round trip. 46 in `TextValueConversionTests`, on SQLite plus `DateTimeOffset` in memory.
  48 in `QueryShaperTests`: registration and options, the same SQL as the hand-chained extensions for `Apply` and
  each granular method, every error path, paging, and EF `ApplyPagedAsync`. All 701 existing QueryShaper tests pass
  after the rename.

### 042: A `MemberFilter` hides members from the tree and rejects them in client selectors (2026-11-27)
**Status:** accepted; implemented (2026-11-27). Follows the member-filter item agreed 2026-11-26.
**Context:** `SelectorsMetaDataTree` lists everything a selector path can reach, which is right for in-memory data. On a
database it offers members that don't translate, or translate wrongly, and a client can send any of them whatever the UI
offers. What translates depends on the provider, and PropertySelectors can't know it (006).
**Decision:**
1. **One rule for both jobs.** `MemberFilter` (root namespace) has `All` (the default), `Portable`, `Allows(type,
   property)`, `Except(hide)`, `Only(allow)` and `IsAll`. The type passed is the one the member is read from: the
   underlying type of a nullable, the element of a collection projection.
2. **The tree:** `ExplorePropertiesTree(maxDepth, filter = null)` skips a hidden member and its subtree.
3. **Parsing:** `filter.Parse<T>(selector)` parses in the generic form with the filter active, and
   `TypesExtensions.GetPropertyType`, which resolves every property path the generic form parses, checks each member.
   So the head, a piped segment, function arguments, arithmetic operands and ordering arguments are all covered, and the
   error is a `SelectorParseException` at the member's position: "Property 'Ticks' on 'DateTime' is not allowed."
   The filter is a thread-static scope like `SelectorLimits`' counters. It's active only inside `Parse<T>`, so a plain
   parse is unchanged. The parsed selector is checked, not the built expression, because built-in functions produce
   member accesses of their own that the client never wrote.
4. **QueryShaper:** `QueryShaperOptions.MemberFilter`, default `All`. `IQueryShaper` parses every `field` in `filters`
   and `order` through it (`OrderParameters<T>` included), so a hidden member is a `QueryRequestException` at the
   field's path. The configured search and the mapper are server configuration and aren't filtered. A null filter
   fails when the shaper is resolved. The extensions, the trusted layer (041.6), don't filter.
5. **`Portable` is an allow-list for the framework date and time types only** (`DateTime`, `DateTimeOffset`,
   `DateOnly`, `TimeOnly`, `TimeSpan`). Any member not listed is hidden, so a member a future .NET adds stays hidden
   until it's probed. Other types are untouched. Its contents come from a probe on SQLite, SQL Server 2022 and
   PostgreSQL 17 (`tests/Steverzag.ProviderTests`, Testcontainers). The probe filters `member == value` for every
   distinct seeded value, through a plain and a nullable column, and compares the rows with the same expression in
   memory over the rows as read back. A filter is used rather than a projection, because EF evaluates an
   untranslatable final projection on the client without saying so.
   - In: `DateTime` `Year`, `Month`, `Day`, `Hour`, `Minute`, `Date`, `DayOfYear`; `DateOnly` `Year`, `Month`,
     `Day`, `DayOfYear`.
   - Out, with the reason:
     - `Second` (on `DateTime`, `DateTimeOffset` and `TimeOnly`; `TimeSpan.Seconds`): **wrong rows on PostgreSQL**.
       It rounds the fractional second instead of truncating it, so `23:59:59.999` gives 60.
     - `DayOfWeek`: not translated on SQL Server.
     - `Millisecond`: not translated on PostgreSQL.
     - `DateTime.TimeOfDay`: wrong rows on SQLite (the `TimeSpan` text format, as in 028).
     - `DateTime.Ticks`: wrong rows on SQLite, not translated elsewhere.
     - `Kind`, `Microsecond`, `Nanosecond`: not translated anywhere.
     - Every `DateTimeOffset`, `TimeOnly` and `TimeSpan` member: SQLite translates none of them.
   - The seeds are limited by storage: PostgreSQL's `timestamptz` takes only UTC offsets, and SQL Server stores a
     `TimeSpan` as `time` (under a day). The full matrix is printed by the probe's `Report` tests.
**Considered:**
- **Checking the built expression** with a visitor. It needs no parse hook, but it would blame the client for member
  accesses that built-in functions emit, and its errors have no position.
- **Walking the parsed tree** after parsing. It would duplicate the generic form's type resolution (projection,
  lifting, the argument scope of 031), and the tree doesn't keep positions.
- **A deny-list preset** (`Ticks`, `Kind`, `Nanosecond`). Simpler, but a new or forgotten member would be offered by
  default.
- **`Portable` as QueryShaper's default.** Safer for EF users, but it would break selectors that work on the provider
  in use today. It's opt-in.
**Consequence:** additive. Docker is needed to run the provider tests locally, and CI runs them (GitHub's Ubuntu
runners have it). Still to do: a matching rule for functions in `FunctionCatalog`, and a provider-specific preset from
the EF add-on. Both fit the same class later. Tests: 52 in `MemberFilterTests` (PropertySelectors), 13 in
`MemberFilterRequestTests` (QueryShaper), and 6 in `Steverzag.ProviderTests` (per provider: every allowed member filters
correctly, and the report).

### 043: Typed member rules, and one rules class per entity (2026-11-27)
**Status:** accepted; implemented (2026-11-27). Builds on 042.
**Context:** 042's only way to name a member was a predicate over `(Type, PropertyInfo)`. It's easy to write one that
checks only `property.Name`, which hides that name on every type the shaper handles. And a project with many entities
would end up with every rule in one place.
**Decision:**
1. **Typed rules on `MemberFilter`:** `Hide<T>(params Expression<Func<T, object?>>[])`,
   `Only<T>(params Expression<Func<T, object?>>[])` and `For<T>(Action<MemberRulesBuilder<T>>)`, whose builder has the
   same `Hide` and `Only`. The type is part of the rule, not of the filter. The filter stays global, and a rule on
   `Customer` applies wherever `Customer` is reached, including from another root (`Orders.Customer.PasswordHash`).
2. **Matching:** a rule applies when the type the member is read from is `T` or derives from it, and the property has
   the same name. So it covers derived types (and a `new` member with that name), but not `T`'s base types or siblings.
   `PropertyInfo` equality isn't used, because reflection returns a different object for an inherited property seen
   from a derived type.
3. **Lambdas:** only a direct property of the parameter (`x => x.Name`, with the compiler's `Convert` for value types).
   A nested path (`x => x.Home.Street`) is rejected with a hint to use `For<Address>`, because the engine can only say
   "`Street` on `Address`", which would hide it everywhere, not just under `Home`. Fields, methods, constants, other
   variables and an empty list are rejected too. Every error is an `ArgumentException` when the filter is built,
   which is at startup.
4. **Composition:** each call returns a new filter that must also pass the new rule, so the strictest result wins.
   `Hide`s add up, two `Only` lists on one type intersect, and `Only` plus `Hide` removes the hidden member from the
   allowed ones. A builder kept after `For` returns can't change the filter, because the rules are copied when it's built.
5. **One class per entity:** `MemberRules<T>` with `Configure(MemberRulesBuilder<T>)`, like EF's
   `IEntityTypeConfiguration<T>`. `Apply(params MemberRules[])` adds instances with no reflection.
   `ApplyFromAssembly(assembly)` adds every non-abstract, non-generic `MemberRules<T>` with a public parameterless
   constructor, ordered by full name (the result doesn't depend on the order). The non-generic `MemberRules` base can't
   be subclassed outside the library.
6. The predicate `Except`/`Only` stay, for rules no lambda can name, such as an attribute of the caller's own
   (`p.IsDefined(typeof(SensitiveAttribute))`). The library ships no attribute: entities often live in a project that
   shouldn't reference a query library.
**Considered:**
- **A filter bound to a root type** (`MemberFilter.PortableOf<Customer>()`). It reads well, but the filter is global,
  so it would suggest the rules apply only to `Customer` queries. Per-root filters are a separate feature: an
  overload on `IQueryShaper` or named options, if a project needs different rules per endpoint.
- **Lambdas read as paths** (hide `Street` only under `Customer.Home`). It would need the check to know the path from
  the root, which pipes and argument scopes (031) make fragile.
- **Throwing on a second `Only` for the same type.** Stricter, but it makes splitting rules across modules awkward.
  Intersecting fails safe.
- **Trimming annotations on `ApplyFromAssembly`.** The library has none yet, `SelectorRegistry.RegisterAssembly`
  included. They belong to one pass over the whole library. `Apply` is the trim-safe route.
**Consequence:** additive. Tests: 16 in `MemberRulesTests` (PropertySelectors). `MemberFilterRequestTests` now uses
the typed form.

### 044: One date/time member deep, `MemberContext`, and provider presets (2026-11-27)
**Status:** accepted; implemented (2026-11-27). Corrects 042.5 (what `Portable` promises) and builds on 043.
**Context:**
- **A probe of two-step chains found that 042's `Portable` was wrong.** On SQL Server `CreatedAt.Date.Hour` and
  `.Date.Minute` fail: EF turns `Date` into a SQL `date`, and SQL Server rejects `DATEPART(hour, date)`. `Portable`
  allowed both, because a filter decided per (type, member), and `Hour` on `DateTime` is fine on a real column.
  Translation depends on the database type of the value, and that depends on the member before it. 042's tests
  missed it: they probed members on columns only, and the explorer stops at a type it has already visited, so
  `At.Date` is a leaf.
- **The same probe, for wider presets, found more:**
  - SQL Server: `DateTimeOffset.Date` followed by `Hour`, `Minute`, `Second`, `Millisecond` or `TimeOfDay` fails the
    same way.
  - PostgreSQL: `TimeOfDay` becomes `time`, and `.Days` on it errors ("unit "day" not supported"), while
    `.TotalDays` gives wrong rows.
  - Every broken chain is useless in practice: `Date.Hour` and `TimeOfDay.Days` are always 0, and
    `TimeOfDay.Hours` is just `Hour`.
- **SQLite only:** the first probe found SQLite translates no member of `DateTimeOffset`, `TimeOnly` or `TimeSpan`, so
  `Portable` allows none of them. Projects that use SQLite only in tests asked for wider presets.
- **The docs claimed something untested:** they said such a value "can still be selected and compared", but whole
  values had never been probed.
**Decision:**
1. **`MemberContext(Type, Property, Source, SourceType)` is public.** `Allows(MemberContext)`,
   `Except(Func<MemberContext, bool>)` and `Only(Func<MemberContext, bool>)` sit next to the `(Type, PropertyInfo)`
   overloads; a lambda's parameter count picks the overload.
   - `Source` is the property the value was read from, `SourceType` the type it was read on. Both are null on the root,
     after a function or after a literal.
   - Inside a path, the source is the previous segment. Across `|` and out of a parenthesized group, it's the last
     property of the path before. The generic `Chain` records that before parsing a path part, and
     `GetPropertyType` reads it.
   - A path remembers its last property in a `ConditionalWeakTable`, only while a filter is active. So record
     equality and plain parses are untouched.
   - In the tree, a node's source is its parent.
2. **`Portable` is one date/time member deep.** A member of one of the five types can't be read from a value that
   another member of those types produced. The error says why: "… is not allowed after 'Date'." `CreatedAt.Date`
   stays, which keeps the most useful member. Rejected alternatives: hiding `Date` and `TimeOfDay` instead, or
   probing and allow-listing chain by chain.
3. **Provider presets** in the EF add-on: `ProviderMemberFilters.Sqlite`, `.SqlServer` and `.PostgreSql`, plus
   `For(DbContext)` and `For(string providerName)`. An unknown provider throws `NotSupportedException` and points to
   `Portable`.
   - They're built from the public typed API (`Only<T>` and a context `Except`), so they show it works for a
     package outside PropertySelectors.
   - Each preset allows a member if it gives the right rows on that provider through a plain and a nullable column,
     and each is one member deep. The contents are in query-shaper.md.
   - Out on the provider where they fail: `Second` on PostgreSQL (it rounds), `TimeOfDay` on SQLite (wrong rows),
     `Ticks`, and `DayOfWeek` on SQL Server.
4. **Whole values aren't members, so no filter restricts them.** They're probed and documented. On SQLite,
   `DateTimeOffset` and `TimeSpan` support only `==`: `>` and `<` aren't translated, and ordering throws
   `NotSupportedException`. Everything else (`==`, `>`, `<`, ordering on all five types) works on all three providers.
5. **What the provider tests pin, per provider:**
   - every path in the filtered tree, for `Portable` and for the preset, filters correctly;
   - every two-step chain the filter accepts, dotted and piped, filters correctly;
   - the preset allows exactly the members that pass on columns, so an EF update that changes what translates fails
     in either direction;
   - `Portable` is exactly what all three presets allow;
   - whole values behave as documented.
**Considered:**
- **Per-pair rules** (hide `Hour` only after `Date` on SQL Server). They'd be precise, but every new pair needs
  probing, and the pairs it would allow are all useless.
- **Keeping the chain rule internal**, with `InternalsVisibleTo` for the EF package. Cross-package internals couple
  the versions, and the same kind of rule is useful to callers.
**Consequence:**
- **Breaking against 042, before any release:** `Portable` now rejects `CreatedAt.Date.Year` and similar chains.
- Members read from a function result are checked by type only, and no probe covers them.
- Tests:
  - 21 more in `MemberFilterTests`: chains through `.`, `|`, groups, arguments and arithmetic; what a context
    predicate sees; context rules; no leaking across functions or parses; the tree.
  - The provider tests: 27 in all, 8 per provider plus 3 that need no database.

### 045: An order on a type the database can't sort is a request error (2026-11-27)
**Status:** accepted; implemented (2026-11-27). A guard rail for the item in Phase 4. Builds on 044.4.
**Context:** member filters only cover members. On SQLite, `"order": [{ "field": "StartsAt" }]` on a `DateTimeOffset`
passed every check, then EF threw `NotSupportedException` when the query ran. A server reports that as a 500, not a
400. A probe ordering 19 types on each provider found four that SQLite can't `ORDER BY`: `decimal`, `ulong`,
`DateTimeOffset` and `TimeSpan`. `UseDecimalMathAsDouble` doesn't change that. SQL Server and PostgreSQL sort every
probed type.
**Decision:**
1. **`QueryShaperOptions.UnsortableTypes`** (`ISet<Type>`, empty by default, so nothing changes until it's filled).
   `IQueryShaper` checks the **built** type of every `order` field, with a nullable unwrapped. Functions are covered
   too, so `Price|$FN_MATH_ROUND` and `$FN_MATH_MAX(Price, 1)` are caught as `decimal`. A match is a
   `QueryRequestException` at `order[i].field`: "'Price' can't be ordered: the database can't sort decimal values."
   - Filters aren't affected.
   - The trusted extensions don't check, as for the other guard rails (041.6).
   - A null set fails when the shaper is resolved.
2. **`ProviderUnsortableTypes`** in the EF add-on: `Sqlite` (the four types), `SqlServer` and `PostgreSql` (empty),
   plus `For(context)` and `For(providerName)`. They're read-only sets that callers add to the option
   (`o.UnsortableTypes.UnionWith(…)`), so their own value types can join them.
3. **Sorting in a different order isn't blocked.** SQL Server's `uniqueidentifier` order and PostgreSQL's
   nulls-last are consistent, just not .NET's, so they're documented, not rejected.
4. **The provider tests pin it:** each set is exactly the probed types the provider can't order, and with the set,
   every probed column ordered through `IQueryShaper` is either rejected up front or runs.
**Considered:**
- **A per-provider preset object holding both the member filter and the unsortable types**
  (`o.UseProvider(name)`). One line, but it would replace a `MemberFilter` the caller had already set. Two explicit
  lines compose better. It can be added later.
- **Rejecting non-scalar orders** (a navigation, a collection) in the same check. It's a different failure, and a
  type with a value converter can be sortable, so it would need its own design.
**Consequence:** additive. Tests: 10 in `OrderGuardTests` (QueryShaper, SQLite), and 6 in the provider tests (2 per
provider). The provider tests now have a `Scalar` entity with one column per common scalar type.

### 046: A cap on the number of filters, groups included (2026-11-27)
**Status:** accepted; implemented (2026-11-27). A guard rail for the item in Phase 4.
**Context:** a request could carry any number of filters. Each one is parsed, validated and built into the
`WHERE` clause, so one request could make the server do unbounded work and send the database an unbounded query.
The validation and the build recurse into groups. JSON binding stops at System.Text.Json's `MaxDepth` (64 by
default, unless the host raises it), but a deep enough tree built in code could overflow the stack.
**Decision:**
1. **`QueryShaperOptions.MaxFilters`** (`int`, default 50). `IQueryShaper.ApplyFilters` (and so `Apply`) counts
   **every node**, groups included, and rejects one more than the cap with a `QueryRequestException` at `filters`
   (`""` through `ApplyFilters`): "A request can have at most 50 filters, groups included."
2. Because groups count, the depth is at most the cap too, so no separate depth option is needed.
3. The count is iterative and stops at the first node over the cap, before any selector is parsed. A huge or very
   deep tree is rejected cheaply and without recursion.
4. A value below 1 fails when the shaper is resolved. The trusted extensions don't check (041.6).
**Considered:**
- **Counting only conditions.** Closer to what a client calls a filter, but a chain of single-item groups would be
  one filter at any depth, so it would need a second, depth option.
- **A separate `MaxFilterDepth`.** More control, but one number is easier to set and covers both shapes.
**Consequence:** additive, but a request with more than 50 nodes that used to run is now a 400. Tests: 13 in
`FilterLimitTests` (QueryShaper, SQLite).

### 047: A hidden member is reported like a missing one (2026-11-27)
**Status:** accepted; implemented (2026-11-27). Found while writing the security note (Phase 4).
**Context:** `MemberFilter.Parse<T>` reported a hidden member as "Property 'PasswordHash' on 'User' is not
allowed." and a missing one as "… was not found …", so a client could tell that a hidden member exists. Worse, the
case-sensitivity hint was built before the filter ran, so `passwordHash` got "Property names are case-sensitive:
'PasswordHash'." even when that member was hidden. QueryShaper sends these messages to the client (`Detail`).
**Decision:**
1. A hidden member throws the same `SelectorParseException` as a missing one: the same message
   ("Property 'X' was not found on type 'T'."), position, token and selector.
2. The case hint leaves out every member the active filter hides, checked with the same `MemberContext` (type,
   property, source) as the member itself, so a rule on `Source` hides the hint too. With no filter active, the
   hint is unchanged.
3. The real reason ("… is not allowed." / "… is not allowed after 'Date'.") is kept as the `InnerException`, for logs
   and debugging. QueryShaper's `Detail` is the outer message, so the reason doesn't reach the client unless the
   server sends inner exceptions.
**Considered:**
- **An option to keep the explicit message for trusted callers.** More API for a debugging aid that the inner
  exception already gives.
- **Keeping "not allowed after 'Date'" visible**, since the portable date members aren't secret. But a rule on
  `Source` can hide something that is, and one uniform rule is easier to trust.
**Consequence:** breaking for callers that matched on "is not allowed" in `Detail`/`Message`: read the
`InnerException` instead. A hidden date member such as `Created.Ticks` now reads "was not found", although the
property exists on `DateTime`; the inner reason says why.

### 048: Caps on orders, search length and list values (2026-11-27)
**Status:** accepted; implemented (2026-11-27). Closes the open question left by 046.
**Context:** after `MaxFilters`, three parts of a request were still bounded only by the request body: the number
of `order` entries (each one is parsed, type-checked and becomes an `ORDER BY` term), the length of `search` (one
`LIKE` per configured lookup), and the values in a list condition (sent as one JSON parameter, but each one is
converted and the database expands them).
**Decision:**
1. **`MaxOrders`** (default 10). `ApplyOrder` rejects more with a `QueryRequestException` at `order` (`""` through
   `ApplyOrder`): "A request can have at most 10 orders, not 11." Checked before any field is parsed.
2. **`MaxSearchLength`** (default 200 characters). `ApplySearch` rejects a longer `search` at `search` (`""` through
   `ApplySearch`): "The search can be at most 200 characters long, not 201." The raw length counts, so a blank
   search that would be ignored is still rejected when it's too long.
3. **`MaxListValues`** (default 100). Each `In`, `NotIn`, `ContainsAny` or `ContainsAll` list is counted on its own,
   after its field is checked, and a longer one is rejected at that condition's `value`: "A list can have at most
   100 values, not 101." Lists built in code and passed to `IQueryShaper` are checked too.
4. Each cap must be at least 1, checked when the shaper is resolved. The trusted extensions don't check (041.6).
**Considered:**
- **A total across all lists.** Closer to the real cost, but a per-list cap is easier to explain in an error and to
  set for one field.
- **A cap on the length of every string value.** Left out for now: it overlaps the request size limit and would
  need a sensible default per condition. The security note says so.
**Consequence:** additive, but requests over the new defaults that used to run are now a 400. Tests: 26 in
`RequestCapsTests` (QueryShaper, SQLite).

### 049: The public API audit: what stays public, and how the surface is locked (2026-11-27)
**Status:** accepted; implemented (2026-11-27). Point 6 revised the same day: SDK package validation from the first release instead of the analyzer.
**Context:** the three library packages expose about 108 public types (PropertySelectors 66, QueryShaper 37, the
EF add-on 5). Nothing records which ones are meant to be public, and it isn't consistent. The aggregation, element,
ordering and arithmetic selector classes are public, while math, string and date are internal. Helpers such as
`TypesExtensions.GetPropertyType` (an extension method on `System.Type`) leak into consumers' IntelliSense. Some types
are dead. Nothing is generated as XML documentation, and nothing stops the surface from drifting once it ships.
**Decision:**
1. **A type is public only if one of three audiences needs it:**
   - callers: they parse selectors, use the catalog and the metadata tree, and call the QueryShaper extensions and
     `IQueryShaper`;
   - extension authors: they register their own functions (`FunctionPropertySelector`, `[SelectorToken]`,
     `IFunctionSignatures`, `FunctionSignature`, `ArgumentConstraint`, and the helpers a function needs to build its
     expression);
   - QueryShaper: as a sibling package it uses only PropertySelectors' public API.

   Everything else becomes internal.
2. **Every built-in selector class becomes internal**, including the aggregation, element, ordering and arithmetic
   records and their family bases (`ElementFunctionSelector<T>`, `OrderingFunctionSelector<T>`). The public way to
   reach a built-in function is its token and `FunctionCatalog`. The abstract bases `FunctionPropertySelector` /
   `FunctionPropertySelector<T>` stay public for extension authors.
3. **QueryShaper gets a small, curated public helper for building expressions, not `InternalsVisibleTo`.** This
   follows the reasoning against cross-package internals (044): the packages ship and version separately (037).
   - It covers what QueryShaper and extension authors use today: `CreateMemberAccess`, `ResolveArgument` and
     `TryGetEnumerableElementType`.
   - The rest of `ExpressionUtils` and all of `PropertySelectorUtils` and `TypesExtensions` become internal.
   - The helper's name and home are settled during the audit.
4. **Dead types are deleted:** `IGenericReturnerSelector<T>` (no uses), and QueryShaper's `FilterParameters` and
   `AggregateParameters` (no uses; `QueryRequest` replaces them). Types that are still used (`GroupByKeys`,
   `OrderParameters`, `SelectResult` and its parts) get a shape review during the audit, not just a visibility
   change. `ArgumentConstraint.Match` and `ConstraintMatch` (left open by 035) are settled the same way.
5. **Public types are sealed unless they are designed for inheritance.** Unsealing later doesn't break callers,
   but sealing later does. `SelectorDefaults` becomes `static`. Its token constants stay public: the grammar freezes
   tokens (032), so the compiler copying `const` values into callers is acceptable.
6. ~~**The surface is locked by `Microsoft.CodeAnalysis.PublicApiAnalyzers`**~~ **Revised 2026-11-27: SDK package
   validation from the first release instead.** The packages turn on `EnablePackageValidation`, with
   `PackageValidationBaselineVersion` set to the last published version, once `0.1.0-preview` exists. A pack then
   fails on a breaking change against that version. Reasons for dropping the analyzer:
   - Before the first release it protects no one: nothing has shipped, and 0.x may break (032).
   - There is one author, who reviews every change.
   - It would add several hundred lines of baseline files, and one more file to update with each API change.
   - Package validation is built into the SDK and needs no extra files or package.

   The cost: until the first release, nothing catches an accidental public change except review, and there is no
   text diff of API changes during development.
7. **XML docs are enforced:** `GenerateDocumentationFile` on, and CS1591 (a public member without XML docs) as an
   error, in the library projects only. Tests and `lab/` are untouched.
8. **Order of work:**
   1. Trim and seal PropertySelectors, then QueryShaper, then the EF add-on, with all tests green after each.
   2. Write the XML docs against the final surface.
   3. In Phase 5, after the first publish, turn on package validation (6).
**Considered:**
- **Keeping the built-in selector classes public**, so C# callers could build one without a string. The tokens and
  `ToGeneric<T>()` already cover that, and about 60 public records would freeze their constructors and properties.
- **`InternalsVisibleTo` from PropertySelectors to QueryShaper.** Less API to design, but QueryShaper would then
  depend on internals of a separately versioned package, so any internal refactoring could break it.
- **Relying on review alone to keep the surface stable.** It's cheap at first, but nothing catches an accidental
  public change. Accepted until the first release (see 6), then package validation takes over.
- **`Microsoft.CodeAnalysis.PublicApiAnalyzers`** (first chosen as 6, dropped the same day). It catches API changes
  from day one and shows each one as a diff in `PublicAPI.Unshipped.txt`, but before the first release its value is
  low (see 6).
**Consequence:** breaking for anyone who used the classes that become internal or are deleted. Nothing has shipped,
so that is acceptable before `0.1.0-preview`. Tests that use internals keep working through the existing
`InternalsVisibleTo` for the test projects. A QueryShaper test that uses a now-internal PropertySelectors type has to
go through the public helper.

### 050: The base search ignores case by default (2026-11-27)
**Status:** accepted (2026-11-27).
**Context:** the lookup form of the base search (`ConfigureSearch<T>(lookups)`, `BaseSearchConfiguration.Configure<T>`,
`ApplyBaseFilter(lookups, value)`) built `lookup.Contains(search)`, which compares as the database does: case-sensitive
on SQLite (`instr`) and PostgreSQL (`strpos`), case-insensitive on SQL Server under its default collation. The docs
didn't say so. The sample (`samples/QueryShaperSample`) found it: on SQLite, `phone` missed "Fold Phone X". A search
box is expected to ignore case, and the core can't use `EF.Functions.Like`/`ILike` (006).
**Decision:**
1. **Ignore case by default; `caseSensitive: true` opts out.** The flag is an optional parameter on each lookup-based
   entry point: `ConfigureSearch<T>`, `BaseSearchConfiguration.Configure<T>`, `ApplyBaseFilter(lookups, value)`,
   `ApplyFilters(lookups, value, filters)` and `CreateBaseSearchLambdaExpression`. It's set per type where the search is
   configured, not in `QueryShaperOptions`, since the lookups live there. The expression form
   (`ConfigureSearch<T>((p, s) => …)`) is unchanged: its author decides how it compares.
2. **The shape:** `lookup.Contains(search) || lookup.ToLower().Contains(search.ToLowerInvariant())`, per lookup.
   - The column is lowered by the database (`ToLower` translates to `lower()` everywhere; `ToLowerInvariant` doesn't on
     SQLite). The search text is lowered in .NET with the invariant culture, so the parameter doesn't depend on the
     server's culture, and EF still sends it as one parameter, so a search shape compiles once (028).
   - The as-written branch keeps every match the search found before. Without it, SQLite would break exact matches on
     non-ASCII text: its `lower()` folds ASCII only, so `lower('Ángel')` is `'Ángel'`, while the text lowered in .NET
     is `'ángel'`.
3. **What each provider folds**, pinned by `SearchCaseProviderTests` on SQLite, SQL Server 2022 and PostgreSQL 17:
   SQLite folds ASCII letters only, so `ÁNGEL` doesn't find "Ángel" there, and text that mixes non-ASCII letters with a
   case difference doesn't match. SQL Server and PostgreSQL fold all letters. On SQL Server's default
   case-insensitive collation, `caseSensitive: true` still ignores case, because the collation decides every
   comparison.
**Considered:**
- **Only `lower(column)` against the lowered text.** One function call per lookup fewer, but it breaks exact non-ASCII
  matches on SQLite (2).
- **`ToUpper` instead of `ToLower`.** The same trade-offs, and lowercase is the usual convention.
- **A server-wide option in `QueryShaperOptions`.** The search is configured per type, and the ad-hoc extensions take
  no options (041.6), so the flag sits with the lookups.
- **Leaving it to the provider and documenting it.** Then the same request behaves differently per database, which is
  what the provider presets (044, 045) exist to avoid.
**Consequence:** a configured search now also matches rows that differ only in case; a caller that relied on the old
behaviour passes `caseSensitive: true`. The extra `lower()` makes each lookup cost a little more, but `Contains` already
scans (`LIKE '%…%'`, `instr`), so no index is lost. Tests: 13 in `BaseSearchTests` (`IsCaseSensitive_OnSqlite` became
the opt-in test) and 12 in `SearchCaseProviderTests`.

### 051: A default order for paging, with the primary key as the EF fallback (2026-11-27)
**Status:** accepted (2026-11-27).
**Context:** `ApplyPaged` ran `Skip`/`Take` on whatever order the request gave, and a request with no `order` paged in
no defined order: rows could repeat or go missing between pages, and EF logged "row limiting operator without an
'OrderBy'". Rows that tie on the request's order had the same problem, and the docs' workaround (order the source by
`Id`) was lost exactly then, because a request's `order` replaces the caller's. The sample found it.
**Decision:**
1. **`ConfigureDefaultOrder<T>(IEnumerable<OrderParameters>)`** on the configuration builder sets an order per type,
   checked at startup like `ConfigureSearch` (`ArgumentException` for an empty list, `null`, or a field that isn't a
   valid selector for `T`). Configuring a type again replaces it. It's server configuration, so the `MemberFilter` and
   `MaxOrders` don't apply to it.
2. **How `IQueryShaper` orders**: the request's `order`, then a tie-breaker added last: the configured default, or the
   fallback below when none is. A tie-breaker entry the request already orders by is skipped. With no request order, a
   source the caller already ordered keeps its order (checked on the query's chain of `Queryable` calls, so a filter
   after the caller's `OrderBy` doesn't hide it); otherwise the tie-breaker alone orders it. A request's order replaces
   the caller's, as before.
3. **`IQueryShaper.ApplyForPaging<T>(source, request, fallbackOrder)`** is `Apply` plus a guaranteed order. The core's
   `ApplyPaged` calls it with no fallback; the EF add-on's `ApplyPagedAsync` passes the entity's primary key, read from
   the query's `EntityQueryRootExpression` (public EF API) when the root is an entity of type `T` and every key property
   is a CLR property. `Apply` and `ApplyOrder` use the default but not a fallback, and never throw for a missing order,
   since they don't page.
4. **Nothing to order by is a server error.** `ApplyForPaging`, and so both `ApplyPaged` methods, throw
   `InvalidOperationException` when there's no request order, an unordered source, no default and no fallback, naming
   `ConfigureDefaultOrder<T>`. As with an unconfigured search (010.8), the failure shows on the first request in
   development instead of as unstable pages in production. It's reachable only through the sync `ApplyPaged` (no EF
   model in the core, 006), a keyless entity, a shadow key, or a source projected to another type.
**Considered:**
- **Documenting "order the source" only.** Easy to forget, and ties stay unstable once a request sends an order.
- **Requiring an `IOrderedQueryable<T>` source.** A compile error instead of a runtime one, but the same tie problem.
- **Paging unordered when nothing applies.** Nothing breaks, but the bug is silent apart from EF's log warning.
- **A key fallback in the core.** The core can't see EF metadata (006); the fallback parameter lets the add-on supply it.
**Note:** skipping a repeated tie-breaker isn't needed for EF Core, which drops an ordering that repeats an earlier one
(checked on SQL Server with the skip disabled). It keeps the expression clean for other providers.
**Consequence:** an `IQueryShaper` member is added (breaking for other implementations; none exist before the preview),
and `ApplyPaged` can now throw for a source it used to page unordered. Tests: 23 in `DefaultOrderTests` (SQLite, core
and EF add-on) and 9 in `DefaultOrderProviderTests` (SQLite, SQL Server 2022, PostgreSQL 17).

### 052: A member filter per request, through a factory, added to the global one (2026-11-28)
**Status:** accepted; implemented (2026-11-28).
**Context:** `QueryShaperOptions.MemberFilter` is read once into the singleton shaper, and `DefaultQueryShaper` is
internal, so a server with roles had no supported way to apply another filter for one request. The Shapely Shop demo
(finding 9) delegated a single global filter to the current role through `IHttpContextAccessor`, which depends on
ambient state and on the predicate running on every parse.
**Decision:**
1. **`IQueryShaperFactory.Create(MemberFilter)`** returns an `IQueryShaper` for one request. `AddQueryShaper` registers
   the factory as a singleton next to `IQueryShaper`. A created shaper shares the options, maps, searches and default
   orders; only its member filter differs. Creating one is cheap (one object, no options re-validation).
2. **The filter is added to the global one, never replaces it.** A member must pass both:
   `global.Only(c => perRequest.Allows(c))`. So a role filter can only hide more, and the global filter keeps the
   provider preset (`ProviderMemberFilters`) and app-wide rules. `MemberFilter.All` adds nothing and returns the base
   shaper.
3. **Scope is unchanged:** the filter checks the `field` of filters and orders. The configured search and the maps are
   server configuration and still aren't filtered (see 047 and the Security section).
4. Invalid options fail when the factory is first resolved, as for `IQueryShaper`. A `null` filter throws
   `ArgumentNullException`.
**Considered:**
- **`IQueryShaper.WithMemberFilter(filter)`.** Easier to find, but a new member on a public interface is a breaking
  change after `0.1.0-preview`, and package validation would need a suppression.
- **A `MemberFilter` parameter on every call** (`ApplyFilters`, `ApplyOrder`, `Apply`, `ApplyForPaging`, the paging
  extensions). No new type, but every signature grows, later APIs (`Describe`, finding 14; the "what follows" call,
  finding 18) would need it too, and it's breaking for implementers.
- **Replacing the global filter.** More flexible, but every role filter would have to repeat the provider preset, and
  forgetting it brings back the 500s the preset prevents.
**Consequence:** additive: package validation passes against `0.1.0-preview`. Maps stay global per `(TIn, TOut)`;
one DTO per role, which finding 1's fix lets inherit from another, covers output. A per-caller search (finding 7) and
a per-call `Describe` (design note A) can take the created shaper's filter later. Tests: 10 in `QueryShaperFactoryTests`.

### 053: `IMapper.Describe` exposes a map's members and selectors (2026-11-28)
**Status:** accepted; implemented (2026-11-28).
**Context:** filters and orders name source selectors, and the map turns them into DTO members. A UI that sorts the
Orders grid's `Total` column has to send the full selector, but `IMapper` exposed only `Map`, and
`MappingConfiguration.Mappings` is internal and holds only the `ForMember` entries. The Shapely Shop demo (finding 14)
repeated every grid's column selectors in a catalog, kept in sync with the maps through shared constants.
**Decision:**
1. **`IMapper.Describe<TIn, TOut>()`** returns a `MapDescription` (`SourceType`, `DestinationType`, `Members`). Each
   `MappedMember` has the destination `Name`, `Property` and `Type`, the `Selector` text, the `SourceValueType` the
   selector produces, and `MappedBy` (`MemberSource.ForMember` or `SameName`). An unregistered pair throws
   `InvalidOperationException`, as `Map` does.
2. **The description is built with the expression**, in the same loop, when the map is registered. So it lists exactly
   what the map fills, in `GetProperties()` order, and a property left at its default isn't listed.
3. **`Selector` is text a client can send as a `field`:** a `ForMember` selector's canonical `ToString()`, or the
   property name for the same-name rule. `SourceValueType` is the selector's built type before conversion, since that
   is what a filter on the selector compares.
4. **Not member-filtered.** Like the maps themselves, it's server configuration. A listed selector that reaches a
   member hidden from a client is still rejected when that client sends it. A filtered description belongs with
   design note A's `Describe(filter)`.
5. **A `field` naming a DTO member is deferred.** Resolving `"field": "Total"` through the map changes what `field`
   means in `IQueryShaper` (which type is the root, what wins when a DTO name equals a source property, how errors
   read), so it needs its own decision.
**Considered:**
- **A separate `IMapDescriber` interface**, or a method on the `Mapper` class only. Both are additive, but they put
  the description away from `Map`, where callers look, and the second makes callers inject the concrete class.
  A hand-written `IMapper` is unlikely, so the break was accepted.
- **Making `MappingConfiguration.Mappings` public.** It holds only `ForMember` entries, so the same-name members and
  the types would still be missing.
**Consequence:** breaking for a class that implements `IMapper` itself (listed under Breaking; package validation
suppresses CP0006 for `IMapper.Describe` in `src/Steverzag.QueryShaper/CompatibilitySuppressions.xml`). Tests: 8 in
`MapperTests`, including a check that a member's selector orders the source the same way as its DTO column.

### 054: The filter conditions each type accepts, as public API (2026-11-28)
**Status:** accepted; implemented (2026-11-28).
**Context:** a UI that builds filters has to know which conditions each field accepts. The Shapely Shop demo kept its
own `ConditionsByKind` table, and finding 3 showed how a hand-written table goes wrong: it offered comparisons on
`DateTimeOffset`, which the library rejected. Only the filter builder knows the answer, and it was locked inside one
long chain of type checks. This is the second step of design note A, after `IMapper.Describe` (053).
**Decision:**
1. **`FilterConditions.For(Type)`** (static, `Steverzag.QueryShaper.Filtering`) returns the conditions a field of that
   type accepts, in the enum's order, cached per type. The type is the one the field's selector produces.
2. **`MappedMember.Conditions`** returns `FilterConditions.For(SourceValueType)`, so `Describe` gives a grid the
   selector and the conditions for each column in one call.
3. **The rules sit next to the builder and share its type checks** (`IsScalarType`, `IsComparableNumberType`).
   A test builds every condition on about 60 types (scalars and their nullable forms, enums, collections, entities)
   and checks that a condition builds exactly when it's listed. Breaking one rule on purpose failed 14 of its cases.
4. **"Accepts" means the library builds it**, not that every provider runs it. A `DateTimeOffset` comparison on SQLite
   builds but fails when the query runs; a provider guard for that stays a separate follow-up.
**Considered:**
- **On `IQueryShaper`**, so options could narrow the answer later (a provider guard). Adding a member is breaking, and
  nothing in the options affects conditions today. A provider-aware overload can be added later without a break.
- **Static only, without `MappedMember.Conditions`.** Smaller, but every grid would call `For(m.SourceValueType)`
  itself.
- **Moving the builder onto a table of rules**, so the two can't differ by construction. A bigger change to code that
  is well covered; the agreement test gives the same guarantee.
**Consequence:** additive. Tests: 63 in `FilterConditionsTests`.

### 055: A member filter narrowed to what the EF model maps (2026-11-28)
**Status:** accepted; implemented (2026-11-28).
**Context:** the core can't see EF's model (006), so every public property reachable from the source looks
queryable. An unmapped one (a domain-event list on an entity base class, a computed getter, a `[NotMapped]`
property) parses, then fails in EF when the query runs, which a server reports as a 500. The Shapely Shop demo
(finding 15) hid its `Entity.DomainEvents` by hand.
**Decision:**
1. **An extension in the EF add-on, `filter.MappedOnly(IModel)`**, with a `DbContext` overload. It narrows any filter
   (`Except`), so it composes with a provider preset and with per-request filters (052):
   `ProviderMemberFilters.For(db).MappedOnly(db.Model)`.
2. **On a type the model knows** (every entity type, owned type and complex type, found from `GetEntityTypes()` and
   their complex properties), only the mapped properties with a CLR property, the navigations, the skip navigations
   and the complex properties are allowed. Inherited mapped properties count for each derived type.
3. **The members of a value-converted property are hidden** (a converter set with `HasConversion`, read through
   `GetValueConverter()`), since EF can't translate `Total.Amount` on a column stored as `decimal`. The property itself
   stays allowed. A provider's own type mappings aren't counted, so `DateTime.Year` stays the provider preset's call.
4. **Types the model doesn't know are left alone** (`DateTime`, `string`, primitive collections): the filter being
   narrowed decides for them.
5. **The model is read once**, when the filter is created, into two lookups; the filter itself is a dictionary check.
**Considered:**
- **A standalone preset, `ProviderMemberFilters.MappedOnly(context)`.** It would then have to be combined with a
  provider preset by hand; an extension that narrows the filter it's given reads better and can't drop the preset.
- **Counting every type mapping's converter.** Providers use converters for some built-in types, so the rule would
  start hiding members the provider presets allow and the provider tests check.
- **Checking in the core, through a pluggable "is mapped" callback.** More general, but the core would grow a hook that
  only EF fills, and the member filter already is that hook.
**Consequence:** additive; package validation passes. Tests: 26 in `MappedOnlyTests` (SQLite): a getter-only
navigation over a backing field, a skip navigation and a complex property, and a probe that runs every path of the
filtered field tree on the database, with a control showing the hidden paths fail without the filter.
**Known limit:** a complex property itself stays allowed (its members are reached through it), but `IsEmpty` /
`IsNotEmpty` on it don't translate in EF Core 9, where complex types are never null. Pinned by the probe; a
model-aware condition guard is a follow-up.

### 056: `ROUND` with digits on a `double` goes through `numeric` on PostgreSQL (2026-11-28)
**Status:** accepted; implemented (2026-11-28).
**Context:** `$FN_MATH_ROUND(n)` on a `double`, `float` or integer builds `Math.Round(double, int)`. PostgreSQL has
`round(numeric, int)` but no `round(double precision, int)`, so Npgsql can't translate it, and rounding an average
(`Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)`) was a 500 (Shapely Shop finding 2). `property-selectors.md` claimed
ROUND translated exactly on PostgreSQL, which held for `decimal` only. A probe over every math function on `double`,
`float`, `decimal` and `int` found exactly two gaps: that overload on PostgreSQL, and the four rounding functions on a
`decimal` on SQLite (already covered by `UseDecimalMathAsDouble`, 024). SQL Server translates everything.
**Decision:**
1. **`UseDoubleRoundingAsDecimal()`** in the EF add-on, a query interceptor beside `UseDecimalMathAsDouble`. It
   rewrites `Math.Round(double, int)` to `(double)Math.Round((decimal)x, n)`, which PostgreSQL runs as
   `round(x::numeric, n)::double precision`. No other call is touched.
2. **It checks the provider itself** and does nothing unless the context is Npgsql. On SQL Server a cast to
   `decimal` defaults to two decimal places, and on SQLite `decimal` rounding doesn't translate, so registering it
   there by mistake would do harm; it's safer to make it a no-op than to rely on the docs.
3. **Rounding semantics follow the database.** In `numeric`, PostgreSQL rounds a half away from zero, as SQL Server and
   SQLite do for this case; .NET rounds to even. Documented, not changed.
4. **The provider matrix is pinned** (`MathTranslationProviderTests`): the exact set of failing selectors with no
   fallback, and with this one, on all three providers, plus the SQL and the rounded values.
**Considered:**
- **Rounding through `decimal` in the core for every provider.** It breaks SQLite, and the core can't see the provider
  (006).
- **A cast function (`$FN_CONVERT_DECIMAL`).** A grammar change, and every client would have to know when to use it.
- **A guard that turns the call into a 400.** Better than a 500, but the request still doesn't work.
**Note:** EF caches a query by its original expression, before interceptors run, so a rewrite is shared by every
context that shares EF's internal service provider. The provider tests give a context with an interceptor its own
service provider for that reason; an app should register a fallback for every context of a type.
**Consequence:** additive. Tests: 5 per provider in `MathTranslationProviderTests` (15 in all).

### 057: `filter.Next` answers "what can follow this selector?" (2026-11-28)
**Status:** accepted; implemented (2026-11-29).
**Context:** a UI that autocompletes selectors combines `PropertiesExplorer<T>` (paths from the root) with
`FunctionCatalog.After(Type)` (functions after a `|`). That covers `Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)`,
but nothing lists the members that can follow a function whose result is an object: after `Reviews|$FN_ELM_FIRST|`
the grammar accepts `Stars` and `Customer.Name`, and `FunctionCatalog.After(typeof(ProductReview))` lists only
`$FN_COALESCE`. Exploring the result type needs a second `PropertiesExplorer<T>` made with `MakeGenericMethod`, and
the member filter then sees another root, so it checks a different `MemberContext` than the parse does. The tree
also ends early where a UI doesn't expect it: each level under a collection counts against `maxDepth`, and a type
already on the way down is a leaf (`Order.Lines` has no children). The Shapely Shop demo (finding 18) matched result
types by their display name and got nothing for a custom function whose `ResultType` returns `null`. Design note A
puts this before a grid catalog; it needed a per-call filter, which 052 added.
**Decision:**
1. **One completion call on `MemberFilter`**, next to `filter.Parse<T>`: `filter.Next<T>(string prefix)` and
   `filter.Next(Type root, string prefix)`, in the core (`Steverzag.PropertySelectors`). `MemberFilter.All.Next<T>(…)`
   is the unfiltered form. It answers one level: what can be written next, not a tree. `FunctionCatalog` and
   `PropertiesExplorer` point to it.
2. **The prefix is split at its last top-level `|` or `.`** (outside parentheses and string literals). The part before
   it is parsed under the filter. The part after it is returned as `Partial` and **doesn't narrow the lists**: the UI
   matches it against the candidates' `Name` and replaces it with the chosen `Text` or token. An empty prefix, or one
   with no separator, asks about the root. A prefix that doesn't parse throws the filtered parse's
   `SelectorParseException`, so a hidden member in the prefix reads as "not found" (047).
3. **The chain's type comes from the parse**, falling back to the built expression's type, never from a function's
   declared result type. So after `Deleted|$FN_COALESCE(Created)|`, whose catalog `ResultType` is `null`, the members
   of `DateTime` are offered, and no client matches type names as text.
4. **What is listed:**
   - after `|`: the members the parser accepts there, and `FunctionCatalog.After(chainType)` (generic form only);
   - after `.`: members only (a function can't follow a `.`); after a function, `.` lists nothing;
   - at the root: the root's members.
   Members are those of the chain type's element (for a collection) or underlying type (for a nullable value), without
   indexers, and a member is listed **exactly when `prefix + separator + member` parses under the filter**, so the
   filter sees the same `MemberContext`, with the piped source, as a real request. `Separator` says which one was used.
5. **Result shape** (`Steverzag.PropertySelectors.MetaData`):
   - `SelectorContinuations(Prefix, Separator, Partial, ChainType, Members, Functions)`, with `ElementType` and
     `IsCollection` for `ChainType`. `Prefix` and `Partial` are the text as written; `ChainType` is `null` at the root.
   - `MemberContinuation(Name, Text, MemberType, ChainType)`, with `ElementType` and `IsCollection` for `ChainType`.
     `Text` is escaped when the name reads as a literal (`@True`). `MemberType` is the property's own type (`Stars`
     is `int`); `ChainType` is what the prefix with the member builds (`Reviews.Stars` is `IEnumerable<int>`). Both
     are named for what they cover, so finding 16's `SelectorType`/`Type` mix-up isn't repeated, whatever 16 decides.
   - `SelectorSeparator { None, Pipe, Dot }`.
   - `FunctionMatch` is reused. It already carries the CLR `ResultType`, so the demo's ask for one was a docs point.
6. **Agreement test.** A walk from the root, three levels deep through `|` and `.`, under a filter, parses every
   listed member and every listed function that takes no arguments, checks each member's `ChainType` against the
   parse, and checks that the hidden member never appears. Listing members without the filter's check failed 3 tests.
**Considered:**
- **Members in `FunctionCatalog.After(Type, filter)`, or a sibling `MembersAfter(Type, filter)`.** Smaller, but a type
  alone can't give the filter the piped source (`Replacement|Price` vs `Price` on the root), so it would allow members
  the parse rejects, and the client still has to know the chain's type.
- **A static `SelectorCompletion.Next<T>(prefix, filter)`** beside `FunctionCatalog`. Easier to find there, but
  `filter.Parse<T>` sets the pattern, and the filter is required anyway.
- **Narrowing by `Partial` in the library.** Saves the UI a filter, but matching rules (prefix vs fuzzy, case) are UI
  choices; matching on `Name` avoids redoing the escaping rules.
- **A non-generic `PropertiesExplorer.Explore(Type root, depth, filter)`.** Removes `MakeGenericMethod` but keeps the
  wrong `MemberContext` and the depth and visited-type limits; `Next` makes it unnecessary. It stays possible later.
- **Fixing the tree** (not counting levels under a collection, expanding visited types). A UI that completes step by
  step doesn't need a deep tree, and changing what the tree returns is a behaviour change at 0.1. Left for
  `Describe<T>`, which has to settle depth anyway.
- **On `IQueryShaper`**, so a factory-created shaper (052) applies its own filter. Breaking for implementers, and the
  filter is a `PropertySelectors` concept. The QueryShaper side belongs to `Describe<T>`.
**Not in this decision:**
- **Completion inside function arguments** (`$FN_ORDER_DESC(Cre`), inside a string literal, and in arithmetic
  (`Price * Pri`). Arguments resolve against the root (031.1) or the element (`ArgumentScope.TargetElement`), so the
  same split can cover them later. Such a prefix throws `ArgumentException` (`ParamName` `prefix`) for now; additive.
- **`shaper.Describe<T>(filter)`** (the map-free description, with conditions per field from `FilterConditions`,
  which lives in QueryShaper). It can be built on `Next` and decides depth and the collection-node question there.
- **Getting the effective filter of a factory-created shaper.** A server passes its own composed filter
  (`globalFilter.Only(c => roleFilter.Allows(c))`, as 052 composes it). If that proves error-prone, `Describe<T>`
  carries the filter instead.
- **Display names for functions** (the roadmap's idea from the demo's UI).
**Consequence:** additive; package validation passes. A call parses the prefix once and each candidate member once;
no cache, since filters have no identity to key by. Tests: 21 in `SelectorCompletionTests`. Documented in
`property-selectors.md` → "Metadata for UIs".

### 058: `shaper.DescribeFields<T>()` describes what a shaper lets a client send, without a map (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** `IMapper.Describe` (053) and `MappedMember.Conditions` (054) cover an entity that has a DTO map. An app
that filters an entity directly has to combine `PropertiesExplorer<T>` (or `filter.Parse<T>(…).Type`),
`FilterConditions.For` and `FunctionCatalog.After` itself, and pass the same filter the shaper uses. A server can't
read the effective filter of a shaper from `IQueryShaperFactory.Create` (052): it has to recompose
`global.Only(c => role.Allows(c))` by hand (an open point in 057). The order rules (`UnsortableTypes`, 045) and the
caps (046, 048) aren't described anywhere a client can read. Design note A puts this after 18 (057).
**Decision:**
1. **On `IQueryShaper`, as a default interface member:** `QueryDescription DescribeFields<T>(string? from = null, int depth = 2)`.
   The default implementation throws `NotSupportedException`; `DefaultQueryShaper` implements it. So a
   factory-created shaper describes under its own filter, with no filter passed and nothing to recompose, and the
   description and the request checks can't use different filters. A member with a default implementation isn't
   flagged by package validation, so this stays additive. Checked: the same member made abstract fails `dotnet pack`
   with CP0006; with the default body it passes.
2. **What it describes is what the shaper accepts**, under its member filter:
   - `QueryDescription`: `Root` (the type), `From` (the prefix, as written), what `From` builds (`ChainType`,
     `Conditions`, `Sortable`, `Functions`; empty at the root), `Fields`, `Limits` (a `QueryLimits` record with
     `MaxFilters`, `MaxOrders`, `MaxListValues`, `MaxSearchLength`, `MaxPageSize`, `DefaultPageSize`), and
     `Searchable` (a search is configured for `T`). The two description types are sealed classes with internal
     constructors, so members can be added later; `QueryLimits` is a record, like the options it copies.
   - `FieldDescription`: `Name`, `Selector` (text to send as `field`), `MemberType` and `ChainType` (the names 057
     uses, for the same reason), `ElementType`/`IsCollection`, `Conditions` (`FilterConditions.For(ChainType)`),
     `Sortable`, `Functions` (`FunctionCatalog.After(ChainType)`), `Fields` (children), and `HasMore`.
   - `Sortable` follows `ApplyOrder`: not a collection or an object, and its underlying type not in
     `UnsortableTypes`. Kept in agreement with `ApplyOrder` on SQLite by a test, with the disagreements pinned (see
     Consequence).
3. **Depth is counted in member steps, and stops early only where it must.** `depth` is the number of member levels
   below `From` (2 by default, at least 1). A step under a collection counts once (`Lines.Quantity` is level 2 from
   `Order`). A type already on the way down isn't expanded (the explorer's rule, which keeps cycles out), and like a
   node cut by `depth` it gets `HasMore = true`. **To go further, call again with `from`**: `DescribeFields<Order>("Lines")`
   or, after a function, `DescribeFields<Product>("Reviews|$FN_ELM_FIRST")`. `from` is parsed under the filter as in
   `Next` (057), so the chain's type comes from the parse, a hidden member reads as "not found", and a prefix that
   doesn't parse throws `QueryRequestException` (path `from`). A UI loads the tree lazily instead of the server
   guessing a depth, and 18's "what follows a function" works through the shaper's own filter.
4. **A node under a collection describes what it is, a collection.** `Lines.Quantity` has `ChainType`
   `IEnumerable<int>`, the collection conditions (`ContainsAny`, …), `Sortable = false`, and in `Functions` the
   aggregates that make it a number (`$FN_AGGR_SUM`, …), each a `FunctionMatch` with its CLR `ResultType`. No
   synthetic `Lines.Quantity|$FN_AGGR_SUM` nodes: the UI that wants a sum offers the function, and a call with
   `from: "Lines.Quantity|$FN_AGGR_SUM"` describes the result if it needs to (its conditions and `Sortable`, no
   fields). This is what `Next` and `FilterConditions` already say, so the three can't disagree.
5. **Separate from the map's description, sharing the node type.** `IMapper.Describe<TIn, TOut>()` stays as it is
   (server configuration, unfiltered, 053.4). The map-based `shaper.DescribeColumns<TIn, TOut>()` of design note A is
   deferred; when it's done, each column carries the `FieldDescription` of its selector under the shaper's filter, or
   is left out when the filter hides it. Today a server can combine the two: `MappedMember.Selector` with
   `shaper.DescribeFields<T>(from: member.Selector, depth: 1)`. *(Refined by 059: a hidden column is listed, not queryable,
   and a column carries flags, not a `FieldDescription`.)*
6. **Built per call, not cached.** Filters have no identity (057); one call parses `from` once and each listed member
   once, as `Next` does, and `depth` bounds the work.
**Considered:**
- **On `IQueryShaperFactory`** (`DescribeFields<T>(filter)`), or a separate `IQueryDescriber` service. Both would need the
  filter passed in, which is the recomposition 057 left open, and the first is also a new interface member.
- **An abstract member on `IQueryShaper`.** Same shape, but breaking for an implementer (CP0006), for no gain over a
  default member.
- **A static `QueryDescriber.DescribeFields<T>(options, filter)`.** No interface change, but it reads the options and the
  searches the shaper already holds, and the caller still recomposes the filter.
- **A deep tree only, no `from`** (`PropertiesExplorer`'s shape). It can't describe after a function, and a depth
  large enough for one entity is too large for another.
- **Fixing `PropertiesExplorer<T>`** (depth under a collection, expanding visited types). A behaviour change at 0.1
  (057); it stays as the unfiltered, map-free tool in PropertySelectors, which can't reference QueryShaper.
- **Aggregate nodes under a collection** (`Lines.Quantity (sum)`). Friendlier, but they're not members, they'd repeat
  the function list per field, and whether a UI wants them is a UI choice.
**Not in this decision:** the map-based `DescribeColumns<TIn, TOut>()` (5), a `field` naming a DTO member (053.5), display
names for functions, completion inside function arguments (057), and a provider guard on conditions (the SQLite
`DateTimeOffset` and complex-type follow-ups: `Conditions` means "builds", as 054.4 says).
**Consequence:** additive; package validation passes. Tests: 15 in `QueryDescriptionTests`: the tree's shape, a
collection field and its aggregates, `HasMore` at `depth` and on a cycle (`Category.Parent`), `from` after a member,
after a function, on an aggregate, hidden and invalid, two factory shapers in parallel, limits and search,
`UnsortableTypes`, and a hand-written shaper. The agreement test walks `Product` three levels deep under the SQLite
preset, `MappedOnly` and a per-request filter (78 fields), parses every `Selector` under the effective filter and
checks its `ChainType`, and orders by every field on SQLite. Conditions aren't rebuilt there; 054's test covers
type → conditions, and the `ChainType` check ties the two. Documented in `query-shaper.md` → "Describing what a
client may send".
**Found by the agreement test (pinned, not fixed here):**
- `Guid.Variant`, `Guid.Version` (.NET 9) and `decimal.Scale` parse under `ProviderMemberFilters.Sqlite` and are
  listed, but EF can't translate them: an order or a filter on them is a 500. A gap in the provider presets, not in
  `DescribeFields`; the other providers are unchecked.
- SQLite orders a primitive collection (`Tags`, a JSON column) by its text without an error. `DescribeFields` lists it as not
  sortable, and `ApplyOrder` still accepts it; rejecting a collection order there would be a behaviour change.

### 059: `shaper.DescribeColumns<TIn, TOut>()` says what a caller can do with each mapped column (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** `IMapper.Describe` (053) lists a map's columns and their selectors, but it's server configuration and
isn't member-filtered (053.4), so a grid for a role still has to work out which columns that role can filter and sort.
058 described an entity without a map and deferred the map form (058.5). This is the next step of design note A.
**Decision:**
1. **`IQueryShaper.DescribeColumns<TIn, TOut>()`**, a default interface member like 058.1 (throws `NotSupportedException`),
   returns a `ColumnsDescription`: `Map` (the 053 `MapDescription`), `SourceType`, `DestinationType`, `Columns`,
   `Searchable` and `Limits` (058's `QueryLimits`). An unregistered pair throws `InvalidOperationException`, as `Map`
   does.
2. **Every column the map fills is listed**, in `MapDescription.Members` order. A `ColumnDescription` has `Member` (the
   `MappedMember`), `Name`, `Selector`, `Queryable` (the selector parses under the shaper's filter), `Conditions`
   (`Member.Conditions` when queryable, else empty) and `Sortable` (queryable, and 058's rule on `SourceValueType`).
3. **A column behind a hidden member stays listed, with `Queryable = false`.** This changes 058.5, which proposed
   leaving it out: maps aren't filtered (052.3), so the column is still in every row the endpoint returns, and a UI
   that never heard of it couldn't label it. Hiding it from output is done with a DTO per role (052).
4. **Flags, not a `FieldDescription` per column** (also a change from 058.5). A column's selector is often a function
   result (`Reviews|$FN_AGGR_COUNT`), which isn't a member, so `Name`, `MemberType` and `Fields` don't apply.
   A column's own fields or functions come from `DescribeFields<TIn>(column.Selector)`.
5. **Named for what they return, not `Describe`** (renamed before release, 2026-11-29). Both shaper methods were
   first called `Describe`, beside `IMapper.Describe<TIn, TOut>()`. `mapper.Describe<P, R>()` and
   `shaper.Describe<P, R>()` then differed only in the receiver, and the mapper's, which isn't member-filtered, would
   show a column behind a hidden member with its conditions as if a caller could filter it. So the shaper has
   `DescribeFields<T>(from, depth)` (058's field tree) and `DescribeColumns<TIn, TOut>()` (this decision's columns,
   returned as a `ColumnsDescription`); the mapper keeps `Describe`, which reads as "the mapper describes its map".
**Considered:**
- **Keeping `Describe` for all three.** One name to learn, but the filtered and unfiltered forms are easy to swap.
- **`DescribeOutput<TIn, TOut>()`** (with `OutputDescription` / `OutputMember`), since the docs also use "column" for
  a database column (055, the search, case folding) and the call works the same over in-memory data. Kept
  `DescribeColumns`: the main reader is a grid, and "column" is its word. The docs say a column here is a member of
  the map's destination type, not a database column.
- **`DescribeMap<TIn, TOut>()`.** Reads as "describe the map", which is `IMapper.Describe`.
- **Leaving hidden columns out** (058.5). Simpler for a UI that only wants filterable columns, which it gets with
  `Columns.Where(c => c.Queryable)`; the other way round can't be recovered.
- **A `FieldDescription?` per column.** One node type for both calls, but most of its members would be empty or
  invented for aggregate columns.
- **A `field` naming a DTO member** (053.5). Still separate: it changes what `field` means in a request.
**Consequence:** additive; package validation passes. Tests: 6 more in `QueryDescriptionTests`, including an
agreement test on SQLite under the preset, `MappedOnly` and a per-request filter: every column orders exactly when
it's `Sortable`, and a column that isn't `Queryable` fails as "not found".

### 060: A configured search looks only in the lookups the shaper's member filter allows (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** 047 and 052.3 left the configured search unfiltered: one search per type, shared by every caller. A
lookup some callers may not see could then be confirmed or recovered through `search` (Shapely Shop finding 7),
and the docs could only say "configure only lookups every caller may see". With 052, a shaper carries its own filter,
so it can check the lookups itself.
**Decision:**
1. **Hidden lookups are skipped.** A search configured from lookups (`ConfigureSearch<T>(lookups)` or
   `BaseSearchConfiguration.Configure<T>(lookups)`) looks only in the lookups that parse under the shaper's member
   filter, the same check as a `field` (`filter.Parse<T>`), so navigations and function arguments count. This applies
   to the injected shaper (the global filter) and to factory-created ones.
2. **Every lookup hidden is a 400.** A non-blank search is a `QueryRequestException` at `search`: "Searching
   Customer isn't allowed." A blank one still passes. `DescribeFields` and `DescribeColumns` report
   `Searchable = false`, so a UI can hide the search box. Returning the rows unsearched was rejected: the client would
   read every row as a match.
3. **Always on**, not an option: it's the safe behaviour, and only `0.1.0-preview` has shipped the old one. Listed
   under **Breaking**.
4. **Not checked:** a search written as an expression (the shaper can't see what it reads), a hand-written
   `IBaseSearchConfiguration`, and the `ApplyBaseFilter` extensions (trusted code, 041).
5. **Built once per filter and type.** The narrowed search is cached on the `BaseSearchConfiguration` by filter
   instance (a `ConditionalWeakTable`), so a long-lived role filter parses its lookups once; reconfiguring a type
   clears the cache. A filter created per request parses them per request, a few selectors.
**Considered:**
- **Refusing the whole search when any lookup is hidden.** Simpler to reason about, but a role loses search
  entirely because one lookup is hidden, and apps would need a search per role to get it back.
- **Named searches chosen per request.** More flexible, but a new configuration surface, and the app has to pick the
  right one on every endpoint; checking against the filter the request already carries needs nothing new.
- **An opt-in option** (`QueryShaperOptions`). Additive, but the unsafe behaviour would stay the default.
**Consequence:** a behaviour change, no API change; package validation passes. Tests: 11 in `SearchMemberFilterTests`;
`MemberFilterRequestTests.TheConfiguredSearch_IsNotFiltered` became `…_SkipsHiddenLookups`.

### 061: `SelectorType` becomes `PartType` on a selector and `Type` on a tree node (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** `SelectorBase.SelectorType` is the type one part of the chain declares, `SelectorBase.Type` the type of
the whole chain from that part on, and `SelectorsMetaDataTree.SelectorType` the type of the whole path. The same name
meant a part on one type and a whole path on the other, and next to `Type` it read as "the selector's type". The
Shapely Shop demo read the wrong one (finding 16). Newer API already avoids it: `MemberType` / `ChainType` in 057
and 058.
**Decision:**
1. **`SelectorBase.SelectorType` → `PartType`.** Still `virtual` with an `internal init`; the XML docs give an example
   (`Phones|$FN_AGGR_COUNT`: `List<Phone>` and `int`) and point each property at the other. The internal
   `InitSelectorTypeToApply` became `InitPartType`.
2. **`SelectorBase.Type` keeps its name.** It's what almost every caller wants, it's the name the docs and 018 use
   ("declared type"), and the parts are an implementation detail most callers never walk.
3. **`SelectorsMetaDataTree.SelectorType` → `Type`**, which is what it always meant (the whole path's type), and now
   matches `SelectorBase.Type` and the node's own `TypeName`.
4. **No obsolete aliases.** Pre-0.1, breaks are allowed in a minor (032), and an `[Obsolete] SelectorType` would keep
   the confusing name in IntelliSense. Listed under **Breaking**; the two CP0002 errors are baseline-suppressed.
**Considered:**
- **`Type` → `ChainType`** too, to match 057/058. Consistent, but it breaks the member most callers use, and on a
  selector "the type" unqualified already means the whole chain.
- **Docs only.** No break, but the name stays easy to misread, and 0.1 is the cheapest time to change it.
- **`DeclaredType`** for the part. The docs call `Type` the declared type, so it would move the confusion, not end it.
**Consequence:** breaking for code that read either `SelectorType`. No behaviour change. Tests renamed (no new ones):
the existing type assertions now read `PartType` or the tree's `Type`.

### 062: A filter's `field` is checked by the shaper, like an order's (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** 041 parsed a filter's `field` in the JSON converter, in the non-generic form, while an order's `field`
stayed text until `IQueryShaper` parsed it. A syntax error or an unknown function in a filter was then a
`JsonException` at `$.filters[0]` with "(at 'field' in this filter)" in the message (a converter can't see the path
above it), and every other selector error, in filters and orders, a `QueryRequestException` at the field. A UI that
outlines the field in error had to handle both (Shapely Shop finding 17).
**Decision:**
1. **Binding keeps a filter `field` that doesn't parse.** The converter reads `field` as a string ("A selector must
   be a string" otherwise), tries the non-generic parse, and on a `SelectorParseException` builds the
   `ConditionNode` with the text and the error (an internal constructor). The rest of the node binds as before.
2. **`IQueryShaper` reports it.** `ValidateNodes` already parses every condition's text under the member filter; it
   now parses the kept text, so the error is a `QueryRequestException` at `filters[i].field` with the generic form's
   message, a syntax error before a hidden member, as for any field.
3. **`ConditionNode.Field` throws the stored `SelectorParseException`** on such a node. It stays a non-null
   `PropertySelector`, so code built in C# is unchanged. `ToString()`, equality and writing back to JSON use the text;
   `with { Field = … }` gives a valid node.
4. **The rule:** a `JsonException` means the body's shape is wrong (a non-string `field`, an unknown `condition`, a
   node that is both a condition and a group); anything wrong inside a selector is a `QueryRequestException` with the
   exact path.
**Considered:**
- **One structured path on both exceptions** (a `JsonException` subclass with a query path). `JsonException` and
  ASP.NET's model state aren't ours: the default 400 would still say `$.filters[0]`, so a client gains nothing
  without its own handler, and the API grows.
- **`ConditionNode.Field` as a `string`.** The cleanest model, but breaking for every caller that builds nodes from a
  typed `PropertySelector<T>`.
- **Docs only.** Leaves every UI parsing the message suffix.
**Consequence:** breaking in behaviour (the error type and path for those requests), no API change beyond an explicit
public parameterless constructor and a `PrintMembers` override on `ConditionNode`, which the compiler already
generated; package validation passes. A request with such a field now reaches the endpoint, so ASP.NET's automatic
400 doesn't catch it; the shaper does. Trusted code that reads `Field` on a node bound from JSON gets the error then.
Tests: 8 in `SelectorErrorPathTests`; in `JsonBindingTests`, `AnInvalidSelector_IsAJsonException_…` became
`AnInvalidSelector_Binds_AndKeepsItsText_…`, plus one for `with`.

### 063: `AGGR_SUM`, `AVG`, `MIN` and `MAX` take a value computed per element (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** an aggregate could only run over a path, so an order's total (`SUM(quantity * unit_price)`) or an average
of a per-row function couldn't be written, over a collection navigation or on a group: `(Quantity * UnitPrice)|$FN_AGGR_SUM`
fails because `Quantity` is the whole column. The Shapely Shop demo added `SUMOF`/`AVGOF` through the extension API with
`ArgumentScope.TargetElement` (finding 11).
**Decision:**
1. **One overload each, with one argument**, on `AGGR_SUM`, `AGGR_AVG`, `AGGR_MIN` and `AGGR_MAX`:
   `Lines|$FN_AGGR_SUM(Quantity * UnitPrice)`. The four functions are now `ArgumentScope.TargetElement`, so the
   argument is typed and built on the element, as an ordering key is. The forms without an argument are unchanged;
   the scope only applies to arguments, and they had none.
2. **Built as `Select` then the existing aggregate**: `target.Select(x => arg).Sum()`, with `MIN`/`MAX`/`AVG`'s lift to
   nullable folded into the same lambda. So the result types and the empty-collection rule are 014's with the
   argument's type in place of the element type.
3. **The argument's constraint.** `SUM`/`AVG`: `int`, `long`, `float`, `double`, `decimal` or nullable, the types
   `Enumerable.Sum` has an overload for ("an int, long, float, double or decimal"); a `short` is rejected when parsed
   and can be widened with arithmetic. `MIN`/`MAX`: any value, as without an argument. The target of the new overload is
   any collection, since the element needn't be numeric.
4. **`COUNT` gets no overload.** `COUNT(predicate)` is a "count where", a different function.
**Considered:**
- **New tokens (`AGGR_SUMOF`, …)**, as in the demo. No overloading, but two names for one idea, and `FunctionCatalog`
  UIs would show both.
- **Making `(Quantity * UnitPrice)|$FN_AGGR_SUM` work** by lifting arithmetic over collections. It changes what
  existing text means (an error today, but the rule "a path under a collection is a collection" would get an
  exception) and it doesn't cover per-element functions.
- **Promoting `short`/`byte` to `int`** for `SUM`. C# doesn't, and `Stock * 1` is short to write.
**Consequence:** additive under the grammar contract (032.2), since the new text was rejected; internal types only,
so package validation passes. `FunctionCatalog.After(List<string>)` now lists `SUM`/`AVG` with an argument.
Translation checked on SQLite, SQL Server and PostgreSQL for `int`, `long`, `float`, `double`, `decimal`, nullable
`decimal` and a piped `ROUND` after the aggregate. Tests: 22 in `ElementArgumentAggregationTests`, 4 in
`ElementArgumentAggregateTests` (SQLite, group and navigation), 27 in `ElementArgumentAggregateProviderTests`; 3 existing
tests updated (`SUM(Id)` is no longer an argument-count error; two catalog/description tests pick the overload).
Found on the way: `ApplyGrouping` on a LINQ-to-objects source puts every row in its own group, because `GroupByKeys`
compares by reference (EF translates the key, so databases are unaffected). Fixed the same day: `GroupByKeys` now
is a `sealed record`, so its slots compare by value.

### 064: Grouped requests from clients, through `IQueryShaper.ApplyGrouped` (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** grouping and aggregates existed only as the trusted-code `ApplyGrouping` / `ApplySelect`. A reports page
that took them from a client had to rebuild what `IQueryShaper` does for grids: parse keys and aggregates under the
member filter, wrap errors with paths, cap keys, aggregates and groups, and reject non-aggregates (finding 12). And
because `SelectResult` holds untyped `object`s, "top 10 vendors by revenue" grouped everything, then sorted and cut
in memory, and the response repeated every selector's text in every row (Shapely Shop finding 13). A probe on SQLite,
SQL Server and PostgreSQL showed that ordering a grouped query by a key or an aggregate (an element-argument one
included), `Skip`/`Take`, counting the groups, a `Where` on aggregates built by the existing filter builder and a
`new object[] { … }` projection all translate. The only failure was a `decimal` order on SQLite, which
`UnsortableTypes` already covers.
**Decision:**
1. **`IQueryShaper.ApplyGrouped<T>(source, GroupRequest)`**, a default interface member (as 058), returns a
   `GroupedQuery`: the `Columns` and the ordered `Rows` (`IQueryable<object?[]>`), without the page.
   `ApplyGroupedPaged` (core, sync) and `ApplyGroupedPagedAsync` (EF add-on) resolve the page and read it, the same
   split as `ApplyForPaging` / `ApplyPaged`.
2. **`GroupRequest`**: `search` and `filters` on the rows (before grouping, through `ApplySearch` / `ApplyFilters`, so
   their paths and caps are unchanged), `groupBy` and `aggregates` as selector text (parsed by the shaper, as 062),
   `having`, `order` and `page`.
3. **Order by column number** (`GroupOrder { Column, Direction }`, the keys first, then the aggregates), as the
   demo did. A client orders only by what it gets back and never writes `Key.GroupKeyN`. `Column` is `required`,
   so a missing one fails to bind. The keys not ordered already follow, ascending, so each group's position is unique
   and pages are stable; with no order, the keys alone. A requested column runs through the same `Sortability` rule as
   a grid order; an unsortable key is left out of the tie-breakers.
4. **`having`** in the `filters` format, read on the group (`IGrouping<GroupByKeys, T>`), validated by the same
   `ValidateNodes` and counted against `MaxFilters` on its own. The fields needn't be columns.
5. **The group's `Key` is hidden from `aggregates` and `having`** (the member filter is narrowed for the parse). A
   key is already a column, and a filter on `Key.GroupKeyN` can't be built (its slot is `object`). Both get a hint:
   filter the keys in `filters`.
6. **Keys must be one value per row**: a collection (`byte[]` aside) or an object is rejected, with the same wording
   as 063's order guard. **Aggregates must be one value per group**: finding 12's check and message, now a 400.
7. **The result, `GroupedPage`**: the columns once (`GroupColumn { Selector, Kind, Type }`, `Type` written to JSON as
   `typeName`), then one array of values per group, and the counts of groups. Values keep their CLR type; an enum's JSON
   form is the app's serializer setting.
8. **Caps**: new `MaxGroupKeys` (5, at most 21) and `MaxAggregates` (20). Groups page with `DefaultPageSize` /
   `MaxPageSize`, so there's no separate group cap; `MaxOrders` applies to `order`.
9. **`ApplyHaving(filters)`**, a trusted-code extension on `IQueryable<IGrouping<GroupByKeys, T>>` (added the same
   day, on request), so code-built reports can filter groups without going through `IQueryShaper`. It's
   `ApplyLogicsFilter` on the grouped query, so it has the same exceptions and no member filter or caps; the name and
   the narrower receiver make it discoverable next to `ApplyGrouping` / `ApplySelect`. A key isn't rejected with a hint
   here: it's `FilterNotSupportedException` for `object`, as in `ApplyLogicsFilter`.
**Considered:**
- **Order by selector text** (`{ "field": "Quantity|$FN_AGGR_SUM" }`), as in a grid. More flexible, but it repeats the
  aggregate, allows an order on a value that isn't returned, and needs a way to name a key without `Key.GroupKeyN`.
- **Typed rows** (a generated or generic row type). Arrays with column types carry the same information, keep the
  response small, and don't need a type per request.
- **Deferring `having`.** It came almost free from the filter builder, and a top-N report usually needs it.
- **A separate `MaxGroups` cap**, as in the demo. Paging already bounds what a request reads.
- **A default order per type for groups** (051). The key tie-breaker already makes pages stable.
**Consequence:** additive; package validation passes for both packages. `SelectResult` and the trusted extensions are
unchanged. `QueryLimits` (058) doesn't list the two new caps, since adding to that positional record would break it.
Not done: a description of what a grouped request accepts (`DescribeFields` and `Next` cover the fields and
functions). Tests: 39 in `GroupedRequestTests` (SQLite, in memory and the EF add-on), 24 in
`GroupedRequestProviderTests` (8 requests × 3 providers, against LINQ to objects), 9 in `HavingTests` (point 9).

### 065: Date differences are `double` per unit; SQL Server and SQLite get an EF fallback (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** the date catalog had no difference, and arithmetic on dates is rejected (027), so "orders that took more
than 3 days to ship" or "days since delivery" couldn't be written. The Shapely Shop demo added `$FN_SHOP_DT_DIFFDAYS`
(`(end - start).TotalDays` as a `double`) through the extension API (finding 6). It also couldn't write an age on a
`DateTimeOffset` column, because `DT_NOW` and `DT_UTCNOW` are `DateTime`. A probe on SQLite, SQL Server and PostgreSQL
found that **only PostgreSQL translates a date subtraction** (`date_part('epoch', a - b) / 86400.0`, exact, for
`DateTime`, `DateTimeOffset` and `DateOnly.DayNumber`). SQL Server and SQLite translate none of `(a - b).TotalX`,
`.Days`, a `TimeSpan` comparison or `DayNumber`. What they do translate: on SQL Server, `EF.Functions.DateDiffMinute`
and `DateDiffMicrosecond` (exact when combined; `DateDiffSecond` alone overflows past 68 years) and `DateDiffDay` on
`DateOnly`; on SQLite, `DateTime.Ticks` through `julianday()` (about a millisecond), and nothing for `DateTimeOffset`
or `DateOnly`.
**Decision:**
1. **Four functions, one per unit:** `DT_DIFFDAYS`, `DT_DIFFHOURS`, `DT_DIFFMINUTES`, `DT_DIFFSECONDS`. The piped value
   is the end: `End|$FN_DT_DIFFDAYS(Start)` ≡ `$FN_DT_DIFFDAYS(End, Start)` is `End − Start`, negative when the end
   comes first (the demo's order, and C#'s).
2. **The result is a `double`**, the elapsed time with fractions (`TimeSpan.TotalDays` and friends), and `double?` if
   either side is nullable, `null` when either is. Not a `TimeSpan` (the roadmap's first idea): `TimeSpan` has no
   filter branch, no parts, no literal, and SQL Server and SQLite translate no `TimeSpan` arithmetic or comparison, so
   a `TimeSpan` result would work on PostgreSQL only. A `TimeSpan`-returning difference can be added later when that
   sub-family exists.
3. **Types:** two `DateTime`, two `DateTimeOffset` (compared as instants) or two `DateOnly` (whole days through
   `DayNumber`, times 24, 1,440 or 86,400 for the other units). One overload per type, so mixing types (a `DateTime`
   with a `DateTimeOffset`) is rejected when parsed. `TimeOnly` isn't accepted, since a time of day has no direction
   across midnight.
4. **`DT_NOWOFFSET` and `DT_UTCNOWOFFSET`**, `DateTimeOffset.Now` and `UtcNow`, for an age on a `DateTimeOffset`
   column. They're new tokens, since a function without arguments can't overload on its result type.
5. **The core builds the .NET expression** (`(end - start).TotalDays`), which runs in memory and on PostgreSQL. The EF
   add-on gets **`UseDateDifferenceTranslation()`**, an opt-in query interceptor like 024's and 056's: on SQL Server
   `DATEDIFF(minute)` × 60 plus `DATEDIFF(microsecond)` over the remainder, and `DATEDIFF(day)` for `DateOnly`; on
   SQLite, `Ticks` for `DateTime`. It does nothing elsewhere. The add-on doesn't reference the SQL Server provider, so
   it finds `EF.Functions.DateDiff*` by reflection, only when the context's provider is SQL Server.
6. **The arithmetic error for `End - Start`** on two dates names the function (027's consequence).
**Considered:**
- **One `DT_DIFF(unit, a, b)`** with a unit argument: one token, but the unit is a string literal that `FunctionCatalog`
  can't describe, and the type of the answer would depend on a value.
- **Boundary counts like SQL Server's `DATEDIFF`** (23:59 to 00:01 is 1 day): what SQL users sometimes expect, but not
  what .NET or PostgreSQL compute, and it can't be made to agree across providers. `DT_DIFFDAYS` on two `DateOnly` is
  that count already, and `End.Date|$FN_DT_DIFFDAYS(Start.Date)` gives it for a `DateTime`.
- **A marker method translated by an EF plugin** (`IMethodCallTranslatorPlugin`), which could emit `julianday()` for
  `DateTimeOffset` on SQLite: more machinery (an options extension and SQL expression factories per provider), and an
  app without the add-on would then fail on every provider, PostgreSQL included.
**Consequence:** additive; package validation passes for all three packages. Not done from finding 6: the extension API
notes (a one-call registration, and a custom-function example written only against public API), left on the roadmap.
SQLite still can't compute a difference on `DateTimeOffset` or `DateOnly`; it joins the SQLite `DateTimeOffset` guard
follow-up from finding 3. On PostgreSQL, `DT_NOW` against a UTC column and `DT_NOWOFFSET` fail (pinned; use the
`UTC` forms). Tests: 100 in `DateDifferenceSelectorTests`, 192 in `DateDifferenceProviderTests` (64 per provider, a new
`Span` entity in the provider model).

### 066: Weeks are elapsed; months and years are complete calendar units (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** 065 covered days to seconds. Weeks have a fixed length, but months and years don't, so .NET has no
`TotalMonths` and "months between two dates" has more than one meaning: calendar boundaries crossed (SQL Server's
`DATEDIFF(month)`: Jan 31 to Feb 1 is 1), complete units elapsed (an age or a tenure: Jan 31 to Feb 28 is 0), or a
fraction with no standard definition. Filters like "customers 18 or older" or "subscriptions running 12+ months" need
complete units.
**Decision:**
1. **`DT_DIFFWEEKS`** is the day difference / 7, a `double`, like 065's functions and through the same fallback.
2. **`DT_DIFFMONTHS` and `DT_DIFFYEARS` count complete units, as an `int`** (`int?` with a nullable side, as 065):
   `(end.Year − start.Year) × 12 + (end.Month − start.Month)`, less one while the end's day of the month and time of day
   haven't reached the start's (for a negative span, plus one while the start's haven't reached the end's, so it
   counts toward zero). Years are complete months / 12. Same piped form and types as 065.
3. **The rule compares the day and time of day, not `start.AddMonths(n) ≤ end`.** So a Feb 29 start completes its
   year on Mar 1 in a non-leap year, and Jan 31 to Feb 28 is 0 months; PostgreSQL's `age()` agrees. .NET's `AddMonths`
   clamps to the month's last day (Feb 28), but SQLite's date modifiers overflow instead (Jan 31 + 1 month is Mar 3), so
   an `AddMonths` form wouldn't agree across providers.
4. **A `DateOnly` compares days only. A `DateTimeOffset` is read through `UtcDateTime`**, so two values in different
   offsets are compared on one calendar.
5. **Built from date parts** (`Year`, `Month`, `Day`, `TimeOfDay`), which PostgreSQL translates for all three types and
   every provider translates for `DateOnly`. Two gaps go to `UseDateDifferenceTranslation()`: SQL Server has no
   `UtcDateTime`, so the fallback reads a `DateTimeOffset`'s parts through `EF.Functions.AtTimeZone(x, "UTC")`; SQLite
   doesn't translate `TimeOfDay`, so it compares two of them as ticks since midnight (`x.Ticks - x.Date.Ticks`).
   SQLite still has nothing for `DateTimeOffset`.
**Considered:**
- **Calendar boundaries (`DATEDIFF` style).** Simpler, and one SQL function on SQL Server, but an age computed that way
  is a year too high until the birthday. It can be added later under its own tokens if asked for.
- **A fractional month** (days / 30.44, or the fraction of the end's month). No definition that users and databases
  share.
**Consequence:** additive; package validation passes for all three packages. Tests: 35 more in
`DateDifferenceSelectorTests` (135), and `DateDifferenceProviderTests` now has 108 per provider (324), with five more
`Span` rows for the calendar cases (Jan 31 to Feb 28, Feb 29 to Feb 28 and Mar 1, an hour short of two months, a
negative span), offsets that differ between start and end, and months/years with and without the fallback.

### 067: An opt-in accent-insensitive search, folded by the EF add-on (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** the base search ignores case (050) but not accents, so `jose` doesn't find `José` and `muller` doesn't
find `Müller`. In a Spanish, German or Polish back office that's the first thing users expect (Shapely Shop finding 8).
The demo wrote the search as an expression with Npgsql's `EF.Functions.Unaccent` and had to escape `%` and `_` itself.
The core can't use `EF.Functions` (006). A probe on SQLite, SQL Server 2022 and PostgreSQL 17 found: PostgreSQL's
`unaccent()` (an extension) and SQL Server's `_AI` collations fold accents and also `ł`, `ø` and `ß` (to `ss`); SQLite has
nothing. It also found that **EF evaluates a call on the search text in .NET** during parameter extraction, before any
query interceptor runs, so only the column reaches the database as a call.
**Decision:**
1. **Opt-in, per search:** new overloads `ConfigureSearch<T>(lookups, caseSensitive, ignoreAccents)`,
   `BaseSearchConfiguration.Configure<T>(lookups, caseSensitive, ignoreAccents)`, `ApplyBaseFilter(lookups, value,
   caseSensitive, ignoreAccents)` and `CreateBaseSearchLambdaExpression(…, caseSensitive, ignoreAccents)`. The default
   is unchanged (accents compared). New overloads, not a new optional parameter, so existing binaries keep working.
2. **A public marker, `SearchText.FoldAccents(string?)`**, wraps each lookup and the search text; the case rule (050)
   applies on top (`Fold(x).Contains(Fold(s)) || Fold(x).ToLower().Contains(Fold(s).ToLowerInvariant())`). It runs in
   memory: decompose (form D), drop non-spacing marks, and replace the Latin letters that don't decompose
   (`ß ẞ æ œ ø ł đ ð þ ħ ŧ ı`) as `unaccent` does, so the text folded in .NET agrees with the column folded in SQL. It's
   public so an expression search can use it too.
3. **The EF add-on gets `UseAccentInsensitiveSearch()`**, an opt-in query interceptor (as 056, 065): on PostgreSQL the
   column becomes `unaccent(x)` (the app installs the extension); on SQL Server `x COLLATE Latin1_General_100_CS_AI`.
   `_CS_` so that case is the case rule's job: `caseSensitive: true` then compares case on SQL Server, which the
   default `_CI_` collation can't (050's table). On SQLite a query with the marker throws `NotSupportedException`
   naming the option; on other providers EF reports the call as untranslatable. Methods are found by reflection, as in
   065, since the add-on references neither provider.
4. **The configured search keeps the flag** when the shaper's member filter skips lookups (060).
**Considered:**
- **Documenting the expression form only.** No new API, but every app re-solves escaping and the provider matrix.
- **A collation name as a parameter** (`Polish_100_CS_AI`). The probe found `Latin1_General_100` already folds `ł`, `ø`
  and `ß`; can be added later without breaking.
- **A SQLite user-defined function** (`SqliteConnection.CreateFunction` plus a model `HasDbFunction`). Needs connection
  and model hooks in every app; SQLite is mostly a test database here.
- **Folding the search text in the database too.** Not possible through an interceptor, since EF has already
  evaluated it; the .NET table in 2 makes the two sides agree instead.
**Consequence:** additive; package validation passes. `ApplyFilters(lookups, value, nodes, caseSensitive)` has no
accent overload (call `ApplyBaseFilter` then `ApplyFilters`). An index on the column isn't used (it wasn't for
`LIKE '%x%'` either). Tests: 37 in `AccentInsensitiveSearchTests` (in memory, the configured search, `IQueryShaper` and
a factory filter), 36 in `AccentSearchProviderTests` (12 per provider, a new `Word` entity in the provider model).

### 068: A custom function can be registered from its table alone (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** a custom function took one signature table and two records that differ only by genericity, each with
`[SelectorToken]`, `IFunctionSignatures` and two constructors (019, 034). The Shapely Shop demo found that boilerplate
(finding 6) and that the docs' `$FN_ACME_CLAMP` example used internal helpers (`ResultTypes.Fixed`,
`Implementations.*`) a consumer can't call.
**Decision:**
1. **`SelectorRegistry.Register(token, signatures, options)`**, beside the type-based `Register` and `RegisterAssembly`.
   The table is copied. The function parses in both forms through internal `TableFunctionSelector<T>` /
   `TableFunctionSelector` records that carry the token and the table; nothing else about parsing, overload
   resolution, errors or `ToString` changes.
2. **`FunctionOptions`**, a record with the attribute's settings (`Piped`, `PipedHint`, `Arguments`, `Category`), so
   options can be added later without breaking callers, which an optional parameter list wouldn't allow.
3. **Registering again** with equal signatures (the same `FunctionSignature` instances) and equal options does nothing.
   A different table, a token already held by selector types, or selector types for a token held by a table throws
   `InvalidOperationException`, as a type conflict does.
4. `FunctionCatalog` describes a table function from its options, with both forms available.
5. The docs' example is rewritten against public API only (`$FN_ACME_PERCENT`), and `TableRegistrationTests` registers
   the same function.
**Considered:**
- **A source generator** for the two records: no runtime change, but a second package to ship and maintain before
  0.1, and the records would still exist. Phase 6 already has a generator for discovery.
- **Making `ResultTypes` public:** a one-line lambda (`(_, _) => typeof(double)`) says the same, so the example uses
  that.
**Consequence:** additive; package validation passes. A table function's selectors are all one internal type, so code
that told functions apart by `GetType()` can't; use the token (`FunctionCatalog`, `PlainValue`). 21 tests in
`TableRegistrationTests`.

### 069: Completion inside function arguments, string literals and arithmetic (2026-11-29)
**Status:** accepted; implemented (2026-11-29).
**Context:** `filter.Next<T>(prefix)` (057) threw `ArgumentException` when the text ended inside function arguments
(`Reviews|$FN_ORDER_DESC(Cre`), a string literal or arithmetic (`Price * Pri`). Those are the places a grid's
expression editor spends most of its time, and per-element aggregate arguments (063,
`Lines|$FN_AGGR_SUM(Quantity * UnitPrice)`) made them more common.
**Decision:**
1. **Complete the selector the text ends in.** One scan keeps a stack of open parentheses (a function call when a
   `$` token comes right before the `(`, otherwise a group). The selector being completed starts after the innermost
   `(`, `,` or `+ - * /` (not the sign of an exponent, as in `1e-3`), and it is completed exactly as 057 completes a
   whole selector: split at its last top-level `|` or `.`, the head parsed under the filter, each member listed only
   when it parses there.
2. **Its root is the scope the parser would use.** An operand and a group's content are read against the root, as
   the arithmetic parser reads them. An argument is read against the function's `ArgumentScope`: the scope root
   (which, inside an argument, is that argument's own scope) or, for `TargetElement` (ordering, aggregates), the
   element of the function's target: the piped value, or the scope root for a call at the head of a chain. The parser
   parses arguments as standalone selectors of that type under the same filter, with no piped source, so the members
   listed are those a request would accept.
3. **`SelectorContinuations.Argument`** (`SelectorArgument(Function, Index, ScopeType, Constraints)`) names the
   innermost open function: the argument's index as written, its scope, and the constraints at that position across
   the overloads, with the piped value counted for `PipedForm.FirstArgument`. Init-only properties, not new positional
   parameters, so the record's constructor and `Deconstruct` don't change.
4. **Nothing is offered** where only a literal fits (every constraint `IsLiteral`, e.g. `$FN_ELM_ATINDEX(`), where the
   scope isn't known (a `TargetElement` function on a non-collection, or a function with no generic form), and inside
   a string literal, which sets `InStringLiteral` with the text after the quote as `Partial`.
5. **What is checked:** the selector being completed, and for each open function its token ("Unknown function") and
   its piped value, which throw `SelectorParseException`. Earlier, complete arguments aren't parsed; the whole
   selector checks them when it's sent.
**Considered:**
- **Checking each member by closing the text** (`…(Stars)` with the missing `)` added) and parsing the whole
  selector: closest to a real request, but an incomplete call fails for its argument count or types
  (`$FN_DT_DIFFDAYS(Sta` needs a second argument), so most candidates would be dropped.
- **Filtering members by the position's constraints:** a member can lead to a matching value (`Customer.` then
  `Age`), so only literal-only positions are emptied; the constraints are returned for the UI to use.
**Consequence:** additive: those inputs threw before, and package validation passes. The old "not supported yet" test
is replaced by 21 tests in `NestedSelectorCompletionTests`.

### 070: No ASP.NET endpoint package; the app serves the description (2026-12-01)
**Status:** accepted.
**Context:** design note A (Shapely Shop) split a grid catalog into what the library knows and what the app decides,
and left an optional `QueryShaper.AspNetCore` package (an endpoint helper such as `MapQueryMetadata()`, a grid
registry, `QueryRequestException` → 400) as the last step. The library's part is done: `IMapper.Describe` (053),
`FilterConditions.For` (054), `filter.Next` (057), `DescribeFields` (058), `DescribeColumns` (059).
**Decision:**
1. **No endpoint package.** The descriptions are the library's contract, as typed C# models; serving them is the app's.
2. **A documented example instead:** `query-shaper.md` → "Serving the description to a UI", a minimal API endpoint
   over `DescribeColumns` with a per-caller shaper, and one exception handler that maps `QueryRequestException` to a
   400 with its `path`.
3. **Grouped-request metadata** (`QueryLimits` without `MaxGroupKeys` / `MaxAggregates`, no description of what a
   grouped request accepts), which the roadmap tied to the package, is decided on its own, as core description API.
**Considered:**
- **The package:** with 058 and 059 the endpoint it would replace is about 15–20 lines, and what remains is
  app-specific (how the caller's filter is chosen, grid names, auth, labels), so a helper would need hooks for all of
  it or impose one way. It would also make a route and a JSON shape public contract at `0.1.0-preview`, add an ASP.NET
  dependency, and give users a third package to choose.
- **Serializable descriptions** (`[JsonIgnore]` on `Type` / `PropertyInfo`, type names as strings) so an app could
  return them as-is: that makes the library's JSON a contract by another route. Left for later if apps ask.
**Consequence:** design note A is closed. Revisit only if several apps write the same endpoint and its shape settles.

### 071: Filter conditions a provider can't run are a request error (2026-12-01)
**Status:** accepted; implemented (2026-12-01).
**Context:** on SQLite a `DateTimeOffset` comparison builds but fails when the query runs (a 500 through
`IQueryShaper`), and `Equals` compares the stored text, so it silently misses the same instant stored at another
offset (Shapely Shop finding 3 follow-up). `UnsortableTypes` (045) already turns orders a provider can't run into a
400; filters had no equivalent.
**Decision:**
1. **`QueryShaperOptions.UnsupportedConditions`**, an `ISet<UnsupportedCondition>`, where `UnsupportedCondition` is a
   public `record struct (Type Type, FilterCondition Condition)`. Pairs, not types: a probe showed `In` / `NotIn` and
   emptiness on a `DateTimeOffset` run correctly on SQLite, so rejecting the type would drop working filters.
2. **The check** runs in `IQueryShaper`'s filter validation (`filters`, and a grouped request's `having`): the field's
   built type, nullable unwrapped, with the condition. A match is a `QueryRequestException` at `[i].condition`. A
   collection's element conditions aren't checked. The trusted extension methods aren't guarded, as with 045.
3. **`ProviderUnsupportedConditions`** in the EF add-on, shaped like `ProviderUnsortableTypes`. Its contents come from
   `ConditionProbe`, which runs every value condition (`Equals`, `NotEquals`, the four comparisons, `In`, `NotIn`) on
   every probed type through the filter builder and compares the rows with the same filter in memory.
   `ConditionGuardProviderTests` pins each set to exactly what fails. SQLite: the comparisons and `Equals` /
   `NotEquals` on `DateTimeOffset`; `In` / `NotIn` on `ulong` (values above `long.MaxValue` are missed). SQL Server
   and PostgreSQL: empty, confirmed by the probe on 2026-12-01 after 072.
4. **Descriptions agree:** `DescribeFields` and `DescribeColumns` leave the pairs out of `Conditions`.
   `FilterConditions.For` and `MappedMember.Conditions` stay provider-independent.
**Considered:**
- **A set of types (`UncomparableTypes`)**, the first proposal: simpler, but it would reject `In` on a
  `DateTimeOffset`, which works.
- **Leaving it documented:** the wrong-rows case gives no error at all, so documentation alone doesn't protect a caller.
- **Guarding the other cases in the same family** (emptiness on an EF complex property, `DT_DIFF*` / `DT_NOW` per
  provider and overload): they need the EF model or a per-function matrix. Left documented.
**Consequence:** additive; package validation passes for both packages. 8 tests in `UnsupportedConditionTests`, 2 in
`QueryDescriptionTests`, 2 × 3 providers in `ConditionGuardProviderTests`.

### 072: `TimeSpan` lists are one scalar parameter per value (2026-12-01)
**Status:** accepted; implemented (2026-12-01).
**Context:** 028 inlined lists of `TimeOnly`, `TimeSpan` and `DateTimeOffset`, because SQLite compares those elements
of a JSON list parameter in the wrong text format. The condition probe of 071, run on PostgreSQL, found `In` / `NotIn`
on a `TimeSpan` missing rows: Npgsql writes a negative inlined `TimeSpan` such as `-2.06:07:08.5` as
`INTERVAL '-2 06:07:08.5'`, which PostgreSQL reads as minus two days plus six hours. The same value as a parameter
matches.
**Decision:**
1. A `TimeSpan` list (`In`, `NotIn`, `ContainsAny`, `ContainsAll`) is built as one equality per value, each value a
   scalar parameter: `x = @p0 OR x = @p1 …`, and for `ContainsAll` one `Any` per value joined with `AND`. No JSON and
   no literal, so it runs on every provider.
2. `TimeOnly` and `DateTimeOffset` lists stay inlined: they pass the probe on all three providers, and a scalar
   `DateTimeOffset` equality on SQLite compares the stored text (071).
**Considered:**
- **`(TimeSpan, In / NotIn)` in `ProviderUnsupportedConditions.PostgreSql`:** rejects every `TimeSpan` list on
  PostgreSQL over a literal bug that only negative values hit.
**Consequence:** a fix, no API change. The SQL for a `TimeSpan` list grows with the list (at most `MaxListValues`
parameters) and EF caches one shape per list length, still better than inlining, which cached one per value. All 519
provider tests pass on SQLite, SQL Server and PostgreSQL; `ConditionGuardProviderTests` confirms the SQL Server and
PostgreSQL sets of 071 are empty. `TimeListValues_StayInlined` is split into a `TimeOnly` test and
`TimeSpanListValues_AreOneScalarParameterEach`.

### 073: Where nulls go in an order is server configuration (2026-12-01)
**Status:** accepted; implemented (2026-12-01).
**Context:** Shapely Shop finding N5. Where null values go in an order is the database's choice: PostgreSQL sorts them
as the largest value (last ascending, first descending), SQL Server, SQLite and LINQ to objects as the smallest. The
same request gives different pages per provider, and a "best rated" list on PostgreSQL starts with unrated products.
Coalescing the order field to a value past the end works for numbers and `DateTime`, but needs a value no row can
have, a date literal needs a trailing `Z` on PostgreSQL `timestamptz`, and a `DateTimeOffset` can't be coalesced to a
literal at all.
**Decision:**
1. `QueryShaperOptions.OrderNulls`, a `NullsPosition?` (`First`, `Last`). `null`, the default, leaves it to the
   database, so nothing changes until a server sets it.
2. It applies to every order `IQueryShaper` builds: a request's order, the default order and tie-breaker (also on the
   paging fallback), and a grouped request's order and key tie-breakers. The `ApplyOrder` extensions are trusted code
   with no options (decision 041) and leave it to the database.
3. Built as two sort keys: `x == null` (ascending for `Last`, descending for `First`), then `x` in its direction.
   LINQ to objects and EF on SQLite, SQL Server and PostgreSQL translate it, so no provider-specific SQL
   (`NULLS FIRST`) is needed.
4. Only a value whose type can be null (a reference type or `Nullable<T>`) gets the extra key. A value that's null in
   SQL but typed as not null (a member behind an optional navigation, finding N4) isn't moved.
**Considered:**
- **A `nulls` field on each order** (`"nulls": "Last"` in the request, `OrderParameters.Nulls`, `GroupOrder.Nulls`):
  implemented first, then dropped. Every client would have to send it on every call, while the placement is a
  property of the app, not of a request. A client that needs the other end for one order can still coalesce the field.
- **Documenting the coalesce workaround only:** done first, but it can't cover `DateTimeOffset`, and each client has
  to repeat it.
**Consequence:** additive; package validation passes. 17 tests in `NullsPositionTests` (SQLite and in memory: request
orders, a computed average, default order, grouped orders and key tie-breakers, the extensions unchanged) and
6 × 3 providers in `NullOrderProviderTests`.

### 074: A grouped request's page has its own caps (2026-12-01)
**Status:** accepted; implemented (2026-12-01).
**Context:** Shapely Shop finding N3. A grouped request's `page` was checked against `MaxPageSize` and defaulted to
`DefaultPageSize`, the grids' caps. A report is often a full breakdown (12 months × 24 categories = 288 groups), so
the demo skipped `ApplyGroupedPagedAsync` and capped the rows itself, since raising `MaxPageSize` would raise it for
every grid too.
**Decision:**
1. `QueryShaperOptions.MaxGroupPageSize` and `DefaultGroupPageSize`, both `int?`. Not set, a grouped request uses
   `MaxPageSize` and `DefaultPageSize` as before, so nothing changes until a server sets them. A default left unset
   is capped by a smaller grouped maximum instead of failing startup.
2. Checked at startup like the grid caps: each at least 1 when set, and the default no more than the maximum.
3. `IQueryShaper.ResolveGroupPage(page)` resolves a grouped page, a default interface member that falls back to
   `ResolvePage`, so a hand-written shaper still compiles. `ApplyGroupedPaged` and the EF add-on's
   `ApplyGroupedPagedAsync` use it; errors keep their paths (`page.size`) and wording.
4. `QueryLimits` reports the effective values as `init` properties, not new constructor parameters: it shipped in
   `0.2.0-preview` as a positional record, so a new parameter would break its callers.
**Considered:**
- **Raising `MaxPageSize`:** what the demo would have had to do; it lets every grid return as many rows.
- **No cap for grouped requests:** a report's size depends on the data (keys with many values), so it still needs one.
**Consequence:** additive; package validation passes. 11 tests in `GroupPageSizeTests` (core and EF paging, startup
checks, the description).

### 075: Selector completion on the shaper (2026-12-01)
**Status:** accepted; implemented (2026-12-01).
**Context:** Shapely Shop finding N2. `DescribeFields` and `DescribeColumns` are on `IQueryShaper`, so a
factory-created shaper describes under its own filter (058, 059). Completion (`Next`, 057) is only on `MemberFilter`.
To complete under what a caller's requests are checked against, the demo rebuilt the factory's combination
(`options.MemberFilter.Only(c => role.Allows(c))`), reading the options directly and repeating a rule that would drift
silently if the factory changed.
**Decision:**
1. `IQueryShaper.Next<T>(prefix)` and `Next(Type root, prefix)`, answering with `MemberFilter.Next` under the
   shaper's own filter: the global one, or a factory-created shaper's combination.
2. A prefix that doesn't parse is a `QueryRequestException` at `prefix`, like `DescribeFields`'s `from`, so the
   app's one 400 handler covers it.
3. Default interface members that throw `NotSupportedException`, as `DescribeFields` and `DescribeColumns` do.
**Considered:**
- **Exposing the shaper's effective `MemberFilter`:** more general, but it makes how the factory combines filters
  public API that has to stay stable, and every other description already answers from the shaper.
**Consequence:** additive; package validation passes. 7 tests in `ShaperNextTests`, including one that the shaper's
answer equals the hand-combined filter's for several prefixes.

### 076: Null propagates through a selector chain (2026-12-01)
**Status:** accepted; implemented (2026-12-01).
**Context:** Shapely Shop findings N4 and N6. A selector's type said "never null" where SQL returned NULL: a math or
`DT_ADD*` function on a nullable value (`…|$FN_AGGR_AVG|$FN_MATH_ROUND(2)` was `double`), a value behind an optional
navigation (`Shipment.ShippedAt`). So `OrderNulls` (073) skipped them, `IsEmpty` wasn't offered or meant "equals 0", and
the descriptions reported the wrong type. A probe of 35 selectors on SQLite and in memory showed the same in more
places: string functions on a nullable string, a member after `ELM_FIRST` on objects, nullable math and date-add
arguments. SQL gave NULL every time; in memory each one threw (`InvalidOperationException` or
`NullReferenceException`). Arithmetic, date parts on a nullable struct (`Deleted.Year`) and `DT_DIFF*` already lifted.
**Decision:**
1. Null propagates like C#'s `?.`: a step whose input can be null gives null, and a value result becomes nullable. The
   declared type (parse), the built type and the value agree, and match SQL.
2. "Can be null" is: a `Nullable<T>`; a property whose C# nullable annotation says so (`Category? Parent`,
   `string? Description`), read with `NullabilityInfoContext`; anything read through one; and `ELM_FIRST` / `ELM_LAST` /
   `ELM_AT` on a collection of objects. Unannotated code counts as not null, so it keeps today's types. Collections
   aren't lifted; a value read inside a collection's elements is lifted only by its own path (`Parts.Next.Id` is
   `IEnumerable<int?>`).
3. A function that handles null itself says so (`HandlesNull` on `SelectorTokenAttribute` / `FunctionOptions`) and is
   called with the null: `COALESCE`, `STR_ISNULLOREMPTY`, `STR_ISNULLORWHITESPACE`, `STR_CONCAT`, `STR_COMPARE`,
   `MATH_MAX`, `MATH_MIN`, `DT_DIFF*`. Any other function, custom ones included, is resolved against the non-null type
   of a null-able piped value and its result is lifted.
4. Math functions and `DT_ADD*` also lift on a nullable argument, in their builders and declared types.
5. Built as a null check in front of the step (`x.P == null ? null : (int?)x.P.Id`); EF Core translates it on SQLite,
   SQL Server and PostgreSQL (`NullOrderProviderTests`).
**Considered:**
- **Fixing N6 alone (math functions):** the probe found the same bug in five more places; a second breaking release
  would follow.
- **Treating every reference as nullable:** would make every value behind a required navigation nullable. The
  annotations are what the model's author already wrote.
- **Lifting only in QueryShaper** (an `IsEmpty` that also tests the navigation): leaves the types wrong for
  descriptions, maps and in-memory evaluation.
**Consequence:** a grammar change under 032 (declared and built types), so PropertySelectors 0.3 and QueryShaper 0.4,
which pins its minor. Package validation passes (only additions to the API). Not covered: a nullable argument to a
string function (`STR_SUBSTRING(MaybeIndex)`) still throws in memory. Tests: 58 in `NullPropagationTests`, 7 in
`NullPropagationRequestTests`, 3 × 3 more in `NullOrderProviderTests`; six existing tests now expect the nullable
types.

### 077: Functions are written by name with `()`; the `$FN_` tokens are removed (2026-12-01)
**Status:** accepted (2026-12-01); spec written as grammar 0.4 in `property-selectors.md`, not implemented.
Supersedes the `$FN_` token form used since 003, the meaning of
the reserved `$` prefix (030.3) and the vendor-prefix advice (032.5).
**Context:** the `$FN_` prefix was chosen at the start. `$` because no C# property can start with it, so a function
could never be mistaken for a property; `FN_` to leave room for other `$` kinds (namespaces, static values such as an
enum argument). None of those turned out to be needed. What remains is a syntax that reads worse than LINQ: Shapely
Shop's UI converts `Reviews|$FN_ORDER_DESC(CreatedAt)|$FN_ELM_FIRST|Stars` to
`Reviews.OrderByDescending(CreatedAt).First().Stars` for people to read (`friendlySelectors.ts`, about 300 lines), and
section 6 of the roadmap lists the tokens as an adoption risk. The library has one consumer (the lab and the demo),
so the break is cheap now and expensive later.
**Decision:**
1. **A function is a name directly followed by `(`.** `()` is required, also with no arguments: `First()`,
   `Count()`, `UtcNow()`. A name is a C# identifier, matched case-sensitively, with the same case hint as properties
   (030.2): "Unknown function 'first'. Function names are case-sensitive: 'First'." A property never takes `(`, so
   the two can't be confused: `Phones|Count` is the list's `Count` property and `Phones|Count()` is the aggregate. A
   name followed by `(` is always a function, never a property lookup; an unregistered one is "Unknown function
   'Frist'". This is the guarantee `$` gave (030.3).
2. **`|` stays.** `.` navigates inside a path and `|` starts a selector on the piped value (022, 023); a function
   follows `|`. `.` after `)` is still rejected with the piped form: `First().Number` → "write 'First()|Number'". A
   literal can start a chain as before (`5|Sqrt()`), which a `.`-based call syntax couldn't give (`5.` is a malformed
   number).
3. **Everything else keeps its meaning:** arguments resolve against the scope root (031), the piped value is the
   first argument (016), the static form stays where it exists (`Coalesce(Nickname, Name)`, `Greatest(Price, 1)`), no
   space between a name and its `(` (`Round (2)` is rejected), `@` escapes a name as a property (`@First()` is "'('
   can't follow a property name"), and `:` stays reserved (031.2).
4. **`$` stays reserved** outside quoted strings, for a later use. Text in the old form gets a migration hint, not
   "Unknown function": "'$FN_ELM_FIRST' is the old syntax. Write 'First()'." Message wording isn't contract (032.4),
   so the hint can go at 1.0.
5. **A missing `()` gets a hint.** When a property isn't found and a function with that name exists: "Property
   'First' was not found on type 'List<Phone>'. To call the function, write 'First()'." The case it can't catch: the
   element type has a property with the function's name, and the path projects to it, as C# would.
6. **The names** follow one rule: a function that mirrors a .NET member takes that member's name; a name is invented
   only where .NET has none. The table is below. Built-ins can share a name as overloads (019) as long as no call is
   ambiguous. `MATH_MAX` / `MATH_MIN` become `Greatest` / `Least` (the SQL names they translate to): merging them with
   the aggregates would need the argument scope (031; aggregates and ordering resolve against the element) to vary
   per overload, and it's set per function.
7. **One owner per name, whatever the signature.** An overload added to someone else's name could change which
   overload an existing selector picks (019), so a name belongs to one registration:
   - Registering a name that's taken throws at startup, built-in or not. Registering the same table again does
     nothing, as today.
   - A name that differs from a registered one only by case is rejected, so the case hint has one answer.
   - `FunctionOptions.Replace = true` takes over a **built-in's** name explicitly: the app's function answers to it,
     and the built-in is unreachable in that process. It isn't allowed over another app registration; that clash is
     the app's own to fix.
   - Built-ins are registered before any app registration, so a clash is caught whatever the startup order.
   - A new built-in that takes a name an app registered makes that app's startup throw, with both fixes in the
     message: "'Percent' is now a built-in function. Rename yours, or register it with Replace = true to keep it."
     Never a silent change of meaning.
   - Packages expose their tables with a suggested name, and the app registers them, so the app chooses the name and
     two packages can't lock each other out. `RegisterAssembly` keeps the attribute's name; a package that wants its
     names to be the app's choice offers tables.
8. **Amends 032.5:** a new built-in name can now collide with an app's function, so it ships in a **minor** release,
   never a patch, and the CHANGELOG lists it under "New function names". A new overload on an existing built-in name
   stays additive under 032.3.
9. **Public API:** the `SelectorDefaults` constants hold the names (`SelectorDefaults.ElementFirst == "First"`);
   `FunctionStart` and `ComplexSelectorStart` go. `ToString()` writes names, always with `()`. Metadata and
   completions (`FunctionCatalog`, `SelectorContinuations`, `IMapper.Describe`, `DescribeColumns`) report names, and a
   completion inserts `Name(`. `SelectorRegistry.Register` takes a name.
10. **`STR_LENGTH` is removed.** Since 076, the `Length` property lifts through a nullable string
    (`Description.Length` is `int?`), so the function only duplicated it. `Name|Length` and `Name.Length` read the
    property.
11. **The date differences are `DiffDays` … `DiffYears`**, with the direction they have today (065, 066): the piped
    value is the end, the argument the start, so `ShippedAt|DiffDays(CreatedAt)` is `ShippedAt - CreatedAt` in days,
    the same as `DiffDays(ShippedAt, CreatedAt)`, and negative when the end comes first.
12. **Versions:** grammar 0.4; PropertySelectors `0.4.0`; QueryShaper and the EF add-on `0.5.0` (they pin the minor).
    Package validation needs suppressions for the removed and changed constants.

**Names:**

| Today | Name | Notes |
|---|---|---|
| `AGGR_COUNT` | `Count` | `Phones\|Count` (no parentheses) is the list's property |
| `AGGR_LONG_COUNT` | `LongCount` | |
| `AGGR_COUNTDISTINCT` | `CountDistinct` | no .NET member; non-null values, as today (020) |
| `AGGR_SUM` | `Sum` | `Lines\|Sum(Quantity * UnitPrice)`, the argument on the element |
| `AGGR_AVG` | `Average` | |
| `AGGR_MIN`, `AGGR_MAX` | `Min`, `Max` | aggregates only |
| `ELM_FIRST`, `ELM_LAST` | `First`, `Last` | |
| `ELM_ATINDEX` | `ElementAt` | |
| `ORDER_ASC`, `ORDER_DESC` | `OrderBy`, `OrderByDescending` | |
| `THEN_ORDER_ASC`, `THEN_ORDER_DESC` | `ThenBy`, `ThenByDescending` | |
| `MATH_CEILING`, `FLOOR`, `ROUND`, `TRUNCATE`, `SIGN` | `Ceiling`, `Floor`, `Round`, `Truncate`, `Sign` | |
| `MATH_POW`, `SQRT`, `EXP`, `LOG`, `LOG10` | `Pow`, `Sqrt`, `Exp`, `Log`, `Log10` | |
| `MATH_SIN`, `COS`, `TAN`, `ASIN`, `ACOS`, `ATAN`, `ATAN2` | `Sin`, `Cos`, `Tan`, `Asin`, `Acos`, `Atan`, `Atan2` | |
| `MATH_MAX` | `Greatest` | SQL `GREATEST`; `Price\|Greatest(1)` ≡ `Greatest(Price, 1)` |
| `MATH_MIN` | `Least` | SQL `LEAST` |
| `STR_LENGTH` | removed | the `Length` property (point 10) |
| `STR_TOUPPER`, `STR_TOLOWER` | `ToUpper`, `ToLower` | |
| `STR_TRIM`, `TRIMSTART`, `TRIMEND` | `Trim`, `TrimStart`, `TrimEnd` | |
| `STR_SUBSTRING`, `INDEXOF`, `REPLACE` | `Substring`, `IndexOf`, `Replace` | |
| `STR_CONTAINS` | `Contains` | a collection `Contains` later would be an overload of this name |
| `STR_STARTSWITH`, `STR_ENDSWITH` | `StartsWith`, `EndsWith` | |
| `STR_CONCAT` | `Concat` | |
| `STR_JOIN` | `Join` | static form only, as today |
| `STR_COMPARE` | `Compare` | `string.Compare` |
| `STR_ISNULLOREMPTY`, `STR_ISNULLORWHITESPACE` | `IsNullOrEmpty`, `IsNullOrWhiteSpace` | |
| `DT_ADDYEARS` … `DT_ADDMILLISECONDS` | `AddYears` … `AddMilliseconds` | |
| `DT_NOW`, `DT_UTCNOW` | `Now`, `UtcNow` | `DateTime` |
| `DT_NOWOFFSET`, `DT_UTCNOWOFFSET` | `NowOffset`, `UtcNowOffset` | `DateTimeOffset`; see the open question |
| `DT_TODAY` | `Today` | |
| `DT_DATETIME`, `DT_DATEONLY`, `DT_TIMEONLY` | `DateTime`, `DateOnly`, `TimeOnly` | literals: `DateTime("2025-01-31T08:30:00")` |
| `DT_DIFFDAYS`, `HOURS`, `MINUTES`, `SECONDS`, `WEEKS` | `DiffDays`, `DiffHours`, `DiffMinutes`, `DiffSeconds`, `DiffWeeks` | `ShippedAt\|DiffDays(CreatedAt)`, end minus start (point 11) |
| `DT_DIFFMONTHS`, `DT_DIFFYEARS` | `DiffMonths`, `DiffYears` | complete units (066): `Today()\|DiffYears(BirthDate)` |
| `COALESCE` | `Coalesce` | |

Examples:

```
Reviews|OrderByDescending(CreatedAt)|First()|Stars
Lines|Sum(Quantity * UnitPrice)|Round(2)
Reviews.Stars|Average()|Round(2)
UtcNowOffset()|DiffDays(CreatedAt)
Nickname|Coalesce(Name)|Trim()
(Price * 1.21)|Round(2)
Created|AddDays(TrialDays)|Year
```

**Settled while drafting (2026-12-01):** `DiffDays` over `DaysSince` (point 11), `Length()` dropped (point 10), no
rename map on `RegisterAssembly` (point 7), and `NowOffset` / `UtcNowOffset` kept: .NET spells them
`DateTimeOffset.Now` / `.UtcNow`, so there's no .NET name to follow, overloads of `Now()` can't tell the two apart (no
arguments), and these sort next to `Now` / `UtcNow` in completions.

**Considered:**
- **Keeping `$FN_` as an alias:** two spellings forever, in the docs, tests, `ToString()` and every text comparison
  (QueryShaper's duplicate-order check compares selector text). The only consumer can migrate with a script.
- **`.` instead of `|` before a call** (C#-like): `.` would mean navigation in a path and "pipe" after a call, hiding
  the difference 023 depends on (`Names.Length` vs `Names|Length`), and `5.Sqrt()` clashes with number literals. It
  would also look enough like C# to invite `.Where(x => …)`.
- **One `Max` / `Min` for aggregates and math:** resolvable by argument count and subject type, but the argument
  scope is per function. `Greatest` / `Least` avoid it and match SQL.
- **An app's function silently shadowing a later built-in:** stable for that app, but nothing tells it a built-in now
  exists, and the same text means different things in different apps. Point 7 makes the takeover explicit.
- **Requiring a vendor prefix on custom names** (`Acme_Percent()`): no collisions ever, but it brings back the
  unreadable part for exactly the functions an app cares most about.
- **`DaysSince` … `YearsSince`** (the demo's names): read well piped (`end|DaysSince(start)`), but not in the static
  form (`DaysSince(ShippedAt, CreatedAt)`). `DiffDays` reads the same in both.
- **A rename map on `RegisterAssembly`:** registering tables already lets the app choose the name; a second way to do
  it isn't needed.
**Consequence:** breaking under 032 for every function selector's text. In this repository, about 1,200 `$FN_`
occurrences in `src`, 2,100 in `tests` and 500 in `docs`, plus `samples` and `lab`, across about 215 files; then the
demo. A one-off rewrite script in `lab/` (not shipped) maps tokens to names and adds missing `()`. The demo's
`friendlySelectors.ts` shrinks to `|` ↔ `.` for display, or goes. Closes the roadmap's "Display names for functions"
and section 6's "Readability of the `$FN_` token syntax".

### 078: Built-in functions are tables, and literals are one record (2026-12-02)
**Status:** accepted; implemented (2026-12-02).
**Context:** every built-in function was a pair of records, `XSelector<T>` and `XSelector`, with the same attribute
copied on both. The generic record only held constructors and pointed at the non-generic record's table. Each literal
type (`int`, `long`, `double`, `decimal`, `bool`, `string`) was a pair too. Table registration (decision 077.7)
already gives a function both forms through one internal pair, `TableFunctionSelector<T>` / `TableFunctionSelector`,
and `FunctionOptions` carries everything the attribute does. A function type has no behavior beyond its table and
attribute: `PropertyAccess` and `SegmentToString` can't be overridden outside the library.
**Decision:**
1. Each built-in is a static class with its `Table` and a `BuiltInFunction Function` (name, table, options), listed in
   `Registration/BuiltInFunctions.All`. `SelectorRegistry.Initialize` registers that list as built-ins; it no longer
   scans the library's own assembly. `[SelectorToken]` and `RegisterAssembly` stay for custom functions.
2. The family bases `ElementFunctionSelector<T>` and `OrderingFunctionSelector<T>` are deleted (they were empty).
3. Literals are one internal pair, `LiteralSelector<T>` / `LiteralSelector`, holding the value as `object`. Code that
   needs a kind matches the value (`ILiteralSelector { Value: int }`), replacing `IIntegerLiteralSelector` and
   `IStringLiteralSelector`.
4. The table-factory cache is keyed on the table instance (by reference) and the element type, and the table carries
   its name, so parsing a function no longer allocates its name a second time.
**Considered:**
- **Non-generic segments, with `PropertySelector<T>` only as a typed front:** would remove the generic form of every
  node, arithmetic included. But the generic chain's head, and every argument parsed in the generic form, has to be a
  `PropertySelector<T>`, so the root couldn't also be the first segment. That breaks the public shape (`ChildSelector`,
  the root's `PlainValue`, `with` copies) for little gain once functions and literals are single definitions.
- **Removing the two-type extension path:** custom function types do nothing a table can't, but that's a public API
  decision, left to the next API pass.
**Consequence:** no public API or behavior change; expressions are identical. About 140 records removed. Parsing a
function measured the same within noise, with one string allocation fewer on the table path; a literal boxes its value
when parsed instead of when built. New built-ins need one line in `BuiltInFunctions.All`. Arithmetic stays a
generic/non-generic pair (one node kind, logic already shared), and so would the planned condition nodes.

### 079: Condition selectors (2026-12-03)
**Status:** accepted (2026-12-03).
**Context:** a selector can compute a number (`Price * 1.21`) but not a `bool` from two values, so "is this order
profitable", a bucket for a report or a conditional aggregate needs a database column or a hand-written expression.
The roadmap's "Before 1.0" item proposed condition selectors; the open points were settled on 2026-12-03.
**Decision:**
1. **Operators:** `==`, `!=`, `<`, `>`, `<=`, `>=`, `&&`, `||` and unary `!`, with groups. They extend the arithmetic
   parser (one expression parser), with C#'s precedence, loosest first: `||`, `&&`, `==` `!=`, `<` `>` `<=` `>=`, `+`
   `-`, `*` `/`, unary `-` `!`, then an operand, which is a whole chain (the pipe binds tighter than any operator). The
   nodes are one generic/non-generic pair, like arithmetic (078). The result is always `bool`.
2. **`||` and the pipe: longest match.** `||` is OR and a lone `|` is the pipe, as C# reads `|` / `||`. Two pipes in a
   row were an empty step before, so this is additive. `| |` (with a space) stays an empty step.
3. **Comparison types.** Numbers widen as in arithmetic. A date or time type (`DateTime`, `DateOnly`, `TimeOnly`,
   `DateTimeOffset`, `TimeSpan`) compares with the same type. `bool` and `Guid` take only `==` / `!=`. An enum compares
   with the same enum, or with a string literal holding a member name (case-sensitive, comma-separated names for
   `[Flags]`), the same rule as QueryShaper's filters (008.4); an unknown name is rejected. Strings take only `==` /
   `!=`; for ordering, the error points to `Compare()`. Nullable operands follow C#: `int? > int` is `bool`, false when
   either side is null, and `==` is true when both are null.
4. **A `null` literal,** only as an operand of `==` / `!=` against a nullable or reference operand:
   `ShippedAt == null`. Anywhere else `null` keeps its meaning as a property name; `@null` reaches a property named
   `null` inside a condition. `null == null` and a non-nullable operand are rejected.
5. **`&&`, `||` and `!` take `bool` only.** A `bool?` operand, including one lifted by null propagation (076, an
   optional navigation's `Customer.IsVip`), is rejected with a hint: write `X == true` (null counts as false) or
   `X != false` (null counts as true). No three-valued logic, so memory and SQL agree and the result maps into `bool`.
6. **Chained comparisons are rejected** (`a < b < c`, `a == b == c`), with a hint to join them with `&&`; a comparison
   inside a comparison needs explicit parentheses. A single `=` is rejected with a hint (`==`), as is a single `&`
   (`&&`).
7. **Literals in a condition are query parameters.** In a selector that contains a comparison or a logical operator,
   every literal that is an operand of an operator (`137` in `Price > 137`, `1.21` in `Price * 1.21 > Cost`) is built
   as a closure value, which EF sends as a parameter: requests that differ only by a value share one compiled query
   and one database plan. Function arguments stay constants (some providers need `Round(x, 2)`'s digits inline), and so
   do literals in a selector without a condition, as before. `null` stays a constant.
8. **Errors:** reported when the selector is parsed where the operand types are known (the generic form), otherwise
   when the expression is built, as for arithmetic, with the operator's position.
9. **`ToString()`** writes canonical spacing and only the parentheses precedence needs, plus the ones rule 6 requires.
10. **Versioning:** additive under 032, released as a minor with its own grammar section.
**Considered:**
- **`and` / `or` keywords:** collide with identifiers and would be a second spelling.
- **SQL three-valued logic for `bool?`:** matches SQL, but C# has no `&&` on `bool?`, the result would be `bool?`
  everywhere, and in-memory and SQL results could differ.
- **Literals as constants, parameters later:** every distinct value a client sends would compile a new EF query and a
  new database plan, filling both caches.
- **An enum compared with a number:** unreadable in a request or a stored view; the member name is what a client knows.
**Consequence:** a condition is an ordinary `bool` selector: QueryShaper can map, order, group and filter by it
(`Equals true`) with no change. `Where(cond)`, `Any(cond)`, `All(cond)`, `Count(cond)` and `If` / `Switch` build on
it as separate items.

### 080: Conditional values, `If` and `Switch` (2026-12-03)
**Status:** accepted; implemented (2026-12-03).
**Context:** with conditions (079), a selector can compute a `bool`, but not choose a value by one. Report buckets, a
custom sort order and conditional aggregates need SQL's `CASE`. The roadmap's "Before 1.0" item proposed two functions;
the open points were settled on 2026-12-03.
**Decision:**
1. **Two functions, one per SQL form,** in a new `FunctionCategory.Conditional`. `If(cond1, value1, …, [else])` is the
   searched form, `Value|Switch(match1, value1, …, [else])` the simple form. Both build nested `Expression.Condition`,
   which EF translates to `CASE WHEN`. Functions, not syntax: a ternary needs `:` (reserved, 031.2), and SQL keywords
   collide with identifiers.
2. **The else is optional.** An even number of pair arguments means no else: the result is null when nothing matches,
   as in SQL, and a value type is lifted to nullable (076).
3. **Values unify like `Coalesce`'s:** numbers widen, other types must match exactly, collections are rejected. The
   result is nullable if any value is nullable or there's no else.
4. **`If`'s conditions must be `bool`.** A `bool?` is rejected with the hint from 079.5 (`X == true`).
5. **A piped `If` is allowed** (`IsActive|If("Yes", "No")`): the piped value is the first condition, as for every
   function whose piped value is its first argument (016). Its first parameter is a `bool`, so `FunctionCatalog.After`
   offers `If` only after a `bool`.
6. **`Switch`'s matches follow `==`'s rules** (079.3): any operand `==` accepts against the subject, including a
   property, a chain, or an enum member name in quotes. A literal match is a query parameter, like a condition's operand
   (079.7); values stay constants, like other function arguments. A null subject matches nothing and goes to the else.
   `null` is not a match, because outside a condition it is a property name (079.4); `If(X == null, …)` covers it. The
   subject must be a single value, not a collection.
7. **Errors quote the argument** ("If: condition 2 ('Name') must be a bool, not a string.") and are reported when the
   selector is parsed in the generic form and when it's built in the non-generic form.
8. **No argument cap:** one function is one depth level whatever its argument count, so `SelectorLimits.MaxLength`
   bounds a long `If`.
9. **Versioning:** additive under 032 (new function names).
**Considered:**
- **Literal matches only for `Switch`:** simpler type checks, but narrower than `If(X == Y, …)`, which it is sugar for.
- **Rejecting a piped `If`:** avoids confusing `Status|If(…)` with `Status|Switch(…)`, but breaks the 016 rule; a
  non-`bool` piped value is rejected anyway.
- **A required else:** the result could never be null by accident, but SQL allows the short form and the mapper
  already rejects a nullable value into a non-nullable column (010.9).
- **`cond => value` pairs:** easier to read, but a new token for one function.
**Consequence:** provider probe on SQLite, SQL Server and PostgreSQL: `CASE` in select, where, order by and group by,
with mixed value types, no else, and parameterized matches, all agree with memory. SQL Server groups by a `CASE` with
parameters without error. SQLite can't order by a `decimal` result, as with any decimal (QueryShaper's
`UnsortableTypes`), and PostgreSQL orders nulls last unless `OrderNulls` says otherwise (073).

### 081: Cursor (keyset) pagination (2026-12-03)
**Status:** accepted; implemented (2026-12-03).
**Context:** paging by index and size (`Skip`/`Take`) reads and discards every earlier row on a deep page, and repeats
or skips rows when the data changes between calls. The roadmap's "Before 1.0" item listed the open points; they were
settled on 2026-12-03.
**Decision:**
1. **Separate methods, not an option:** the paging mode is the endpoint's choice. `IQueryShaper.ApplyForCursor<T>` and
   `<TIn, TOut>` (default interface members, like `DescribeFields`) build the query; `ApplyCursorPaged` (core, sync)
   and `ApplyCursorPagedAsync` (EF add-on) read it. They return a `CursorPage<T>`: `Items`, `NextCursor` (null at the
   end), `HasMore` and `PageSize`, and no total count. One query reads `size + 1` rows.
2. **The request:** `page.after` (`PageRequest.After`, an `init` property, not written to JSON when null). With a cursor
   endpoint, an `index` other than 1 is a 400 at `page.index`, and `size` is checked as for paging by number. An endpoint
   that pages by number, grouped requests included, rejects a non-empty `after` at `page.after`. An empty `after` is
   the first page in both.
3. **The cursor is opaque text:** base64url of JSON with the last row's order values and a fingerprint of the order
   (each field and direction, and the nulls position). A cursor with another fingerprint is a 400 at `page.after`
   ("made for a different order"), as is text that isn't a cursor or values that don't read as their field's type.
   **Filters and search may change between calls.**
4. **Not signed:** the values are read as their field's type and sent as query parameters, so editing a cursor only
   moves where the page starts. It's readable, though: it holds the default order's and the primary key's values even
   when the member filter hides them. Documented; a protected cursor can be an option later.
5. **The order ends in a unique key:** the request's order, then the default order, then a `uniqueKey`, each field
   once. The EF add-on always passes the primary key (`PrimaryKeyOrder`), so its order is always unique. The core can't
   see a key, so without a `uniqueKey` it requires a default order, whose last field the server declares unique;
   without either it's an `InvalidOperationException`. The source's own order is replaced.
6. **Nulls are supported, not rejected:** the agreed first step was to reject a field that can be null, but a string's
   type can't say whether its column allows null, so that would have rejected every string order. Instead a cursor
   always places nulls itself: where `OrderNulls` says, or last when it's unset. With the nulls position known, the
   "is null" key that 073 adds is one more key of the keyset, and a row with a null value compares equal on the value
   key, so the condition stays correct. The cost: a field that can be null is ordered by an expression, which a plain
   index doesn't serve.
7. **The next page's condition,** for keys `k1 … kn` and the cursor's values `c1 … cn`:
   `k1 > c1 OR (k1 = c1 AND k2 > c2) OR …`, each `>` flipped to `<` for a descending key, plus a redundant `k1 >= c1`
   when the first key is a value, so an index can be used (EF doesn't translate row-value comparisons). Strings compare
   with `string.Compare`, enums by their number, `Guid` and `char` with `CompareTo`, `bool` keys by logic; the
   cursor's values are parameters, `bool` constants aside (two query shapes at most). `byte[]` can't be compared: an
   order on one is a 400 at its field, and a configured one an `InvalidOperationException`.
8. **Order values come out next to the row:** the query projects each row as `CursorRow<T>` (`Item`, `Keys`), with the
   registered map inlined, so the order fields needn't be in the DTO. It takes the map's lambda from the `IMapper`'s
   `Select`; a mapper that projects another way is a `NotSupportedException`.
9. **Computed keys are allowed** (`Reviews|Average()`, conditions, `If`), documented as not served by an index.
10. **Later:** a previous page (`before`), an optional total count, grouped requests by cursor.
**Considered:**
- **An option on `ApplyPaged`:** a server-wide switch, while the mode belongs to each endpoint.
- **Rejecting nullable keys first** (the agreed first step): see 6.
- **Signing the cursor:** tampering gains nothing a filter can't do; it would need a key and ASP.NET Data Protection,
  which the core doesn't depend on.
- **Reading the keys in a second query:** two round trips, and the rows could change between them.
**Consequence:** additive; package validation passes. 99 tests in `CursorPaginationTests` (walking every page for 34
orders and four page sizes on SQLite and three in memory, nulls first and last, mapped rows, filters changing between
pages, the primary key in the SQL, parameters, every 400) and 29 per provider in `CursorPaginationProviderTests`
(every scalar and date/time column, nullable ones included, both directions and both null positions, walked one row
per page and compared with the database's own order on SQLite, SQL Server and PostgreSQL).

### 082: Namespaces follow scenarios, not folders (2026-12-03)
**Status:** accepted; implemented (2026-12-03).
**Context:** QueryShaper's namespaces had grown with its folders (`Filtering`, `Ordering`, `Pagination`,
`Aggregating`, `Describing`, `Exceptions`, three `Configuration.*`), so one endpoint in the Shapely Shop demo needed six
`using`s. The Framework Design Guidelines group types by the scenario they're used in, keep the main scenario in the
root and advanced types in a sub-namespace, and advise against namespaces by kind of type (`Exceptions`,
`Extensions`). The packages are in preview (032), so this is the cheapest time to break.
**Decision:**
1. **QueryShaper's root, `Steverzag.QueryShaper`, holds what a client request uses:** `IQueryShaper`,
   `IQueryShaperFactory`, the requests, the filter tree (`FilterNode`, `FilterCondition`, `FilterValue`, …), orders,
   pages (`PaginatedList`, `CursorPage`, `CursorQuery`, `CursorRow`, `GroupedPage`, `GroupedQuery`, `GroupColumn`),
   descriptions, every exception, `QueryShaperOptions`, `SearchText`, and the `IQueryShaper` paging extensions. An
   endpoint usually needs only this `using`.
2. **`Steverzag.QueryShaper.Linq` holds the trusted layer (041.6):** `FilteringExtensions`, `OrderingExtensions`,
   `PaginationExtensions`, `QueryableExtensions` (grouping, having, select) and their result types `GroupByKeys`,
   `SelectResult`, `SelectValue`. These skip the member filter and the caps, so they stay out of the root: an endpoint
   that imports the root isn't offered them by IntelliSense. Named after what they are, extensions on `IQueryable`, as
   `System.Linq`; the docs say they're the unguarded layer.
3. **`Steverzag.QueryShaper.Configuration` holds startup setup,** with `Configuration.Filtering`, `.Mapping` and
   `.Ordering` merged into it: the configuration class and builder, `Mapper`, `IMapper`, `MapDescription`,
   `MappingConfiguration`, the search configuration.
4. **Registration extensions go where callers already look:** `AddQueryShaper` in
   `Microsoft.Extensions.DependencyInjection`; the EF add-on's `Use…` options in `Microsoft.EntityFrameworkCore`, next to
   `UseSqlServer`. Not `System.Linq` for the `IQueryable` extensions: that would put them in every LINQ call.
5. **The EF add-on** splits `EntityFrameworkPaginationExtensions`: the `IQueryShaper` methods (`ApplyPagedAsync`,
   `ApplyCursorPagedAsync`, `ApplyGroupedPagedAsync`) move to `EntityFrameworkQueryShaperExtensions` in the root; the
   class keeps `PaginateAsync` and moves to `Linq`. The member filters stay in `Steverzag.QueryShaper.EntityFrameworkCore`.
   Supersedes 006's "add-on extension methods share the core's namespaces (e.g. `Pagination`)": they still share the
   core's namespaces, the new ones.
6. **PropertySelectors** already splits by scenario (root: selectors and member rules; `Metadata`: tools for UIs;
   `Registration`: adding functions). Three fixes:
   - `Extensions` (one public class, `PropertySelectorExtensions`) merges into the root.
   - `MetaData` is spelled `Metadata`, as in `System.Reflection.Metadata`.
   - `ArgumentScope`, `PipedForm` and `FunctionCategory` move from `Registration` to the root. They describe a
     function, and `FunctionDescriptor`, `IFunctionSignatures` and `FunctionPropertySelector` (all in the root or
     `Metadata`) expose them, so reading the catalog needed `Registration`. `Registration` keeps `SelectorRegistry`,
     `SelectorTokenAttribute` and `FunctionOptions`.
7. **Folders don't have to match namespaces.** Folders stay as they are, for the code's organization.
**Considered:**
- **Everything in QueryShaper's root:** fewest `using`s, but the unguarded extensions would sit next to `IQueryShaper`.
- **`Steverzag.QueryShaper.Trusted` for the extensions:** states the risk, but no other .NET library names a namespace
  that way.
- **Moving PropertySelectors' function-authoring types (`FunctionSignature`, `ArgumentConstraint`, …) into
  `Registration`:** the catalog exposes them too, so reading it would need `Registration`; the root is the shared
  vocabulary.
- **Renaming `SelectorsMetaDataTree` to `SelectorsMetadataTree`:** same casing fix, but a type rename; left for its own
  decision.
**Consequence:** breaking in all three packages, source and binary (a namespace move can't be forwarded), listed
under **Breaking** in each changelog; package validation needs CP0001 suppressions until the baselines move. No
behaviour changes.

### 083: Request variables, and one report request for custom reports (2026-12-03)
**Status:** accepted; amended 2026-12-04 (aggregates as subqueries). Implemented, unreleased: the PropertySelectors hook (5), `let` on `QueryRequest`, and the table request (6, 7, 8); not yet: variables in maps, server variables.
**Context:** a report often needs a value from outside the row, the way an Excel sheet keeps a total in one cell and
a column computes each row's percent of it. Today the total can only be repeated inside each row's selector (`Sum`
over a navigation in the same scope), which computes it once per row, and a literal can't be named at all. Two report
use cases came out of the discussion: **prebuilt reports**, where the server fixes the columns (the mapped DTO,
`Apply<TIn, TOut>`) and the user only enters values; and **custom reports**, where a report-builder UI lets the user
choose the columns. The second is where QueryShaper shows its value. `ApplyGrouped` already serves custom reports for
groups (`Columns` + `Rows`); there was no checked per-row counterpart (`ApplySelect` with selectors is the trusted,
unguarded layer).
**Decision:**
1. **Variables are named selectors on the request** (`let`), usable wherever a request takes a selector: filters,
   order, columns, aggregates, and the server's map.
   ```json
   "let": {
     "total":  "Sum(Quantity)",
     "budget": "2500",
     "grand":  { "selector": "Sum(Quantity)", "over": "all" }
   }
   ```
   A value is a literal (`2500`) or an aggregate over the source's rows (`Sum(Quantity)`). The engine tells them apart
   from the selector: a literal is sent as a query parameter; an aggregate is read in a query of its own first, then
   sent as a parameter. The client writes both the same way.
2. **Which rows an aggregate covers:** `over: "filtered"` (the default, "share of what I'm looking at") is computed
   after the filters and base search; `over: "all"` ("share of the whole") before them. Both are computed before the
   cursor's `after` and before the page, so a total doesn't change from page to page. Per variable, so one request
   can use both.
3. **Filters can use literals and `all` variables, not `filtered` ones** (a filter that depends on its own result):
   a `QueryRequestException` naming the variable.
4. **One extra query per scope, not per variable:** all `filtered` aggregates are read together, and all `all` ones.
   At most two extra round trips; none with literals only.
5. **Syntax `:name`,** shared with the chain aliases of 031.3 (a name scoped to the chain vs to the request). Built
   on one PropertySelectors hook that resolves a name to an expression the caller supplies; the Phase 6 "virtual
   navigations" (Option B) need the same hook. `@` stays the property escape (030.4).
6. **Two entry points, chosen by the endpoint, named by what they return:** `Apply<TIn, TOut>` returns DTOs (prebuilt
   reports); a report method returns a table (custom reports). No single method that returns either depending on the
   request, since it would have to return `object`.
7. **One report request with optional `GroupBy`:** without it, each column is a per-row selector (`Product`,
   `Quantity / :total * 100`); with it, the columns are keys and aggregates, as `GroupRequest` today. The response is
   always `Columns` (selector, kind, type) + `Rows` (`object?[]`), the `GroupedQuery`/`GroupedPage` shape: the columns
   once, not the selector text in every value as `SelectResult` does. A report builder that toggles "group by" keeps
   one request type and one renderer.
8. **`let` on both requests:** a prebuilt report is a DTO + `let`, a custom report a table + `let`. Same parsing,
   scopes and rules.
**To settle when it's built:**
- Names: `ReportRequest` / `ReportQuery` / `ReportPage` / `ReportColumn` and `ApplyReport`? The `Group*` types and
  `ApplyGrouped` become obsolete, with upgrade notes; `GroupColumnKind` gains a per-row kind (`Value`).
- Rules per mode: without `GroupBy`, `Having` is rejected, and a root aggregate as a column (`Sum(Quantity)`) is
  rejected with a hint to use `let` (`Reviews|Count()` is per row and fine); with `GroupBy`, the "one value per group"
  check stays.
- Guard rails for per-row columns: the member filter on each column, a column limit, possibly a cost cap.
- Paging: by number first; the table by cursor later.
- The DTO path: a map that uses `:total` when the request doesn't send it: a 400, or a default the server sets.
- Literal types: a JSON number is converted at the point of use, as filter values are, or declared.
- Server variables (current user, tenant): the same mechanism in their own namespace, never overridden by the client.
- Empty sets: `Sum` over no rows, and a division by it.
- Later: variables built from variables (needs dependency order and cycle checks); a percent within each group per
  row (window functions, which EF doesn't translate).
**Considered:**
- **Repeating the total inside each row's selector:** works only when the total has the row's scope, and it's
  computed per row (a correlated subquery, or one that repeats every filter).
- **`SUM(...) OVER ()`:** one query, but EF Core 9 doesn't translate window functions.
- **Separate "declared" and "computed" variables:** the client needn't know; a variable is a selector.
- **A request-wide `over`:** one request may want both readings.
- **A separate per-row request returning the same shape:** two request types for one report-builder UI.
- **Client selectors through `ApplySelect`:** skips the member filter and the caps (041.6).
**Consequence:** breaking for grouped requests when built (renames, with obsoletions first). Closes Section 6's
"Client-chosen projection" for columns; navigations (`$expand`) aren't part of it.
**Implementation note (2026-12-04), 083.5, the PropertySelectors hook:** built, unreleased. Three choices were made
before building it:
- **The caller passes the names to the parse:** an immutable `SelectorNames`, given as `names.Parse<T>(text)` or
  `filter.Parse<T>(text, names)`, rather than an ambient `using` scope, so each call shows which names it allows.
  Internally it rides the same thread-static scope as the member filter, so arguments and operands see the names.
- **A name stands for a value or for something built on the row:** `AddValue` (a query parameter), `Add(name,
  expression)` (anything not tied to the row, such as a subquery) and `Add<TRow, TValue>(name, row => …)`. The last is
  what the virtual navigations (roadmap Phase 6, Option B) need; a per-row name used where the row is another type
  is rejected when parsed.
- **A reference is written like a property:** it starts a chain anywhere one can start, and can be piped onward
  (`:total|Round(2)`), but can't follow `|`.
Found while building it: `:` is now allowed only where a reference can start (start of the text, or after `(`, `,`,
`|` or an operator, followed by a letter or `_`), so `First():a` stays reserved for the chain aliases of 031.3, and
`:x` after a pipe gets its own error. Four selectors that were "reserved" now parse (`:a|Age`, `Age|Least(:a|Age)`,
`Greatest(Age, Least(Age, :b))`, `Name|Concat("a", :x)`): additive under 032.3. The non-generic form keeps a
reference as text, so a request DTO can carry it; only the generic form resolves it. A nullable name lifts what's
piped after it (076). Not done: completions don't offer names. Tests: 49 in `SelectorNamesTests`, 4 on SQLite in
`SelectorNamesSqliteTests` (a value is a parameter, a share column, a per-row name, a subquery).
**Amendment and implementation note (2026-12-04), `let` on `QueryRequest`:** built, unreleased.
- **Amends 1 and 4: an aggregate is a subquery, not a query read first.** `Apply`, `ApplyForPaging` and
  `ApplyForCursor` return a query that hasn't run, and the EF add-on reads it asynchronously afterwards, so reading
  the aggregates first needed either a synchronous database call or a new build → read → run API. Instead each
  aggregate is written into the main query as a subquery over the same rows (the source's expression with the search
  and filters, or the source alone for `all`) that doesn't depend on the row. Plans checked on the three providers:
  SQLite `SCALAR SUBQUERY`, PostgreSQL `InitPlan`, SQL Server one execution of the aggregate's scan, so each is
  computed once, not per row, and before the page and the cursor. One round trip instead of up to three; the cost is
  the filters repeated in the SQL text. Literals are still parameters.
- **Settled:** literal types are the literal's own (as written inline; `50` is `int`), not converted at the point of
  use, since a name has one type when parsed. Any row-free selector is computed on the server and sent as a parameter.
  Guard rails: `MaxVariables` (10), the member filter and the selector limits on each variable, errors at
  `let.<name>`. Empty sets follow 014 (`Sum` and `Count` 0, the others null); a division by a zero total follows the
  database (null on SQLite, an error on SQL Server and PostgreSQL), documented with an `If` guard. A cursor's
  fingerprint includes the variables. Selectors are parsed on `IEnumerable<T>` (not `IGrouping`), so there's no key to
  hide; EF translates the `Enumerable` calls once the source's own expression is inlined (a constant holding the
  `IQueryable` didn't translate).
- **Deferred:** variables in the server's map (maps are built at startup and `Map<TIn, TOut>` never sees the request;
  with the report request or a server-declared variable with a type and default), `let` on grouped requests (with the
  report request, which replaces them), server variables, and variables built from variables.
- Tests: 29 in `RequestVariableTests` on SQLite (literal types, parameters, `all` in filters, the filtered-variable
  rejection, filtered vs all in an order, the subquery, the page and the cursor, errors, JSON), 7 requests per provider
  in `RequestVariableProviderTests` (database rows = in-memory rows on SQLite, SQL Server and PostgreSQL).
**Implementation note (2026-12-04), 083.6–8, the table request:** built, unreleased. Settled with the owner before
building:
- **Names: `Table*`, not `Report*`** (they name what is returned): `TableRequest`, `TableOrder`, `TableQuery`,
  `TablePage`, `TableColumn`, `TableColumnKind` (`Value`, `Key`, `Aggregate`); `IQueryShaper.ApplyTable` (a default
  interface member, with an optional `fallbackOrder`), `ApplyTablePaged`, and the EF add-on's `ApplyTablePagedAsync`
  (the primary key as the fallback order). Renamed `QueryTable`, `Table` and `TableAsync` by 086 before release.
- **One `columns` list in both modes:** per-row selectors without `groupBy`, read on a group's rows with it (what
  `aggregates` was). Column numbers are the keys first, then `columns`.
- **Order by column number only,** in both modes, so one renderer sorts by a header click. Without `groupBy` the
  default order, then `fallbackOrder`, breaks ties; with nothing to order by, `InvalidOperationException`, as
  `ApplyForPaging`. To sort by something the table doesn't show, the client adds it as a column.
- **Caps: `MaxAggregates` caps `columns` in both modes** (no new option); `MaxGroupKeys` the keys. Per-row pages use
  `DefaultPageSize` / `MaxPageSize`, grouped ones the group page sizes.
- **Rules per mode** as proposed: without `groupBy`, `having` is a 400 at `having`, and a root aggregate as a column
  (`Sum(Quantity)`, recognised by parsing on `IEnumerable<T>` when parsing on `T` fails) is a 400 with a hint to use
  `let`; a collection or an object as a column is rejected like a key. With `groupBy`, the grouped rules unchanged.
- **`let` in both modes:** in `filters` as in `QueryRequest`; in `columns`, `groupBy` and `having` every variable,
  since the filtered rows are known by then.
- **Paging by number only;** by cursor later.
- **Obsolete, not removed:** `GroupRequest`, `GroupOrder`, `GroupedQuery`, `GroupedPage`, `GroupColumn`,
  `GroupColumnKind`, `ApplyGrouped`, `ApplyGroupedPaged`, `ApplyGroupedPagedAsync`. `ApplyGrouped` now runs on the
  shared plan, with its messages unchanged. Upgrade notes in the QueryShaper CHANGELOG and `query-shaper.md`.
Additive; package validation passes against `0.7.0-preview`. Tests: 37 in `TableRequestTests` on SQLite (both modes,
`let` in columns and `having`, order and tie-breakers, paging, serialization, every error path, caps, the member
filter, the EF fallback, in memory), 6 requests per provider in `TableRequestProviderTests` (database = in-memory on
SQLite, SQL Server and PostgreSQL). Still open from "To settle": the DTO path (`:total` in a map), server variables.

### 084: Values from neighbor rows, `Previous(n)` and `Next(n)`, computed after reading (2026-12-03)
**Status:** accepted; not implemented; the split (2) and the check in 5 are superseded by 088.
**Context:** some report columns compare a row with the rows around it, which only exist once the result is read and
ordered. Example: four rows, Q1 to Q4, with total sales and the percent change from the previous quarter (`-` for Q1,
then `+5.3%`, `-2.1%`, `+6.4%`). In SQL that's a window function (`LAG`/`LEAD`), which EF Core 9 doesn't translate
(as in 083).
**Decision:**
1. **Two functions only:** `Previous(n = 1)` and `Next(n = 1)`, piped onto a value: `Sum(Amount)|Previous()`; the
   same quarter last year is `Sum(Amount)|Previous(4)`. Everything else is built from them with the existing grammar:
   percent change is `(Sum(Amount) - Sum(Amount)|Previous()) / Sum(Amount)|Previous() * 100`. Running totals, moving
   averages and rank are the app's work, not the library's.
2. **The split:** an expression that contains `Previous`/`Next` runs in memory after the rows are read. Its database
   parts (`Sum(Amount)`) are fetched as hidden values, each distinct part once however often it appears. The
   in-memory expression is built by PropertySelectors with the name-resolution hook of 083 (`Sum(Amount)` resolves to
   the row's value, `Sum(Amount)|Previous(n)` to the value n rows before) and compiled for LINQ to Objects.
3. **Nulls:** a row with no neighbor at that offset (the first n or the last n rows of the whole result) gives
   `null`. Null propagates as in 076, and **a division by zero gives `null`**, not an error.
4. **Order:** neighbors only mean something in a defined order, so the request's order, or the default one, is
   required when such a value is present.
5. **Not in filters, order or `Having`:** those run in the database, before the values exist. Rejected when the
   request is built (a `QueryRequestException` at the part).
6. **Paging reads around the page:** with the largest offsets `p` (previous) and `q` (next), a page by number reads
   `Skip(start - p)`, `Take(size + p + q)`, computes, and drops the extra rows. When the table pages by cursor (083,
   later), `Next` fits its read-ahead (`size + 1`); `Previous` needs a reverse read.
7. **Table results only (083's report request):** a column such as the percent change in 1; its type is known when
   the request is built, so `Columns` stays typed. **Not in DTO maps for now:** a map member would need its hidden
   values projected next to the item (as `CursorRow<T>` carries the order keys, 081.8), a writable member to set
   after reading, and the `IQueryable` methods (`Apply<TIn, TOut>`, `Map`) to throw when one is present. A map member
   that uses `Previous`/`Next` is rejected. Can be added later without changing requests.
8. **Only the report readers compute them:** the paged report readers (sync in the core, async in the EF add-on)
   apply the step after reading. The report query's raw rows (an `IQueryable`) can't carry in-memory work: with such
   a column present, reading them directly throws a `NotSupportedException` that names the readers, rather than leave
   the values empty.
**To settle when it's built:**
- Grouped results without an order: the default order of a grouped request (by the keys?).
- `Previous` with a cursor (reverse read), once the table pages by cursor.
- Where a DTO map member using `Previous`/`Next` is rejected: at registration (startup) or on first use.
**Considered:**
- **A function per calculation** (`PercentChange`, `RunningTotal`, `MovingAverage`, `Rank`): each is arithmetic over
  neighbors or app work; two primitives cover them.
- **Only a suffix runs in memory:** arithmetic mixes database values with neighbors, so the whole expression that
  contains a neighbor runs in memory.
- **SQL window functions:** one query and no paging rule, but EF doesn't translate them; the EF add-on could push
  these into SQL later without changing requests.
- **An error on division by zero:** the first row already gives `null`; a report reads better with a gap than a 400.
- **DTO maps too** (agreed first, then dropped on 2026-12-04): prebuilt reports could use the same comparisons, but
  the projection, writable members and throwing `IQueryable` methods cost more than the first cut is worth; see 7.
**Consequence:** additive. Builds on 083's name-resolution hook and report request.

### 085: Ordering base search results by relevance (2026-12-04)
**Status:** accepted; not implemented.
**Context:** base search is a filter: an OR of "contains" across the configured lookups, so every match counts the
same, and "Pen" as a product's name ranks no higher than "pen" somewhere in its description. A search box is expected
to put the best match first.
**Decision:**
1. **A score per row:** for each lookup, its weight times the quality of the match, summed. Match quality, for the
   search `pen`: exact (`Pen`) 4, starts with (`Pencil`) 3, a word starts with (`Blue pen`) 2, contains (`Happens`)
   1, no match 0. Built as one `CASE` per lookup, with the same case and accent folding as the filter (050, 067), so
   it's portable (`CASE` translates on SQLite, SQL Server and PostgreSQL, 080) and needs no database setup. It's
   computed only on the rows the search already matched.
2. **Weights are server configuration,** per lookup, default 1:
   `ConfigureSearch<Product>([("Sku", 20), ("Name", 10), ("Description", 1)])` (exact form open). Not sent by the
   client.
3. **Explicit only:** the client asks for it in the order, with a reserved field (`"field": "Relevance()"`, name open:
   it must not clash with a property). A search without it keeps today's order. No implicit "relevance when searching
   and no order", not even as an option.
4. **Ordering by relevance without a search text** is a 400 at the order field: there's nothing to rank by.
5. **The member filter applies to the score:** a lookup the filter hides doesn't count, or the ranking would leak what
   a hidden field contains. The score uses the visible lookups, as the filter does (`VisibleSearch`).
6. **Ties** fall back to the default order, then the unique key (081.5).
7. **Cursor paging:** the score depends on the search text, so when the order includes relevance, the cursor's
   fingerprint includes the search text, and a cursor made under another search is a 400 at `page.after`. (081.3 lets
   the search change between calls otherwise.)
8. **A search written as an expression** (`Configure<T>((x, s) => …)`) has no lookups to grade: its author may
   supply a score expression next to it; without one, ordering by relevance is a 400 that says the type has no
   relevance. **The score is any number type** (our `CASE` gives an `int`, PostgreSQL's `ts_rank` a `float`),
   ordered descending.
9. **Provider full-text goes through 8, with no provider code in the library.** An app writes the match and the
   score with its provider's functions, and `Relevance()` orders by it, so the request is the same whether the score
   is ours or the database's:
   ```csharp
   b.ConfigureSearch<Product>(
       (x, s) => x.SearchVector.Matches(EF.Functions.WebSearchToTsQuery("english", s)),
       score: (x, s) => x.SearchVector.Rank(EF.Functions.WebSearchToTsQuery("english", s)));
   ```
   What each provider offers from LINQ (EF Core 9):

   | | PostgreSQL (Npgsql) | SQL Server | SQLite |
   |---|---|---|---|
   | Match | `Matches(…TsQuery(…))` | `EF.Functions.Contains` / `FreeText` | not translated (FTS5 `MATCH`) |
   | Rank | `Rank()` / `RankCoverDensity()` | not translated: `CONTAINSTABLE`/`FREETEXTTABLE` are table functions; needs an app-defined function mapped with `HasDbFunction`, read in a correlated subquery (to probe) | not translated (`bm25()`) |
   | Setup | `tsvector` column (generated) and a GIN index; optional | full-text catalog and index per table; required | an FTS5 virtual table kept in sync by triggers |

   - **Docs, not packages:** a tested PostgreSQL recipe, a SQL Server recipe once probed, and SQLite stated as not
     supported. A built-in PostgreSQL strategy would need an Npgsql dependency, which the EF add-on doesn't take;
     by 006's logic it would be its own package, considered only if apps ask for it.
   - **Full-text changes what matches, not just the order:** whole words with stemming (`pen` finds "pens", not
     "Pencil" or "Happens" unless the query asks for a prefix). On PostgreSQL that also gives word-by-word search
     (see "Out of scope"). The recipes say so.
   - **The app owns its expression:** an expression search skips the member filter and the case and accent options
     (as today). A `tsvector` that covers a hidden field leaks it through the ranking; the recipes say so.
   - **Testing:** PostgreSQL runs on the `postgres:17` container already in use. The `mssql/server:2022-latest` image
     has no full-text search (it needs `mssql-server-fts`), so the SQL Server recipe needs a custom image before it's
     promised.
**Out of scope:**
- **Word-by-word search** (`red pen` finding "Pen, red", more matching words ranking higher). It changes what the
  filter matches (every word or any word), a bigger decision than ranking; its own roadmap item. The search stays
  one phrase.
- **Built-in provider full-text strategies:** see 9; apps reach full-text through an expression search with a score.
**Considered:**
- **A full-text strategy per provider in the library:** a provider dependency (Npgsql) or a package per provider,
  for what an app can write in two expressions; and SQL Server's ranking and SQLite's FTS5 aren't reachable from
  LINQ anyway.
- **Implicit relevance when a search is present and no order is given,** alone or as a `QueryShaperOptions` switch:
  what users expect from a search box, but it changes today's default order, and the same request would order
  differently on different servers.
- **Weights from the request:** clients could rank by fields the server doesn't mean to favour; weights are the
  server's design of its search (config over request fields).
**Consequence:** additive.

### 086: Method names say what they return; completion is `Complete` (2026-12-04)
**Status:** accepted (owner review, 2026-12-04); implemented 2026-12-04, unreleased: every name in the mapping,
with `[Obsolete]` forwarders for the old ones, `IQueryShaperPipeline`, docs and upgrade notes in all three CHANGELOGs.
**Context:** QueryShaper exposes about 30 methods named `Apply…` across three layers, and the name says neither what
comes back nor whether the request is checked:
- **The same names mean checked and unchecked.** `shaper.ApplyFilters(source, filters)` runs the member filter and the
  caps; `source.ApplyFilters(...)` in `Steverzag.QueryShaper.Linq` skips them. Decision 082 keeps the second out of the
  root namespace, but one `using` puts it next to the first, and on a client endpoint that's a hole in the guard rails.
- **The result is hidden.** `Apply` returns a query that hasn't run, `ApplyPaged` a list with counts that has,
  `ApplyTable` columns and a query, `ApplyTablePaged` a page; each paged one gets an `Async` twin in the EF add-on, and
  entity/DTO overloads double them.
- **Plumbing sits on the endpoint's interface.** `ApplyForPaging`, `ApplyForCursor`, `ResolvePage` and
  `ResolveGroupPage` exist so the paging extensions and the EF add-on can finish a request; endpoint authors see them
  in IntelliSense next to the methods they should call.
- **`Next` doesn't say "completion".** `filter.Next<T>(prefix)` (057) and `shaper.Next<T>(prefix)` (075) list what a
  UI can offer after a typed prefix. Read cold, `Next` suggests paging or an enumerator, and decision 084 is about to
  add `Previous(n)` / `Next(n)` as selector functions for neighbor rows: two unrelated `Next`s in one library.
**Decision:**
1. **Endpoint methods are named by what they give back.** `Query` (and `QueryTable`) build a checked query that
   hasn't run, which the caller can compose further; the nouns run it and return the result: `Page`, `CursorPage`,
   `Table`, each with an `Async` form in the EF add-on. Chosen over a `Read…` verb (`ReadPageAsync`) because the nouns
   read as what the endpoint returns (`await shaper.PageAsync(…)`). A method named like the type it returns
   (`CursorPage<T> CursorPage<T>(…)`) compiles in its own class (checked); `Table` returns a `TablePage`, and its docs
   say it reads one page.
2. **The building blocks on `IQueryShaper` lose `Apply`:** `Search`, `Filter`, `Order`, next to the existing `Map`.
   They stay checked.
3. **The trusted layer (`Steverzag.QueryShaper.Linq`) uses LINQ's verbs:** `Where`, `WhereSearch`, `OrderBy`,
   `GroupBy`, `Having`, `SelectValues`, and `Map<TIn, TOut>(mapper)`. They're overloads next to `System.Linq`'s, told
   apart by their arguments (filter trees and selectors, not lambdas), and no name is shared with a checked method on
   `IQueryShaper` (`Search`, `Filter`, `Order`). `Paginate` / `PaginateAsync` keep their names. The namespace (082)
   and the docs mark the layer as trusted; an endpoint that passes a client's input to it skips the checks. (Accepted
   first with an `Unchecked` prefix, `UncheckedWhere` and so on; the owner dropped the prefix on 2026-12-04, before
   release, so it never shipped.)
4. **The plumbing moves to its own interface,** `IQueryShaperPipeline` in a new `Steverzag.QueryShaper.Extensibility`
   namespace, implemented by the default shaper. The noun extensions and the EF add-on use it; a custom shaper or a
   decorator can implement it to support them. It's out of the endpoint's IntelliSense.
5. **Completion is `Complete`:** `filter.Complete<T>(prefix)` and `shaper.Complete<T>(prefix)`, with the `Type root`
   overloads. It matches the word UIs use (autocomplete) and the internal `SelectorCompletion`; `Suggest` was set
   aside, as it also fits relevance (085) and search. The result type keeps its name, `SelectorContinuations`: it lists
   the continuations of a prefix, and a type can't be renamed through `[Obsolete]` without a duplicate.
6. **Migration follows 032:** each old name stays as an `[Obsolete]` forwarder to the new one, with a message naming
   it, and **all of them are removed before 1.0**, in the same release as the `Group*` API (083), so a consumer that
   kept up with the warnings has nothing left to change at 1.0. The upgrade notes list every pair. On `IQueryShaper`,
   each new member is a default interface member that calls the old abstract one, so custom implementations keep
   compiling; at removal the new ones become the abstract members. **Not yet released, renamed directly with no
   forwarder (done 2026-12-04):** `ApplyTable` → `QueryTable`, `ApplyTablePaged` → `Table`, `ApplyTablePagedAsync` →
   `TableAsync`.
**Name mapping:**

*Endpoint side (checked), `IQueryShaper` and its extensions:*

| Today | New | Returns | Runs the query |
|---|---|---|---|
| `Apply<T>(source, QueryRequest)` | `Query<T>` | `IQueryable<T>` | no |
| `Apply<TIn, TOut>(source, QueryRequest)` | `Query<TIn, TOut>` | `IQueryable<TOut>` | no |
| `ApplyPaged<T>` / `<TIn, TOut>` | `Page<T>` / `<TIn, TOut>` | `PaginatedList<…>` | yes |
| `ApplyPagedAsync<T>` / `<TIn, TOut>` (EF) | `PageAsync<T>` / `<TIn, TOut>` | `Task<PaginatedList<…>>` | yes |
| `ApplyCursorPaged<T>` / `<TIn, TOut>` | `CursorPage<T>` / `<TIn, TOut>` | `CursorPage<…>` | yes |
| `ApplyCursorPagedAsync<T>` / `<TIn, TOut>` (EF) | `CursorPageAsync<T>` / `<TIn, TOut>` | `Task<CursorPage<…>>` | yes |
| `ApplyTable<T>` (unreleased) | `QueryTable<T>` | `TableQuery` | no |
| `ApplyTablePaged<T>` (unreleased) | `Table<T>` | `TablePage` | yes |
| `ApplyTablePagedAsync<T>` (EF, unreleased) | `TableAsync<T>` | `Task<TablePage>` | yes |
| `ApplyGrouped`, `ApplyGroupedPaged`, `ApplyGroupedPagedAsync` | already obsolete for the table methods (083) | | |
| `ApplySearch<T>` | `Search<T>` | `IQueryable<T>` | no |
| `ApplyFilters<T>` | `Filter<T>` | `IQueryable<T>` | no |
| `ApplyOrder<T>` | `Order<T>` | `IQueryable<T>` | no |
| `Map<TIn, TOut>` | unchanged | `IQueryable<TOut>` | no |
| `DescribeFields`, `DescribeColumns` | unchanged | | |
| `Next<T>(prefix)`, `Next(Type, prefix)` | `Complete<T>(prefix)`, `Complete(Type, prefix)` | `SelectorContinuations` | |

*Plumbing, moved to `IQueryShaperPipeline` (`Steverzag.QueryShaper.Extensibility`):*

| Today, on `IQueryShaper` | New, on `IQueryShaperPipeline` |
|---|---|
| `ApplyForPaging<T>(source, request, fallbackOrder)` | `ForPaging<T>(…)` |
| `ApplyForCursor<T>` / `<TIn, TOut>` | `ForCursor<T>` / `<TIn, TOut>` |
| `ResolvePage(page)` | `ResolvePage(page)` |
| `ResolveGroupPage(page)` | `ResolveGroupPage(page)` |

*Trusted side (`Steverzag.QueryShaper.Linq`, no checks):*

| Today | New |
|---|---|
| `ApplyLogicsFilter(nodes)` | `Where(nodes)` |
| `ApplyBaseFilter(search, configuration)` and the two `(lookups, search, …)` overloads | `WhereSearch(…)`, same parameters |
| `ApplyFilters(lookups, search, nodes, caseSensitive)` | `WhereSearch(lookups, search, caseSensitive).Where(nodes)`; the combined form is dropped |
| `ApplyOrder(selector, direction)`, `ApplyOrder(orders)` | `OrderBy(selector, direction)`, `OrderBy(orders)` |
| `ApplyGrouping(keys)` | `GroupBy(keys)` |
| `ApplyHaving(nodes)` | `Having(nodes)` |
| `ApplySelect(selectors)` on rows or groups | `SelectValues(selectors)` |
| `ApplySelect<TIn, TOut>(mapper)` | `Map<TIn, TOut>(mapper)` |
| `Paginate`, `PaginateAsync` | unchanged |

*PropertySelectors:*

| Today | New |
|---|---|
| `MemberFilter.Next<T>(prefix)`, `Next(Type, prefix)` | `MemberFilter.Complete<T>(prefix)`, `Complete(Type, prefix)` |

**Considered:**
- **Keep `Apply` and document the layers:** no migration, but it leaves the checked/unchecked name clash, which is a
  security property, not a style one.
- **A `Read…` verb for the methods that run** (`ReadPageAsync`, `ReadTableAsync`): says outright that the query runs,
  but reads as an action rather than what the endpoint returns. The owner chose nouns.
- **An `Unchecked` prefix for the trusted layer** (`UncheckedWhere`, `UncheckedOrderBy`): makes a trusted call on a
  client endpoint stand out in review, and was implemented first; the owner dropped it (2026-12-04), and the namespace and the
  docs carry the warning instead.
- **`InternalsVisibleTo` the EF add-on instead of a pipeline interface:** hides the plumbing completely, but a custom
  `IQueryShaper` or a decorator could no longer use the paging extensions.
- **Rename `SelectorContinuations` to `SelectorCompletions`:** consistent, but a type rename means a second public type
  during the transition, for little gain.
- **Removing the forwarders two minors after they ship:** sooner, but it would land at an arbitrary release; one
  removal release before 1.0, with the `Group*` API, is one migration step for consumers.
- **One method that returns a page or a table depending on the request:** rejected by 083.6 (it would return `object`).
**Consequence:** breaking at removal, obsoletions first (032); every consumer moves once. Best shipped in the same
release as the `GroupRequest` → `TableRequest` move, so clients migrate once. Docs, READMEs, samples, XML `<example>`s
and the Shapely Shop upgrade notes change with it. Leaves `Next` free for 084.

### 087: `Validate` in the root namespace; no table modes (2026-12-04)
**Status:** accepted (owner, 2026-12-04); implemented 2026-12-04, unreleased.
**Context:** the Shapely Shop demo's move to `0.8.0-preview` (roadmap, "Against `0.8.0-preview`") found two gaps left by
083 and 086:
- **N10.** A `GroupRequest` required `groupBy`; a `TableRequest` without it is a per-row table (083.6). An endpoint that
  serves only grouped reports had to copy the old check, and lost the `MaxGroupKeys` wording.
- **N12.** Checking a saved view when it's stored, without running it, took `Query` / `QueryTable` plus
  `QueryShaperPipeline.For(shaper).ResolvePage(…)` for the page, so an endpoint imported
  `Steverzag.QueryShaper.Extensibility`, which 086 made for the paging plumbing, not for endpoints.

**Decision:**
1. **No table modes.** An endpoint that takes only grouped (or only per-row) tables checks `request.GroupBy.Count`
   itself before the call, one `if` that throws a `QueryRequestException` at `groupBy`; the docs show it in the
   `GroupRequest` → `TableRequest` upgrade notes. It isn't a guard rail: a per-row table on a report endpoint still
   goes through the member filter, the column caps and the page size, so the library has nothing to protect.
2. **`shaper.Validate(source, request)` and `shaper.Validate(source, tableRequest)`,** extensions in the root
   namespace: the checks `Page` / `Table` would make, page included, with the same `QueryRequestException`s at the
   same paths, and nothing read from the source. They check the request only: whether the server can order the rows
   (a default order, or the EF add-on's primary key) isn't part of it, so the registered shaper skips that check (a
   hand-written one may still report it). `Validate` checks against the number-paged forms, so `page.after` is
   rejected as `Page` rejects it.

**Considered:**
- **`TableMode` (`Any`, `Grouped`, `Rows`) per call,** on new `QueryTable` / `Table` / `TableAsync` overloads.
  Implemented first, then dropped by the owner the same day: an interface member and three overloads, kept until 1.0,
  for what one `if` does, and it covers only one kind of endpoint constraint. Extra configuration makes the product
  harder to use. If endpoints need several constraints of this kind (no `let`, fewer keys, no `having`), design them
  together as per-endpoint limits.
- **An app-wide option** (`QueryShaperOptions.RequireGroupBy`): every table endpoint in the app would follow it, and
  it's still configuration for a one-line check.
- **A page check only** (`shaper.CheckPage(request)`): smallest, but an endpoint would still call `Query` /
  `QueryTable` for the rest, and the two would have to stay in step with what `Page` / `Table` check.
- **Checking the page in `Query` / `QueryTable`:** no new API, but a behavior change for callers that pass a request
  whose page they ignore.
- **Putting `ResolvePage` back on the root namespace:** undoes 086's split of endpoint methods and plumbing.

**Consequence:** additive in QueryShaper only (a patch under 032, or with the next minor); the EF add-on is unchanged.
The demo can drop its `Extensibility` import, and keeps its own `groupBy` check. N11 (error paths move from
`aggregates[i]` to `columns[i]`) needed no decision: it's added to the `GroupRequest` → `TableRequest` upgrade notes
in the 0.8.0 CHANGELOG entry and `query-shaper.md`.

### 088: Function sets in PropertySelectors; in-memory functions in QueryShaper (2026-12-04)
**Status:** accepted (owner, 2026-12-04); PropertySelectors part (1–5) built 2026-12-04, unreleased (implementation
note below); QueryShaper part (6–11) built 2026-12-04, unreleased (second note). Supersedes 084.2 (the split) and
084.5's check; the rest of 084 stands.
**Context:** 084 put `Previous(n)` / `Next(n)` and the database/in-memory split in PropertySelectors, through 083's
name-resolution hook. Both only mean something once rows are read, which PropertySelectors never does. Registering them
through the public `SelectorRegistry.Register(token, signatures, options)` (068) instead would make them global: the
registry is one static dictionary, so they'd show in every app's `FunctionCatalog` and completions, parse in filters,
and take the names `Previous` / `Next` for the whole process. Other libraries built on PropertySelectors may want their
own kinds of functions kept apart in the same way.
**Decision:**
1. **Function sets (PropertySelectors).** `SelectorRegistry.Set<TKey>()` returns the `FunctionSet` for a key, created
   on first use and the same instance afterwards. The key is a type the owning library defines (QueryShaper's is
   `IInMemoryFunctionSelector`), so two libraries can't pick the same key by accident. A set registers as the main
   registry does: `set.Register(token, signatures, options)`, `set.Register(token, genericType, nonGenericType)`,
   `set.RegisterAssembly(assembly)`. PropertySelectors only stores and looks up a set; it knows nothing of what a set
   means.
2. **The key is also the marker on a type.** `set.RegisterAssembly(assembly)` takes only the selector types that
   implement the set's key, and the main `SelectorRegistry.RegisterAssembly` skips a type that implements the key of a
   set, so a type lands in one place whichever scan runs first.
3. **A set is used only where a caller turns it on,** by passing the `FunctionSet` objects:
   `filter.Parse<T>(text, names, sets)`, in both the generic and the non-generic form. `FunctionCatalog`, `Complete`
   and the default parse are unchanged and never see a set. A function from a set that isn't on is an unknown function,
   with a hint that it exists in a set not available here (the set isn't named, so a client doesn't learn library
   internals).
4. **Names:** a name in a set can't also be in the main registry (an error when registering, either order). Two sets
   may share a name; turning both on in one call is an error that names the function.
5. **Completion with sets:** `filter.CompleteWith<T>(prefix, sets)`, a new method, not an overload of `Complete`. The
   prefix parses with the sets on, and the suggestions are every function valid at that point, from the main registry
   and the sets. Each `FunctionMatch` carries its set in a new `FunctionSet? Set` (`null` for the main registry), so
   PropertySelectors reports which set without knowing what it means. An endpoint that sends suggestions as JSON maps
   it to what its clients need (`inMemory = match.Set == SelectorRegistry.Set<IInMemoryFunctionSelector>()`), and
   doesn't send the set or its key type (3).
6. **In-memory functions (QueryShaper).** An in-memory function runs after the rows are read. QueryShaper owns the
   set (`IInMemoryFunctionSelector`) and its entry point in its configuration, `AddInMemoryFunction(…)`: a function
   written as selector types implements `IInMemoryFunctionSelector`; one from a table of signatures is given to the
   entry point. The entry point wraps each signature's `Bind`, so the built expression is a marker call around the
   function's arguments, and registers it with `HandlesNull = true`, so null propagation doesn't wrap the call and move
   a database part outside the marker (checked by reading the code, not yet by a test: `NullPropagation.Guard` wraps
   only when `HandlesNull` is false; `GuardAll` copies the marker into both branches, which the split handles by
   replacing every copy; pin both with tests first). The marker keeps what it needs to rebuild the call in memory: for
   a per-row function, the original `Bind` applied to stand-ins for its arguments, so the function's own expression is
   the in-memory body; for `Previous` / `Next`, the offset and the direction, resolved by the reader.
7. **The split (QueryShaper):** after the column is built, a visitor finds the markers. Their arguments are database
   parts, read as hidden values (each distinct part once); everything from the markers up is compiled for LINQ to
   Objects and runs after reading. A plain function after an in-memory step (`Sum(Amount)|Previous()|Round(2)`) runs in
   memory too.
8. **Two kinds:** per-row in-memory functions (only the row's own values, such as an app's `DateToString(format, x)`)
   are open to app developers through the entry point. Across-row ones need the row window and the read-around paging
   (084.6), so they stay closed: QueryShaper's `Previous(n)` and `Next(n)` only.
9. **Where they're allowed:** QueryShaper turns the in-memory set on for report table columns only. Filters, order and
   `Having` parse without it, so an in-memory function there is an unknown function at its position (084.5, by
   construction).
10. **`CompleteWithInMemory`** on `IQueryShaper`: everything valid at that point, plain and in-memory, with the prefix
    parsed with the in-memory set on; each suggestion says whether it runs in memory. `Complete` is unchanged.
11. **084's open points, settled (owner, 2026-12-04):**
    - **Grouped default order:** a grouped table with an in-memory function and no order is ordered by its group keys,
      in the order `groupBy` lists them. Requiring an explicit order (a 400) was set aside: "previous quarter" over
      `[Year, Quarter]` should work without one.
    - **`Previous` with a cursor:** not supported for now; `Previous(n)` on a cursor-paged table is a 400 at the
      column, while `Next(n)` reads ahead. A reverse read (a second query for the `p` rows before the cursor) comes
      when tables page by cursor.
    - **A DTO map member using an in-memory function** is rejected when the map is registered (at startup), where its
      selectors are already parsed (053), not on first use.
**Considered:**
- **Functions carried in `SelectorNames`** (`names.AddFunction(…)`): per-parse, but every call has to pass the
  functions themselves, and nothing groups them by owner.
- **One registry with a flag** (`FunctionOptions.InMemory`): one set of names, but PropertySelectors would know a
  concept only QueryShaper's readers act on, and other libraries couldn't add their own kinds.
- **Registry instances** instead of the static registry: the largest change; everything assumes one registry.
- **Overloads with the key** (`Register<TKey>(…)`, `RegisterAssembly<TKey>(…)`): a twin for every registration method,
  and the key repeated as a bare type argument wherever the set is registered or turned on.
- **A set field in `FunctionOptions` / `SelectorTokenAttribute`** (`Set = typeof(…)`): where a function lands depends on
  one property; a type that implements the key but forgets the property lands in the main registry silently.
- **Turning sets on through `SelectorNames`** or a new parse-context type: mixes names with functions, or adds a third
  thing to pass beside `MemberFilter` and `SelectorNames`.
- **Returning only the in-memory functions from completion,** merged with `Complete` by the endpoint: breaks once the
  prefix holds an in-memory step. In `Sum(Amount)|Previous()|`, `Complete` can't parse the prefix, and the in-memory
  list lacks `Round`, so the union misses the plain functions that are valid there.
- **A flag on the suggestion** (`InMemory`) instead of the set: PropertySelectors can't know "in memory", so it would
  be `FromSet` (which set?) or a QueryShaper type wrapping `FunctionMatch`, more types for the same information.
- **Other names:** "Deferred" (the working name; LINQ's "deferred execution" means something else), `AfterRead` /
  `PostRead` (exact, awkward as an adjective), `ClientSide` (suggests the HTTP client), `Result` (vague).
**Consequence:** additive in both. PropertySelectors gains `FunctionSet`, `SelectorRegistry.Set<TKey>()`, the
`Parse` overload with sets and `CompleteWith` (a minor under 032); QueryShaper gains the in-memory set,
`AddInMemoryFunction`, `Previous` / `Next` and `CompleteWithInMemory`. 084.2's use of the name-resolution hook goes;
hidden values are read by QueryShaper as extra projected values.
**Implementation note (2026-12-04), PropertySelectors (088.1–5):** built, unreleased.
- **As decided:** `FunctionSet` with both `Register` forms and `RegisterAssembly`; `SelectorRegistry.Set<TKey>()`;
  `MemberFilter.Parse<T>(text, names, params sets)`; `CompleteWith<T>(prefix, params sets)` and
  `CompleteWith(Type, prefix, params sets)`, mirroring `Complete`; `FunctionMatch.Set`. A set is on for the call
  only (a thread-local scope, as names are), and a set's function resolves wherever the parse reads a function,
  in the generic chain and in an argument parsed in the non-generic form. `FunctionCatalog`, `Complete` and the other
  parses turn sets off, also when called inside a set's scope.
- **"Whichever scan runs first" (2):** the main scan can only skip a key it knows, so a marked type registered in the
  main registry before `Set<TKey>()` first runs moves to the set when the set is created. Once a set exists, the main
  `Register` with a type it marks throws `ArgumentException`. The key must be an interface (an `ArgumentException`
  otherwise), since a selector type can only implement one.
- **Names (4):** `Replace` doesn't apply in a set. Names that differ only by case are rejected across the main
  registry and the set being registered into (the main registry checks every set); two sets aren't compared, since
  they may share names anyway.
- **Null handling:** the build used to look a piped function's `HandlesNull` up by name, which outside the parse
  call can't see a set. It's now read from the registration when parsing and kept on the selector.
- **Not added:** a non-generic `MemberFilter.Parse(Type, …)` with sets; there's no non-generic `Parse` without sets
  either. Tests: 24 in `FunctionSetTests`. Package validation passes against `0.7.0-preview`.

**Implementation note (2026-12-04), QueryShaper (088.6–11):** built, unreleased; needs the PropertySelectors minor.
- **As decided:** the set keyed by `Extensibility.IInMemoryFunctionSelector`; `AddInMemoryFunction(name, signatures,
  options)` and `AddInMemoryFunctions(assembly)` on the configuration builder; `Previous(n)` / `Next(n)` with `n` an
  integer literal from 1; table columns only; `CompleteWithInMemory<T>` and the `Type` form as default interface
  members; a DTO map member using one fails when the map is registered (the map parses without sets).
- **Deviation, `HandlesNull` (6):** each wrapped function keeps its own value instead of a forced `true` (owner's
  choice); `Previous` / `Next` set `true` themselves, so a null value reaches them and a null neighbor is `null`.
- **The split (7):** every column of a table with an in-memory column goes through it. Each maximal subtree without a
  marker is projected once (deduplicated by its text) and the rest compiles into one function over the window.
  Division by zero gives `null` in the in-memory part of the grammar's arithmetic, not inside an app function's own
  body. A marker inside an aggregate's argument, or inside any lambda, is a 400 at the column.
- **Reading (8–9):** `TableQuery.ForPage(page)` returns a `TablePageQuery` (`Count`, `Rows`, `ToPage(rows, total)`;
  working names): `Table` and `TableAsync` read the page with the rows around it through it, for every table.
  `TableQuery.Rows` throws `NotSupportedException` when a column is computed. `QueryShaperOptions.MaxNeighborOffset`
  (12; also in `QueryLimits`) caps a column's reach, nested offsets added; above it is a 400 at the column.
- **Order (11):** ordering by a computed column is a 400 at `order[i].column`. Grouped tables already add the
  sortable keys as the default order; a table that reads neighbors with no order at all (every key unsortable) is a
  400 at `order`. The cursor 400 has nothing to attach to: tables don't page by cursor yet.
- Tests: 23 in `InMemoryFunctionTests` (LINQ to objects and SQLite), two requests added to
  `TableRequestProviderTests`. Package validation passes for both packages.

### 089: Named sources and unions chosen by the request (2026-12-04)
**Status:** accepted; implemented 2026-12-05 (named sources and unions notes below). Provider probe (10) passed 2026-12-04 (probe note below). Names accepted
2026-12-04: `source`, `union`, `UnionRow`, `MaxUnionColumns`, `MaxUnionBranches`.
**Context:** a report-builder UI should let a user compose a report with no data source fixed per report: today
"leads in the last six months", tomorrow a three-row table with the count of Leads, Tours and Contracts. The second
needs a union. QueryShaper already shapes any `IQueryable<T>`, so the server can build the union
(`db.Leads.Select(…).Concat(db.Tours.Select(…))`), but then every new report is a code change, which defeats the
report builder (083's custom reports). The rule from the roadmap stays: the server decides which tables exist and
their row restrictions; the request decides what to do with them. Joins stay open (roadmap, Phase 6): they change
the row shape and a to-many join multiplies rows; unions go first.
**Decision:**
1. **Named sources, registered by the server.** Each allowed table is registered once under a name, built per request
   with its row restrictions (tenant, soft delete):
   ```csharp
   sources.Add("Leads",     sp => db.Leads.Where(l => l.TenantId == tenant));
   sources.Add("Tours",     sp => db.Tours.Where(…));
   sources.Add("Contracts", sp => db.Contracts.Where(…));
   ```
   A request never names anything else. A table request can name one source (`"source": "Leads"`) instead of the
   endpoint passing one, so a single-source report needs no server code either.
2. **A union in the request.** Each branch names a source and fills the union's columns with selectors on that
   source; the union is the row set the rest of the table request (filters, `let`, `groupBy`, columns, order, page)
   runs on, unchanged:
   ```json
   {
     "union": [
       { "source": "Leads",     "columns": { "Kind": "\"Leads\"",     "At": "CreatedAt", "Rep": "RepId" },
         "filters": [{ "field": "Status", "condition": "Equals", "value": "Won" }] },
       { "source": "Tours",     "columns": { "Kind": "\"Tours\"",     "At": "Date",      "Rep": "RepId" } },
       { "source": "Contracts", "columns": { "Kind": "\"Contracts\"", "At": "SignedAt",  "Rep": "RepId" } }
     ],
     "filters": [{ "field": "At", "condition": "GreaterThanOrEqual", "value": "2026-06-01" }],
     "groupBy": ["Kind"],
     "columns": ["Count()"]
   }
   ```
   Read: won leads, all tours and all contracts since June, counted by kind; three rows, `Kind` and the count. With
   `groupBy` the keys are already columns (083), so `columns` lists only the aggregates. A branch's `filters` (12)
   use the source's own fields; the request's `filters` use the union's aliases. Every branch fills the same column
   names; a missing or extra name is a 400 at the branch.
3. **`Concat`, not `Union`:** branches are appended. Removing duplicates would merge identical rows and miscount, and
   reports rarely want it.
4. **One fixed row type with typed slots, no runtime types.** EF needs one CLR type on both sides of a set operation,
   and the columns are known only per request. Like `GroupByKeys`, a fixed class (`UnionRow`) holds numbered slots,
   but typed, since the rest of the pipeline filters, orders, aggregates and pipes functions on them, and those choose
   their behavior by type (an `object` slot, as in `GroupByKeys`, would lose that, and likely not translate inside a
   set operation). All slots are nullable, so a branch can leave a column `null`. A branch's projection sets the
   same slots in every branch; slots no branch uses never reach the SQL. No `Reflection.Emit`, which keeps trimming
   and AOT (the Phase 6 source generator) open.
5. **Slot types:** `string`, `long` (every integer type widens to it), `decimal`, `double` (`float` widens to it),
   `bool`, `DateTime`, `DateTimeOffset`, `DateOnly`, `TimeOnly`, `TimeSpan`, `Guid`. A column's type is settled
   across branches: the same family widens (`int` and `long` → `long`; `T` and `T?` → `T?`), an integer with a
   `decimal` widens to `decimal`, anything else is a 400 naming the branch and column. Enums go by name in a `string`
   slot (11).
6. **Aliases:** the client writes its column names (`At`), never slot names (`D0`). The names resolve to slots before
   parsing, in filters, `let`, `groupBy`, columns and order (close to how `let` variables resolve), and every error
   and description uses the client's name.
7. **One real limit.** The number of slots per type equals the largest allowed value of
   `QueryShaperOptions.MaxUnionColumns`, so the configured cap is the only one a client can hit; the option can be
   lowered, not raised past the class (as `MaxGroupKeys` against `GroupByKeys.MaxKeys`). Unused slots cost nothing
   in SQL, only the size of one hidden class. `MaxUnionBranches` caps the branches. Both go in `QueryLimits`.
8. **Each branch is checked as its source:** its selectors parse against the source's type, under the member filter
   for that type (a hidden member stays hidden inside a union), with the usual caps and 400s at
   `union[i].columns.Name`.
9. **Description:** the source catalog is describable (each source's name and fields, as `DescribeFields` does), so
   a builder UI can offer the sources; a union describes its columns by alias and settled type.
10. **Probe before the API:** on SQLite, SQL Server and PostgreSQL, a `Concat` of three sources projected into one
    slot class, with a constant column, integers widened to `long`, slots left `null` in some branches, then filter,
    group, count, order and page on top; also check that a wide class doesn't affect EF's query compilation or
    caching. If EF can't translate constants or nullable slots inside set operations, this decision is revisited.
11. **Settled with the owner (2026-12-04):**
    - **Enums by name:** an enum column goes in a `string` slot, readable in reports and compared by member name as
      conditions do (079). It orders alphabetically, not as declared.
    - **Numbers:** an integer with a `decimal` widens to `decimal`; a `decimal` with a `double` (or `float`) is a 400
      naming the branch and column, since precision would be lost silently.
    - **Sources are app-wide configuration:** registered on the configuration builder, each with a factory run per
      request (which gets the `DbContext` and the tenant), so there's one catalog to describe (9).
    - **Tables only:** `union` is on the table request, not on `QueryRequest`; a union has no DTO to map to. Grids
      can come later if needed.
12. **Settled with the owner (2026-12-04), second round:**
    - **Filters per branch:** a branch takes its own `filters` (same format, caps and checks as the request's,
      against that branch's source), applied before the rows are appended: "won leads and all tours" can't be a
      union-wide filter, since the other branches have `null` in that column. The request's `filters` still apply to
      the union.
    - **A stable order without a primary key:** after the request's order, hidden tiebreakers are appended: the
      branch index, then the branch's source key, found as for a single source (081.5: the primary key the EF add-on
      reads through `PrimaryKeyOrder`, otherwise the source's default order, whose last field is unique). They live in
      **reserved members of `UnionRow`** apart from the 20 slots per type (a branch index and key slots by type;
      their number, which bounds a composite key's parts, is settled at implementation), so they count toward no cap
      and a request using every slot of a type still has room for its key. A branch's key fills its own key slots and
      leaves the others `null`; the branch index already separates branches, so that doesn't matter. A per-row union
      pages like any table; grouped union tables keep the group keys (088.11). Cursor paging on a union is a 400 at
      first.
    - **Base search per branch:** the search text applies inside each branch with that source's own search
      configuration (lookups, member filter, case and accent options), before the rows are appended; no union-level
      search configuration. A source with no search configuration is a 400 naming the branch. Ordering by relevance
      (085) on a union comes later.
    - **Caps:** 20 slots per type, so `MaxUnionColumns` is 20 by default and at most; `MaxUnionBranches` is 10. Both
      can be lowered.
    - **`Previous` / `Next`:** the same rules as any table; the probe already runs one on a union.
13. **Implementation leans** (written 2026-12-04 so a later session can start; not owner-reviewed, confirm while
    building):
    - **Request shape:** `source` and `union` are both optional on `TableRequest` and mutually exclusive (both is a
      400 at `union`). With neither, the endpoint passes the source as today (`TableAsync(source, request)`); with
      either, it calls an overload without a source that resolves it from the catalog (`TableAsync(request)`) on a
      shaper bound to a context (14). Superseded by 14: a request naming a source at an endpoint that passes its own
      is a 400, not an `ArgumentException`.
    - **Unknown names:** a source not in the catalog is a 400 at `source` or `union[i].source` that lists nothing
      (the catalog is described separately, 9, under the member filter), so a client can't probe for table names.
    - **Registration:** on `QueryShaperConfigurationBuilder` (11); a duplicate name (case-insensitive) throws at
      startup. The factory takes the context the shaper is bound to, not an `IServiceProvider` (14).
    - **A source with no key and no default order:** the union can't be ordered stably; a per-row union naming it is
      a 400 at `union[i].source`, while a grouped union is fine (the group keys order it).
    - **Where the code goes:** the slot class next to `GroupByKeys` (`Aggregating/`), hidden from IntelliSense the
      same way; the test-only `SlotRow` in the probe stays as the provider tests' fixture, or moves to `UnionRow` once
      it exists.
14. **The per-request context (settled with the owner, 2026-12-05):** `IQueryShaper` is a singleton and a source
    needs the request's scoped `DbContext` and tenant, so the endpoint binds the shaper to them per request:
    ```csharp
    builder.AddSource<AppDb>("Leads", db => db.Leads.Where(l => l.TenantId == db.TenantId));
    app.MapPost("/reports", (IQueryShaper shaper, AppDb db, TableRequest req, CancellationToken ct)
        => shaper.WithContext(db).TableAsync(req, ct));
    ```
    - **Name:** `WithContext`, accepted 2026-12-05: `With…` as for a derived copy (`WithMemberFilter`); `For` read
      like an entity type (`For<AppDb>`) and is already `ProviderMemberFilters.For(db)`'s provider lookup.
    - **Generic, in core:** `WithContext<TContext>(TContext context)` takes any object, so it needs no EF add-on seam into
      the internal shaper, and an app whose tenant isn't on the `DbContext` passes its own
      (`record ReportContext(AppDb Db, Guid Tenant)`). Sources register as `AddSource<TContext>(name, factory)`.
    - **A cheap derived shaper,** like `WithMemberFilter`: it composes in either order with a member filter
      (`factory.Create(filter).WithContext(db)`), and lives for the request only, never cached or held by a singleton.
    - **Errors:** a request naming `source` or `union` on an unbound shaper, or at an endpoint that passes its own
      source, is a 400 at that field (the client chose to send it; it must not become a 500). A source registered for
      another context type than the bound one is an `InvalidOperationException` (a server bug); this also rules out a
      union across two contexts, which wouldn't translate.
    - **Describing the catalog (9)** needs no context, so it works on the unbound singleton.
    - **Considered:** passing the request's `IServiceProvider` per call (a service locator in the signature);
      `IHttpContextAccessor` in the shaper (ties core to ASP.NET, hidden ambient state); `IServiceScopeFactory` in the
      shaper (creates a new scope rather than reaching the request's, so the tenant set by middleware is lost and a
      second `DbContext` misses the request's transaction); a scoped shaper (changes a lifetime consumers rely on).
Nothing left for the owner to settle before implementation: literals as parameters inside a set operation were
checked (probe note), and the leans in 13 are confirmed or changed while building.
**Considered:**
- **The server builds each union:** works today, but every report is a code change; no report builder.
- **`object` slots, as in `GroupByKeys`:** loses typed filters, aggregates and functions, and the store type inside
  the set operation.
- **A class emitted at runtime per column set** (as Dynamic LINQ does): flexible, but clashes with trimming and AOT and
  needs a type cache.
- **A cap per type below the column cap:** a second limit a client could hit with an all-text report; one configured
  cap is simpler to explain.
**Consequence:** additive.

**Probe note (2026-12-04, 089.10):** passed on SQLite, SQL Server and PostgreSQL; the slot design stands. 12 tests per
provider in `tests/Steverzag.ProviderTests/UnionProviderTests.cs`, over three unrelated tables (`Lead`, `Tour`,
`Contract`) appended into a test-only `SlotRow` (20 nullable slots for each of the 11 types in 5).
- **What translates:** `Concat` becomes `UNION ALL`; the constant kind column, a `null` slot, `int` → `long` and
  `int` → `decimal` (as a `CAST`), a nullable date next to non-nullable ones, and an enum by name (`ToString()` becomes
  a `CASE` over the members, `ELSE` the number as text) all translate. A table request on top (filters on a date, a
  number and the enum name, `groupBy` on one and two slots, `Count()`, `Sum`, `Max`, arithmetic, order, page,
  `Previous`) gives the same rows as LINQ to objects over the same union.
- **Width is free:** slots no branch sets never appear in the SQL, and EF drops the union's slots the outer query
  doesn't read (a grouped count reads only the kind, the date and the money). A second run of the same request
  shape with another value compiles nothing (counted through EF's `QueryCompilationStarting` diagnostics).
- **Provider limits that carry over, not the union's:** SQLite stores `decimal` as text (the widened `Fee` is
  `CAST(… AS TEXT)`), can't order by it or `Max`/`Min` it (already in `UnsortableTypes` and the SQLite aggregate
  limits); SQL Server reads a widened integer back with the decimal column's scale (`50.00`), the same value.
- **Literals as parameters (checked 2026-12-04):** the request's branch literals will be parameters (079), so the
  probe also builds the union with each literal behind a holder, as `ParameterHolder` does: a `string` kind per
  branch, a `decimal` in one branch, a `bool` and a `DateTime` in every branch (`null` stays a constant). On all
  three providers the values reach the SQL as parameters (no literal in the text), a table request on top
  (group by the kind or the flag, filter on the kind, compare two dates, arithmetic, order, page) matches LINQ to
  objects, and other labels and values reuse the compiled query: a report builder's variations share one plan.
  7 more tests per provider. Base search, order and cursor on a union were settled in 12.
- **Found on the way (general, not the union's):** in LINQ to objects, the string filter conditions (`Equals`,
  `Contains`, `StartsWith`, `EndsWith` and their negations) call the method on the value, so a `null` string throws
  `NullReferenceException`; databases treat it as no match. A union makes `null` strings common, but any nullable
  string column hits it in memory. The probe filters by enum name in the database only. **Fixed 2026-12-05:** the
  condition is now `value != null && value.Method(…)`, and the probe filters by enum name in both. On SQLite, SQL
  Server and PostgreSQL a negated condition matches a `null` string, and memory now does as well. The base search
  guards each lookup the same way (a `null` lookup never matches, in memory as in the database).

**Named sources note (2026-12-05, 089.1, 9, 13, 14):** implemented, unions not yet. 15 tests in
`tests/Steverzag.QueryShaper.Tests/Requests/NamedSourceTests.cs`. How the leans of 13–14 came out:
- **Registration is `AddSource<TContext, T>(name, Func<TContext, IQueryable<T>>)`,** written
  `b.AddSource("Leads", (AppDb db) => db.Leads.Where(…))`: the typed lambda parameter infers both types. 14's
  `AddSource<AppDb>("Leads", db => …)` can't compile, since C# doesn't infer a second type argument once one is given,
  and the source type must be known at startup to describe the catalog without a context (9). **Confirmed by the owner
  2026-12-05.**
- **Entry points:** `IQueryShaper.WithContext<TContext>`, `QueryTable(request, fallbackOrder)` (the fallback is a
  function of the source built for the request, so the EF add-on passes its primary-key lookup), `Table(request)`,
  `Validate(request)`, and the add-on's `TableAsync(request, ct)`. New `IQueryShaper` members are default interface
  members that throw `NotSupportedException`.
- **Errors as 13–14 say:** no `source`, an unknown one (message names only what the client sent), or one sent to an
  unbound shaper is a 400 at `source`; so is a `source` at an endpoint that passes its own. Another context type is an
  `InvalidOperationException` when the source is used; a duplicate name (ignoring case) throws at startup.
- **Description:** `DescribeSources(depth)` (new `SourceDescription`: name and the `QueryDescription` of its type) and
  `DescribeSource(name, from, depth)` for one level deeper by name; an unknown name there is a 400 at `source`.
- **Not done yet:** the per-row union's case of a source with no key and no default order (13) comes with unions; a
  single named source with neither is the existing server error, as with a source the endpoint passes.

**Unions note (2026-12-05, 089.2–8, 12):** implemented. 27 tests in
`tests/Steverzag.QueryShaper.Tests/Requests/UnionTests.cs`; 9 per provider in
`tests/Steverzag.ProviderTests/UnionRequestProviderTests.cs` (the same requests over the database and over lists in
memory). They pass on SQLite, SQL Server and PostgreSQL (all 969 provider tests, 2026-12-05). The
probe's `SlotRow` stays as its own fixture. Its two compilation-counting tests now use a private query cache
(`ProviderFixture.WithPrivateQueryCache`): EF's default cache is shared by every test class on a provider and capped,
and a full cache drops new entries, which most likely made the reuse check fail once on PostgreSQL (not reproduced).
Choices made while building, not reviewed by the owner:
- **Aliases resolve by rewriting the text before parsing (6).** A name that starts a chain (at the start, or after an
  operator, `(`, `,` or `||`) becomes its slot. Names after `.`, `|` or `:`, function names, `true` / `false` /
  `null` and string contents are left alone. Any other name there is a 400 ("'X' isn't a column of the union") at the
  part that uses it, so a client can't reach a slot (`S0`) or a reserved member by its name. Error details map slot
  names back to aliases, and the result's columns carry the client's text. PropertySelectors has no hook for bare
  names (only `:name`), and adding one would have changed that package's API, so the rewrite stays in QueryShaper.
- **`UnionRow`** is public in `Steverzag.QueryShaper.Linq` (next to `GroupByKeys`, hidden from IntelliSense), a class
  rather than a record. Slots are named as in the probe (`S`, `L`, `M`, `F`, `B`, `D`, `O`, `Day`, `Time`, `Dur`, `G` +
  0–19). Reserved: `Branch` and **4 key slots per type** (`KeyL0`…), so a key has at most 4 parts of one type, an
  `InvalidOperationException` past that.
- **The key comes from the primary key first, then the default order** (12): the EF add-on's `TableAsync` passes the
  primary-key lookup, so it reads a branch's key from the source it built; sync `Table` uses the default order.
- **Found while building: a branch must read its row.** If a branch's projection reads nothing from its row (only
  literals or `null`, as in `{ "Kind": "\"Tours\"" }`), EF evaluates the whole `new UnionRow { … }` on the client as
  one parameter, so a `GroupBy` over it can't be translated, and in a set operation the two sides no longer match.
  The probe didn't hit this, since every branch read a date. So every branch also sets its source's key slots in both
  modes; EF drops them from the SQL when nothing reads them. A branch of only literals over a source with no key is a
  400 at `union[i].columns`. `Branch` is set only on a union read row by row.
- **Paths:** `union` (no branches, too many, with `source`, unbound shaper, endpoint with its own source),
  `union[i].source`, `union[i].columns` (missing alias, too many, literals only without a key),
  `union[i].columns.Name` (bad name, wrong type, mismatched types), `union[i].filters[…]`, and `search` for a branch
  whose source has no search.
- **Description (9):** a union's columns are described by the result's `TableColumn`s (alias and settled type); no
  separate describe call for a union yet.
- **Still open:** the null-string bug in LINQ to objects (probe note) affects in-memory unions, whose empty text
  columns are common.

### 090: Relations between named sources; joins in the request later (2026-12-05)
**Status:** accepted (owner, 2026-12-05): relations (B) first, targets registered sources only, one-to-one included;
open points a–f settled the same day (below). Relations implemented and released 2026-12-05 (PropertySelectors
`0.9.0-preview`, QueryShaper `0.10.0-preview`; implementation note below). Joins in the request (A′) recorded as the
next step, not built.
**Context:** the report builder (089) can pick a source and stack sources, but not combine two sources side by side
when the model doesn't relate them. In a CRM, `WebVisit`, `FormSubmission` and `Communication` point at a contact by
id (`ContactId`) but aren't navigations of `Contact`: they belong to other parts of the business. "How many visits
come from contacts created in a period" needs a join. The roadmap (Phase 6, "Joins and unions between database
sources") weighed a server-side `ApplyJoin` (Option A: the row type changes per join, so rows become dynamic) and
virtual navigations (Option B). Unions (089) since showed how a request can compose sources without runtime types.
What stands from the roadmap: the server decides which sources can be combined and on which keys; a request never
names an arbitrary table or chooses join keys.
**Decision:**
1. **Relations are declared by the server, and the target is always a registered source** (089.1), so the related
   side carries its source's row restrictions (tenant, soft delete): a relation can't reach a row its source wouldn't
   return. A relation belongs to its row type (e). Declared once, on the configuration builder:
   ```csharp
   c.AddSource("Contacts",  (CrmDb db) => db.Contacts.Where(x => x.TenantId == tenant.Id));
   c.AddSource("WebVisits", (CrmDb db) => db.WebVisits.Where(x => x.TenantId == tenant.Id));

   // one-to-many: a contact's visits
   c.AddRelationMany("Visits",  to: "WebVisits", (Contact c) => c.Id,         (WebVisit v) => v.ContactId);

   // one-to-one: a visit's contact
   c.AddRelationOne ("Contact", to: "Contacts",  (WebVisit v) => v.ContactId, (Contact c) => c.Id);
   ```
2. **Typed end to end.** Every generic argument is inferred from the typed lambdas; the keys must share an underlying
   type (`int?` with `int` is lifted, b). When the shaper is built, the target source must exist with row type `TTo`,
   and the relation's name can't clash with a member of `TFrom` (or differ from one only by case): each is a startup
   error, never a 400 (e).
3. **A relation reads like a navigation.** For a request bound with `WithContext` (089.14), the related source's
   restricted queryable is built and the relation becomes a correlated subquery:

   | Selector | Built as | Type |
   |---|---|---|
   | `Visits` on a `Contact` | `visits.Where(v => v.ContactId == contact.Id)` | `IQueryable<WebVisit>` |
   | `Visits\|Count()` | that, then `.Count()` | `int` |
   | `Contact` on a `WebVisit` | `contacts.Where(c => c.Id == visit.ContactId).FirstOrDefault()` | `Contact?` |
   | `Contact.CreatedAt` | member access on that, null-propagated (076) | `DateTime?` |

   After the relation everything is ordinary selector work: pipes, aggregates, conditions, `If`. The source's row
   type never changes, so the rest of the pipeline is untouched. Only a bound shaper has relations (d).
4. **Left semantics by nature.** A relation never drops the row it starts from: a contact with no visits has
   `Visits|Count()` = 0, a visit with no contact has `Contact.Email` = `null`. There is no join kind to choose.
5. **The related source's rules apply.** Through a relation, fields are checked against the related source's member
   filter (a field hidden on `WebVisits` stays hidden through `Contacts.Visits`), with the usual caps and 400s at the
   request path.
6. **Description and completion.** A bound shaper's descriptions list a relation as a field with
   `Relation = RelationKind.Many` (a collection of the related row) or `RelationKind.One` (a reference); its
   `Complete` offers relations as members, and after `Visits|` the collection functions (d, f).
7. **A PropertySelectors hook, no EF dependency.** PropertySelectors resolves a member name on a type to an
   expression the caller supplies, through `SelectorMembers` (f), passed to the parse like `SelectorNames` and
   function sets. QueryShaper supplies the relations. The `:name` hook (083.5) doesn't fit: a per-row name works only
   on the root row and can't follow `|`, so `Visits|First()|Contact` would fail (a).
8. **Probe before the API**, on SQLite, SQL Server and PostgreSQL, as 089.10 did:
   - the captured restricted queryable inlined as a correlated subquery in columns, filters, order, `groupBy`,
     `having`, paging and cursor paging;
   - one-to-one: several members of one relation in one request (`Contact.CreatedAt`, `Contact.Email`), one subquery
     each or merged (`OUTER APPLY` / `LEFT JOIN LATERAL`), with timings; if the cost is high, a one-to-one relation
     may later be built as a join;
   - the plans use the key's index (`ContactId`): a seek per row, not a scan;
   - a relation inside a union branch (089) and inside an aggregate's argument (`Sum(Visits|Count())` per group).
9. **Joins in the request (A′): direction recorded, not built.** For reports that need one row per matched pair,
   which a relation can't give:
   - **Rows from the "one" side with their unmatched partners as rows** (a contact once per visit, and once with no
     visit), and flat rows through two hops (contact → visit → campaign). Most flat reports don't need A′: they start
     from the "many" side with a one-to-one relation (`source: WebVisits`, columns `Contact.Email`, `Contact.Source`).
   - **Joins only along declared relations** (1): a request names a relation and an alias, never keys.
   - **The row is a typed pair**, `JoinRow<TLeft, TRight>` (`Left`, `Right`; `Right` is `null` on a left join with no
     match), hidden from IntelliSense like `UnionRow`. Unlike a union, a join has no single-type constraint, so no
     slots: both sides keep their types, and every selector (members, navigations, relations, aggregates) keeps
     working after the join. Closed with `MakeGenericType` over registered row types, not emitted (089.4).
   - **More than two sides nest left-deep:** `JoinRow<JoinRow<Contact, WebVisit>, Campaign>`; each join's relation
     starts from an earlier alias. No fixed-arity overflow classes (as `ValueTuple`'s `TRest`): nesting has no limit,
     and the client never sees the shape. `QueryShaperOptions.MaxJoins` caps the depth, for the database's sake.
   - **Aliases** are rewritten before parsing, as union aliases become slots (089.6): `v.Page` → `Right.Page`, the
     source's own fields → `Left.…`, deeper sides → `Left.Right.…`. Errors and descriptions use the aliases.
   - **Kinds:** `inner` and `left`. No right join (swap the sides) and no full outer join (EF 9 doesn't translate it).
   - **Tables only,** like unions. A union of joins projects each branch's join into `UnionRow`, as any source.
   - Built when a real report hits one of the cases above; its own probe first (projecting whole entities into the
     pair without client evaluation, filter/order/group/page on both sides, two-level nesting, AOT with
     `MakeGenericType` over reference types).

**Open points:**
a. ~~Syntax~~ **Settled (owner, 2026-12-05): member syntax.** A relation is written as a member (`Visits|Count()`,
   `Contact.Email`) and resolves on any type, at any depth, not as a caller-supplied name (`:Visits`, root row only).
   One-to-one reads as a navigation, relations work from a related row and from A′'s aliases, and descriptions list
   them as fields.
b. ~~Nullable keys~~ **Settled (owner, 2026-12-05): lifted at registration.** With `int` on one side and `int?` on the
   other (`Contact.Id` vs `WebVisit.ContactId`, an optional link), registration lifts both keys to the nullable type;
   the caller writes no cast. A `null` key matches nothing. Keys whose underlying types differ are a startup error.
c. ~~Depth cap~~ **Settled (owner, 2026-12-05):** `QueryShaperOptions.MaxRelationDepth` caps the relations one
   selector crosses (`Visits|First()|Contact|Visits` crosses three), each a subquery; in `QueryLimits`, a 400 at the
   field when exceeded. Its default is set from the probe (8).
d. ~~Where relations work~~ **Settled (owner, 2026-12-05): wherever a shaper bound with `WithContext` parses.** A
   relation's target is a source factory that needs the request's `DbContext`, so only a bound shaper has relations:
   table requests (named source, union branches, explicit source), `QueryRequest` filters and order, `let` and
   `having`. An unbound shaper doesn't offer them: using one is a 400 ("'Visits' can't be used here."), and its
   `Complete` and descriptions don't list them, so a plain grid never sees them, with no separate completion API. A
   bound endpoint that shouldn't expose a relation hides it with the per-call member filter, like any member. Later,
   each a clear error until then: DTO maps and base search lookups (both configured once at startup, with no context;
   they'd need a placeholder swapped for the bound queryable per request). Not now: the EF add-on reading the
   `DbContext` from an EF source to bind automatically (implicit, EF-only, can be added later without breaking).
e. ~~Registration shape~~ **Settled (owner, 2026-12-05): keyed by row type, typed lambdas, checked at build.**
   Member syntax (a) resolves a relation mid-chain (`Visits|First()|Contact`), where no source name is known, so a
   relation belongs to its row type ("every `WebVisit` has a `Contact`") and applies to derived types; only the
   target is a named source, which is where the row restrictions come from. Two sources with the same row type share
   its relations; an endpoint hides one with the member filter (d). One method per kind, every generic argument
   inferred from typed lambdas (`TFrom`, `TTo`, `TFromKey`, `TToKey`; two key types so `int` and `int?` both infer,
   lifted per b); this supersedes the `Relate<TFrom, TTo, TKey>` sketch in 1:
   ```csharp
   c.AddRelationMany("Visits",  to: "WebVisits", (Contact c) => c.Id,         (WebVisit v) => v.ContactId);
   c.AddRelationOne ("Contact", to: "Contacts",  (WebVisit v) => v.ContactId, (Contact c) => c.Id);
   ```
   Checked once everything is registered (a relation may name a source registered after it), each a startup error:
   the target source exists and its row type is `TTo`; the name isn't a member of `TFrom` nor differs from one only
   by case, and is declared once per type; the keys share an underlying type. The fluent form
   (`c.Relation<Contact>("Visits").ToMany(…)`) was set aside: two calls and more surface for the same thing.
f. ~~Names~~ **Settled (owner, 2026-12-05):**
   - `AddRelationMany` / `AddRelationOne` on the configuration builder, with the target source as `to:`.
   - `QueryShaperOptions.MaxRelationDepth`, also in `QueryLimits`.
   - Descriptions mark a relation with a `Relation` property of type `RelationKind { Many, One }` (`null` for a
     plain member), so a UI knows whether to offer aggregates or members.
   - The PropertySelectors hook (7) is `SelectorMembers`, shaped like `SelectorNames`:
     `members.Add<Contact, IQueryable<WebVisit>>("Visits", contact => …)`, passed to the parse.
   - A′'s names (`JoinRow`, `MaxJoins`, the request's `join`, `relation`, `as`, `kind`) stay open until A′ is built.

**Probe note (2026-12-05, 090.8):** passed on SQLite, SQL Server and PostgreSQL; the design stands. 29 cases per
provider in `RelationProviderTests` (87 in all), each comparing the database with LINQ to objects over the same
restricted rows. Relations were built as per-row names (`SelectorNames.Add<TRow, TValue>`) over restricted sources
captured in a closure, as a bound shaper will hold them, so PropertySelectors built the aggregates and null handling
on top. The model gained `Visit` (nullable `LeadId`, indexed; a `Bot` flag the restricted source leaves out; a visit
with no lead, one whose lead doesn't exist, one whose lead the `Leads` restriction leaves out).
- **Translates everywhere it was asked to:** many relations in columns (`Count`, `Max`, `Min`, `Sum`, arithmetic over
  two relations, `If`), in filters (including two relations compared), in the order with paging, ordered by a nullable
  value, inside an aggregate per group, in `having`, and as a group key; one-to-one in columns, in filters and as a
  group key; two hops (a tour's lead's visits); a one-to-one value in a union slot, filtered and grouped.
- **The restrictions reach the SQL:** each subquery carries its source's `Where` (`Status <> 2`, `Bot = 0`), with the
  lifted key (`l.Id = v.LeadId`, b) as the correlation.
- **Compiled once:** a different restriction value (the closure's date) reuses the compiled query.
- **One-to-one is one subquery per member:** `Contact.CreatedAt` and `Contact.RepId` in one row give two
  `SELECT … LIMIT 1` / `TOP(1)` subqueries; EF doesn't merge them into `OUTER APPLY` / `LATERAL`. Each is keyed on the
  target's key (here its primary key), so it's a lookup per row and member. Acceptable for report columns; if it
  shows in real use, a one-to-one relation can later be built as a left join (as A′'s pair). The design stays (owner,
  2026-12-05); the join is tracked in the roadmap's Phase 6 "Query optimization", to measure at volume first.
- **Null handling comes for free:** a one-to-one member through a name with no explicit guard was null-safe in memory
  and gave the same SQL as the guarded form: PropertySelectors' null propagation (076) moves the member into the
  subquery (`Select(l => (DateTime?)l.CreatedAt).FirstOrDefault()`). The hook needs no nullability flag.
- **Known provider rules, not relation-specific:** PostgreSQL needs UTC date literals (`DateTime("…Z")`), and null
  placement in an order differs by provider (073, `OrderNulls`); the probe follows both.
- **Probe pitfall, for later probes:** EF can't translate a member of a type built through its constructor
  (`new KeySum(g.Key, …)` then `OrderBy(k => k.Key)`). The first runs failed every grouped case that way, which looked
  like a grouping limit. Order before projecting, or project with member initializers.
- **Not measured:** query plans and timings (the seed is tiny); index use is assumed from the keys (primary key, and
  the index on `LeadId`), not read from plans. Cursor paging is covered only as its parts (filter and order on a
  relation value).

**Amendment (owner, 2026-12-05), f and 7: members ride on the `MemberFilter`.** `SelectorMembers` isn't passed to the
parse as its own argument; it's attached to a filter, `filter.WithMembers(members)`, which returns a new filter. The
filter already decides which members a selector may reach and is passed to every parse, `Complete` and the property
explorer, in PropertySelectors and throughout QueryShaper, so relations reach filters, order, groups, unions,
completion and descriptions with no new overloads or parameters, and hiding a member through a relation (5) sits in
the same class. A filter with members is no longer `IsAll`.
**Amendment (owner, 2026-12-05), 5 and d: a member reaches the filter as a stand-in `PropertyInfo`.** Each member is
seen by filter rules as a read-only property declared on its row type (no attributes, no getter or setter), so
`MemberContext` is unchanged and existing rules apply: `Except(c => c.Property.Name == "Visits")` hides a relation, and
`c.Source` names the relation for a field read through it (`IpAddress` after `Visits`). Lambda rules
(`Hide<Contact>(x => x.Visits)`) can't name one, since it isn't a C# member. Set aside: a nullable `Property` with a
separate member field (breaks every rule), and members outside the filter (no way to hide a field behind one).
**Amendment (owner, 2026-12-05), c: the depth cap lives in PropertySelectors.** A `SelectorMembers` set carries an
optional cap on nested members (`WithMaxDepth`, working name); the parser counts members along a chain, with a
function's arguments nested in the chain they're piped from (`Visits|Sum(Contact|Visits|Count())` is 3 deep), and the
member past the cap is a `SelectorParseException` at its position, which QueryShaper already turns into a 400 at the
field. Siblings don't add up: `Visits|Count() + Tours|Count()` is 1 deep. QueryShaper sets the cap from
`MaxRelationDepth`. Set aside: counting relation subqueries in the built expression after each parse (no position,
and a check at every parse site), and a total count per selector (doesn't match "depth").
**Implementation note (2026-12-05):** built, released in PropertySelectors `0.9.0-preview` and QueryShaper
`0.10.0-preview`. PropertySelectors: `SelectorMembers`, `WithMembers`, `WithMaxDepth` (55 cases in
`SelectorMembersTests`). QueryShaper: `AddRelationMany` / `AddRelationOne` stored with the
sources (`SourceCatalog`); `WithContext` adds them to the bound shaper's filter, each target's queryable read through
a holder constant on first use, so EF inlines it as the probe's closures did; `MaxRelationDepth`,
`FieldDescription.Relation` (22 SQLite tests in `RelationTests`). Choices made while building:
- The target source's context type must accept the bound context, or the relation isn't offered on that shaper: a
  request using it gets the unknown-field 400, and descriptions and completion leave it out (kept by the owner,
  2026-12-05). Unlike a named source of another context, which is an `InvalidOperationException`: relations follow
  their row type into every part of an app, so an endpoint bound to another context shouldn't fail, or offer a field
  it can't serve. Set aside: throwing when a request uses it (a 500 on an offered field), and throwing when binding
  (breaks apps where contexts share row types).
- Name checks (identifier, a property of `TFrom`, a duplicate on `TFrom`) and key types throw when registering; the
  target's existence and row type throw when `IQueryShaper` is first resolved, once every source is in.
- When both keys can be null, the match also requires the target's key to be non-null, so a `null` key matches
  nothing in memory as in SQL (b).
- Found: a filter's field stayed non-generic when the request had no `let`, and was built later without the members;
  a bound shaper with relations now resolves filter fields when it checks them.
**Provider tests (2026-12-05):** the real API passes on SQLite, SQL Server and PostgreSQL, 14 cases per provider in
`RelationRequestProviderTests`, each a table request compared with the same request over LINQ to objects: many and
one-to-one relations in columns, filters, order with paging, `groupBy`, aggregates in `having`, `let`, a union
branch, two hops (a tour's lead's visits), `OrderByDescending(At)|First()|Page` through a relation, and the lifted
key (`Visit.LeadId` is `int?`). The target's restrictions reach the SQL, and a different restriction value (the
bound context's date) reuses the compiled query, so the holder constant inlines as the probe's closures did.
- **`MaxRelationDepth` (c):** each hop is one more correlated subquery on a key, and two hops translated. Default 3
  (owner, 2026-12-05).

### 091: Joins in the request (2026-12-05)
**Status:** accepted (owner, 2026-12-05): the request shape (1), multiplying joins (2) and open points a–h are
settled; the probe passed (probe note below; the pair is a struct). Built 2026-12-06, unreleased (build note below),
descriptions and completion with aliases (c) included, through 092's data source (092 build note). Builds on
090.9, whose direction stands except where a amends it: joins along declared relations, the row as a typed
`JoinRow<TLeft, TRight>` nested left-deep, `inner` and `left` only, tables only, a probe before the API.
**Context:** a relation (090) gives a row's related rows as a member, so it never adds rows: a contact's visits are
an aggregate or a first match, not one row per visit. Reports that need one row per matched pair, or a contact with
no visit as a row of its own, need a join.
**Decision:**
1. **Request shape (owner, 2026-12-05).** A table request takes a `join` list, applied in order:
   ```json
   {
     "source": "Contacts",
     "join": [
       { "relation": "Visits",      "as": "v" },
       { "relation": "v.Campaign",  "as": "c" },
       { "relation": "Submissions", "as": "f", "kind": "left" }
     ],
     "columns": ["Email", "v.Page", "c.Name", "f.FormName"]
   }
   ```
   - Each entry's `relation` starts from the source (`Visits`) or from an earlier alias (`v.Campaign`), so any number
     of sides join, each nesting the row one level: `JoinRow<JoinRow<JoinRow<Contact, WebVisit>, Campaign>,
     FormSubmission>`.
   - The source's own fields stay unprefixed; a joined side's fields are `alias.Field`. Aliases are rewritten to the
     pair's paths before parsing (`Email` → `Left.Left.Left.Email`, `v.Page` → `Left.Left.Right.Page`,
     `f.FormName` → `Right.FormName`), so the client never sees the nesting.
   - An alias is a plain identifier, unique in the request, and can't be a member of the source (case ignored), so
     `v.Page` reads one way only; otherwise a 400 at `join[i].as`.
   - `kind` is `inner` (the default, as SQL's bare `JOIN`) or `left`.
2. **Joins multiply, as in SQL (owner, 2026-12-05).** Two one-to-many joins from the same side are allowed: a contact
   with 5 visits and 3 submissions gives 15 rows. The docs say so, and point to a relation's aggregates
   (`Submissions|Count()`) for counts per row. Rejecting a second one-to-many branch was set aside: it blocks valid
   reports (pairs of visit and submission per contact).

**Open points:**
a. ~~What a join follows~~ **Settled (owner, 2026-12-05): declared relations and the model's collection
   navigations.** `{ "relation": "Orders", "as": "o" }` on `Products` joins along EF's `Product.Orders`, built as
   `SelectMany(p => p.Orders, (p, o) => new JoinRow<Product, Order>(p, o))`, with no registration. A navigation
   carries no source restrictions, only what the provider applies (EF global query filters), as
   `Orders|Sum(Quantity)` does today; an app that needs restrictions declares a relation instead. The member filter
   decides as for any navigation: a hidden navigation is a 400 at `join[i].relation`, and a hidden field on the
   joined side a 400 at the part that uses it, reported by alias (`o.CustomerEmail`). Through a navigation the
   request shaper's rules for the joined type apply; through a relation, the target source's (090.5). Amends 090.9's
   "joins only along declared relations": a client that can already read a navigation's values gains nothing new
   from one row each.
b. ~~One-to-one relations as joins~~ **Settled (owner, 2026-12-05): allowed**, for `AddRelationOne` and reference
   navigations (`Order.Product`). On `WebVisits`, `{ "relation": "Contact", "as": "ct", "kind": "left" }` gives the
   same rows as the relation's members (`Contact.Email`), as one `LEFT JOIN` instead of a subquery per member (the
   cost the 090 probe noted); `inner` keeps only the visits whose contact exists and passes the `Contacts`
   restriction. A path through more sides starts from the "many" side (`Contact`, then `ct.Submissions`). A
   one-to-one relation reads the first match, but a join gives a row per match, so a key that isn't unique multiplies
   rows; the docs say so, since uniqueness can't be checked.
c. ~~Rules per side~~ **Settled (owner, 2026-12-05).**
   - Each side is checked where it came from: the source under its own rules, a relation's side under its target
     source's (090.5), a navigation's side under the shaper's rules for its type (a). The per-call filter applies on
     top of every side. On `Contacts` joined to `Visits` as `v` and `Orders` as `o`: `v.IpAddress` hidden on the
     `WebVisits` source, `o.CustomerEmail` hidden on the shaper and `Phone` hidden per call are each a 400 at the
     column that uses them.
   - Errors use the client's text and positions (`'v.IpAddress'`), never the rewritten paths (`Right.IpAddress`).
   - `MaxRelationDepth` counts relations within a selector from its alias (`v.Contact|Visits|Count()` crosses 2);
     the join itself doesn't count. Joins have their own cap (f).
   - Descriptions and completion offer the aliases as prefixes and each side's fields after them (`v.` then
     `WebVisit`'s fields under the rules above). They need the request's `join` list, so they take it as input (e.g.
     `Complete(request, prefix)`, working name); the exact API is settled in the build.
d. ~~Paging and search~~ **Settled (owner, 2026-12-05).**
   - Row-by-row reads are ordered by the request's order, then by each side's key in join order (`Contact.Id`, then
     `v.Id`): the primary key on EF Core, otherwise the type's default order, as unions do (089.12). On a `left`
     join's unmatched rows a side's key is `null`, placed per `OrderNulls`. A side with no key is a 400 at
     `join[i].relation` for row-by-row reads; grouped requests are ordered by their keys and need none.
   - Cursor paging (`page.after`) on a join is a 400 at first, as on a union; it comes with tables by cursor, and the
     side keys above are what its cursor holds.
   - `search` uses the source's own search configuration only, applied before the join: "contacts matching 'jose',
     with their visits". A joined side is searched with filters (`v.Page` `Contains`). Searching every side with its
     own configuration (a row matches if any side does) was set aside for now: harder to predict and an `OR` across
     tables; it can be added later without breaking.
e. ~~Unions and joins~~ **Settled (owner, 2026-12-05).**
   - A union branch may join: `{ "source": "WebVisits", "join": [{ "relation": "Campaign", "as": "c" }], "columns":
     { "Detail": "c.Name", … } }`. The branch's joined row is projected into `UnionRow`'s slots, as 090.9 expected.
     Aliases are scoped to their branch. The branch's hidden tiebreaker is every side's key (d), in reserved key
     slots; how many it takes is settled in the build.
   - A join after a union (`join` next to `union`) is a 400 at `join`: relations belong to row types (090.e) and
     `UnionRow` has only slots, so a relation would have to be keyed on a slot, a new feature. Joining inside each
     branch and filling a slot (`"Rep": "r.Name"`) covers the case.
f. ~~`MaxJoins`~~ **Settled (owner, 2026-12-05).** `QueryShaperOptions.MaxJoins`, also in `QueryLimits`, counts
   the `join` entries of one source: the request's, or each union branch's on its own (`MaxUnionBranches` already
   caps the branches; no total per request). Default 3, four sides in a row; each join multiplies rows (2), so the
   default stays low and an app raises it. Past the cap is a 400 at the first entry over it (`join[3]`), as the other
   list caps report. `MaxJoins = 0` turns joins off for the app, with no separate switch.
g. ~~The probe's scope~~ **Settled (owner, 2026-12-05).** Before the API, plain LINQ in `JoinProviderTests` on
   SQLite, SQL Server and PostgreSQL, each case compared with LINQ to objects over the same restricted rows, on the
   lab model (`Lead` ← `Visit` with its nullable `LeadId`, and a model navigation):
   1. Whole entities into `JoinRow<TLeft, TRight>` with no client evaluation: a navigation `inner` (`SelectMany`) and
      `left` (`SelectMany` + `DefaultIfEmpty`); a relation over a restricted source, `inner` and `left`.
   2. Filter, order, `groupBy`, aggregates, `having` and paging on both sides, through `Left.…` / `Right.…` and two
      levels deep (`Left.Right.…`).
   3. Unmatched `left` rows: a member of the missing side is `null` in memory (076) as in SQL; in a grouped table,
      what `Count()` gives for a row with no match (the row counts, as `COUNT(*)`; the docs say so).
   4. Tiebreakers (d): the request's order, then each side's key, nullable side keys per `OrderNulls`; pages that
      neither repeat nor skip rows.
   5. One-to-one (b): a `left` join gives the relation's rows, as one `LEFT JOIN` rather than a subquery per member.
   6. Restrictions: the target source's `Where` in the SQL; a different restriction value reuses the compiled query.
   7. A union branch that joins (e): `Concat` of joined projections into `UnionRow` slots, with a key per side.
   8. `JoinRow` closed with `MakeGenericType`, three levels over registered row types, builds and translates;
      trimming and AOT noted as unchecked, as in 089.
h. ~~Names~~ **Settled (owner, 2026-12-06): accepted as proposed.** The request's `join`, `relation`, `as` and
   `kind` (values `inner` / `left`), the pair `JoinRow<TLeft, TRight>` (a struct in `Steverzag.QueryShaper.Linq`,
   hidden from IntelliSense like `UnionRow`), and `QueryShaperOptions.MaxJoins`. The build added the C# types
   `TableJoin` (one entry) and `JoinKind` (`Inner`, `Left`), named after `TableOrder` and `RelationKind`.

**Probe note (2026-12-05, 091.g):** passed on SQLite, SQL Server and PostgreSQL; the design stands, with one change to
the pair (below). 25 cases per provider in `JoinProviderTests` (75 in all), each comparing the database with LINQ to
objects over the same restricted rows. Joins are written as the build would write them: `SelectMany` into the pair
(plus `DefaultIfEmpty` for `left`), then read through selectors as the alias rewrite produces them (`Left.…`,
`Right.…`). The model gained one navigation, `Lead.Contracts` / `Contract.Lead` (leads 2 and 3 have none).
- **The pair is a struct.** With `JoinRow` as a class, PropertySelectors' null guard (076) wraps a nested pair
  (`Left.Right.Page` reads `Left == null ? null : …`), and EF can't translate `new JoinRow { … } == null` in a filter
  or an order ("could not be translated"). A nested pair is always the left side (left-deep), which is never null, so
  a struct removes the guard with no PropertySelectors API; the right side, an entity, keeps its guard, which
  translates. Set aside: a class plus a PropertySelectors marker for types that are never null.
- **Real joins in the SQL:** EF turns each `SelectMany` over a correlated `Where` into an `INNER JOIN` or `LEFT JOIN`
  (no `APPLY` / `LATERAL` on any provider); a relation joins a subquery that carries its source's restriction
  (`WHERE NOT Bot`), a navigation joins the table. Three levels closed with `MakeGenericType` give one statement with
  three joins.
- **Both sides everywhere:** filters (including a column of each side compared, and a relation aggregate on the
  left), order with paging, `groupBy` on either side, aggregates of the right side, `having`, two levels deep
  (`Left.Left.Id`, `Left.Right.Page`).
- **Unmatched `left` rows:** a member of the missing side is `null` in memory as in SQL (the entity's guard, 076). In
  a grouped table `Count()` counts the unmatched row (lead 5: 1), as `COUNT(*)`; counting matches needs a condition
  on the right side (`Count(Right != null)`: 0). The docs say so (091.g.3).
- **Tiebreakers (d):** the request's order, then each side's key with nulls last, gives pages that neither repeat nor
  skip rows.
- **One-to-one (b):** a `left` join gives exactly the relation's rows, as one `LEFT JOIN` (2 `SELECT`s, the second
  being the restricted source) instead of a subquery per member (3 for two members). A reference navigation as a pair
  (`Select` for `left`, `Where(Lead != null)` for `inner`) translates too.
- **Restrictions and compilation:** the target's restriction reaches the SQL, and a different restriction value
  reuses the compiled query.
- **A union branch that joins (e):** `Concat` of a joined branch and a left-joined one into slots, with a key per side
  (`L0`, `L1`), ordered, paged and grouped.
- **Not measured:** query plans and timings (tiny seed); trimming and AOT with `MakeGenericType`, as in 089. The
  whole provider suite still passes with the new navigation (1,203 tests).

**Build note (2026-12-06):** the request's `join` list, `UnionBranch.Join`, `JoinRow`, `MaxJoins` (also in
`QueryLimits`), with 45 tests in `JoinTests` (SQLite) and 15 cases per provider in `JoinRequestProviderTests` (45 in
all), each comparing the database with LINQ to objects. How it's built, and the choices the decision left open:
- **Alias rewriting** is textual, before parsing, as 1 says: a head name that's an alias becomes its side's path
  (`v` → `Left.Right`), any other head name gets the source's path (`Email` → `Left.Left.Email`). Arguments of a
  function that reads a collection's elements (`ArgumentScope.TargetElement`: `Sum`, `Max`, the orderings…) after a
  `|` aren't rewritten, since they belong to the element (`Visits|Max(Stars)`); a head function's arguments are
  (`Sum(v.Seconds)` on a group). Each edit is recorded, so an error is mapped back: the client's text, the position in
  it, and aliases for any path left in the message ("Property 'Nope' was not found on type 'Review'. Position 10 in
  'Price + r.Nope'.").
- **The member filter and the pair.** `JoinRow`'s `Left` / `Right` are always allowed: an app whose filter allows only
  its own model (`Only((type, _) => type.Namespace == …)`) still joins. The per-call filter applies to every side.
  **Amended 2026-12-10 (owner, step 4c):** the pair follows the app's rules like any other type. Exempting it meant
  rebuilding the policy from its member rules, which dropped the function rules (096) and the preset's versions of
  built-ins (097) in a joined table. An app that allows only its own types adds the pair's:
  `|| type.Namespace == typeof(JoinRow<,>).Namespace`. Rejected: a public method that exempts members from every rule
  (loosens a policy), or reaching PropertySelectors' internals (QueryShaper pins only its minor).
- **Relation or navigation.** The name is first checked under the member filter on the side's type (a hidden one is a
  400 at `join[i].relation`), then a declared relation wins over a property of the same name. A navigation is a
  property whose type is a class other than `string` (one) or a collection of one (many); a value or a collection of
  values is a 400. A relation joins `SelectMany` over its target's `Where`; a reference navigation joins `Select`
  (`left`) or `Where(nav != null)` + `Select` (`inner`), as in the probe.
- **Side keys.** The primary key on EF Core, else the type's default order, as unions do (d). For a navigation's side,
  the EF add-on finds the key in the model from a projection of the pair's `Right`; its check that a source's element
  type is its root entity is otherwise unchanged. `Validate` doesn't require the keys, as for the source's own order.
- **In memory**, a join from a side that may be `null` (a `left` join's) is guarded, so LINQ to objects gives no row
  for it where SQL gives none.
- **Ordered sources.** A source whose factory orders its rows still gets the tiebreakers once joined: ordering before
  `SelectMany` doesn't carry into the joined rows.
- **Named sources only.** Joins need `WithContext` and a named source; an endpoint that passes its own query rejects
  `join` (400 at `join`). Its EF overload gets the source's key as a list, which can't give a side's.
- **Descriptions and completion (c)** were built with decision 092, which gives them the data source as input (092
  build note).

### 092: The table request's data source (2026-12-06)
**Status:** accepted (owner, 2026-12-06). Built 2026-12-06, unreleased (build note below). Breaks the JSON of
`source` (0.9) and `union` (0.10).
**Context:** where a table's rows come from had become three flat fields with rules between them (`source` or
`union`, not both; `join` only next to `source`). Completion and descriptions with aliases (091.c) need exactly that
part of a request as input, and nothing else: passing the whole `TableRequest` would bring filters, orders and pages
they never read.
**Decision:**
1. **One wrapper (owner, 2026-12-06).** The request's `dataSource` holds what decides the rows' type: `source`,
   `join` and `union`. `let` stays outside, since a variable is computed over the filtered rows by default
   (`VariableRows.Filtered`) and so depends on the query, not on where the rows come from; `search` stays outside,
   as a criterion like the filters.
   ```json
   { "dataSource": { "source": "Contacts", "join": [{ "relation": "Visits", "as": "v" }] },
     "let": { "total": "Count()" }, "filters": [...], "columns": ["Email", "v.Page"], "order": [...], "page": {...} }
   ```
2. **Names (owner, 2026-12-06).** JSON `dataSource`, C# `TableRequest.DataSource` of type `TableDataSource` (after
   `TableJoin`, `TableOrder`; a bare `DataSource` is too generic for a public type). `from` was set aside: SQL-like,
   but `DescribeFields` already uses `from` for the selector a description starts from. Inside, `source`, `join` and
   `union` keep their names.
3. **Union branches nest it (owner, 2026-12-06).** A branch has its own `dataSource`, next to its `columns` and
   `filters`, so the request and each branch share one shape, one validation path and one completion call
   (`Complete(branch.DataSource, prefix)`):
   ```json
   { "dataSource": { "union": [
       { "dataSource": { "source": "Leads", "join": [{ "relation": "Visits", "as": "v" }] },
         "columns": { "K": "\"visit\"", "N": "v.Id" } },
       { "dataSource": { "source": "Tours" }, "columns": { "K": "\"tour\"", "N": "Fee" } } ] },
     "columns": ["K", "N"] }
   ```
   A union inside a branch is a 400 at `…union[i].dataSource.union`, which keeps nested unions open for later
   without a second type. Flat `source` / `join` on a branch was set aside: two shapes for one concept, and a wrapper
   built by hand for each branch's completion.
4. **A plain break (owner, 2026-12-06).** `TableRequest.Source`, `TableRequest.Union`, `TableRequest.Join`,
   `UnionBranch.Source` and `UnionBranch.Join` move under `DataSource` with no obsolete members and no special 400
   for the old fields: the only consumer is the owner's Shapely Shop. Keeping them obsolete and mapped for a release,
   or as stubs that only give a "moved to `dataSource`" 400, was set aside. The CHANGELOG's upgrade notes show the
   JSON before and after, for clients on 0.9 and 0.10.
5. **Completion and descriptions take it.** `Complete(TableDataSource dataSource, string prefix)` and
   `CompleteWithInMemory(…)` as accepted for 091.c, with the wrapper in place of the request, and
   `DescribeSource(TableDataSource dataSource, string? from = null, int depth = 2)` with `FieldDescription.Join`
   (`JoinKind?`) marking each alias (owner, 2026-12-06): `Root` stays the source's type, `from: "v"` describes a side.

**Build note (2026-12-06):** `TableDataSource` (`source`, `join`, `union`) on `TableRequest.DataSource` and
`UnionBranch.DataSource`, with the old members removed (a `CompatibilitySuppressions.xml` covers the six CP0002 until
the baseline rises), and the completion and description overloads of 5. Tests: the existing request tests moved to
the new JSON, plus 15 in `JoinTests` for completion and descriptions; 1,684 in QueryShaper.Tests and 1,248 provider
tests pass. How it's built:
- **Paths.** `dataSource` (missing, unbound shaper, endpoint with its own query), `dataSource.source`,
  `dataSource.join[i]…`, `dataSource.union[i].columns…`, and a branch's `dataSource.union[i].dataSource.source` /
  `.join[i]` / `.union` (a branch that's a union). Messages say `union[1]`, not the whole path.
- **Completion** rewrites the prefix with the join's aliases and completes it on the joined row, under the joins'
  member filter, then answers in the client's terms: a prefix that starts at a side's path gets its alias back, and at
  the start of a selector (or in an argument read on the row) the members are the source's fields plus each alias,
  with `Argument.ScopeType` the source's type. A name being typed at the start of a selector (`r`, `Na`) is completed
  as an empty one with that `Partial`, so a whole alias isn't read as a path; the operators still come from the whole
  text. Errors are unaliased as for requests.
- **Descriptions** describe the source as `DescribeSource(name)` does and add one field per alias (`JoinField`), the
  side's fields one level down with the alias as prefix; at `depth` 1 they're left out with `HasMore`. A `from` whose
  head is an alias describes the side under that alias; any other `from` is the source's.
- **A grouped table's columns (owner, 2026-12-06): a `grouped` flag.** On the joined row, a head aggregate (`Sum(r.`
  in a grouped column) offers nothing, as `Complete<T>` does on a plain row; without joins a client completes those on
  `IGrouping<GroupByKeys, T>`, which it can't name for a joined row. So both completion overloads take
  `bool grouped = false`: with it the text starts on the group of joined rows, where the source's fields and each
  alias read as collections (`Name` is `IEnumerable<string>`, `r` is `IEnumerable<Review>`), and an aggregate's
  arguments start on its rows (`Average(r.` offers the side's fields). An argument's scope is reported as the source's
  type, or `IGrouping<GroupByKeys, TSource>` on the group. A prefix maps every side's path back to its alias, in one
  pass, so `Sum(r.Stars)|` stays in the client's text. Without joins it completes on the source's group. 2 more tests
  in `JoinTests` (1,686 in all).

### 093: Row sets, blends of data sources, and conversion functions (2026-12-06)
**Status:** accepted (owner, 2026-12-06); not built. Takes up "Joins and unions with in-memory collections"
(ROADMAP, discussed 2026-12-02). Additive in QueryShaper; the casts (7) are a PropertySelectors minor of their own.
Amends 088.9 for row sets and a blend's top layer (5, 9).
**Context:** a report builder needs data the database doesn't hold, such as a sheet of monthly spends a user
uploads, next to a report of monthly sales, joined on the month to get net revenue. EF 9 can't join a query with a
local list of objects (ROADMAP), so a join inside one query is a dead end. In-memory functions (088) now run work
after reading, which opens another way: compute each data source to its final rows, then join the results in
memory, as Looker Studio's blends do. The same mechanism joins data from another `DbContext` or database, which
091's joins can't do, and leaves room for other providers later.
**Decision:**
1. **Two layers in QueryShaper (owner, 2026-12-06).** Not a separate package: a blend is one request (a kind of data
   source in 092's wrapper, its sides data sources, its top layer a table request), so checks, error paths,
   completion, descriptions and limits must cover the whole document; and it needs no dependency (006 holds). First
   **row sets** (rows the app hands over), useful on their own; then **blends** on top.
2. **Row sets are text (owner, 2026-12-06).** QueryShaper knows nothing of sheets: the app gives column names and
   `string?[]` rows, no types and no conversion. The rows go into a fixed slot type (`TextRow`, working name, like
   `UnionRow`: `SlotsPerType` string slots, 64, and the row's position `Index`), with names rewritten to slots. No
   runtime types (`Reflection.Emit`). Typed rows the app already has go through `AddSource` with a CLR list, which
   works today. A typed row-set form waits for a need.
   - **Names (owner):** the app provides them; QueryShaper checks they're valid member names, unique ignoring case,
     no more than `MaxRowSetColumns`, and that each row has one value per name. A failure is the app's bug: an
     exception naming the column or row, not a 400. No labels: the app made the names.
   - **Visibility:** every column the app hands over is usable; no member rules and no per-call filter (it's written
     against a CLR type's members, here slots). An app hides a column by not handing it over.
   - **Request:** `"dataSource": { "rowSet": "<key>" }`, a third kind next to `source` and `union`, with neither (a
     400 at `dataSource`), no `join` (a row set has no relations), and not in a union branch for now (it would be
     concatenated with database branches, EF's limit again). Rows never travel in the request.
   - **Order, paging, search:** row-by-row reads end with `Index` as the last tie-breaker, so with no order the rows
     keep the app's order; cursor paging is a 400, as on unions and joins. `search` covers every column: the reasons
     against searching every string property (ROADMAP: guessable hashes, columns added silently) don't apply to text
     the app chose to hand over.
3. **The resolver (owner, 2026-12-06).** One per configuration (a second registration throws):
   ```csharp
   builder.AddRowSets(async (ReportContext ctx, string key, CancellationToken ct) => …);   // ValueTask<RowSet?>
   public sealed record RowSet(IReadOnlyList<string> Columns, IEnumerable<string?[]> Rows);
   ```
   - **The key is opaque (owner):** QueryShaper passes the request's string through; the app gives it meaning
     (`upload:spends-2026`, `import:42`) and routes it. A structured key (`{ "kind": …, "id": … }`) was set aside.
   - **The context** is any type the app binds with `WithContext`, as for `AddSource`; it carries what the app needs
     (its databases, storage, the user).
   - **Authorization is the resolver's job:** the key comes from an untrusted client. `null` is a 400 at
     `dataSource.rowSet` with the same message whether the row set is missing or not allowed.
   - **Async only:** row sets work through `TableAsync` and the async entry points; completion and descriptions get
     `CompleteAsync(dataSource, prefix, …)` and `DescribeSourceAsync(…)`. The sync forms throw
     `InvalidOperationException` for a row set (an app mistake, caught in testing).
   - **`Rows` is lazy and read once.** Completion and descriptions read `Columns` only; a table read takes up to the
     cap + 1 rows into `TextRow`s and runs count, order and page on that list. `IEnumerable`, not
     `IAsyncEnumerable`: the resolver's await covers the I/O, and parsing is bounded by the cap.
4. **Row-set limits (owner, 2026-12-06):** `MaxRowSetColumns` (at most `TextRow.SlotsPerType`, which is the
   default, 64) and `MaxRowSetRows` (50,000; reading stops at the 50,001st row). Size is the data's: a 400 at
   `dataSource.rowSet` ("the row set 'x' has more than 50,000 rows"). Shape is the app's: an exception (2).
5. **Blends join data sources, not sources (owner, 2026-12-06).** Each side is computed to its final rows on its own;
   the join runs in memory on those rows; a top layer runs on the joined rows. A side is a table request on any data
   source: `source` (typed, any LINQ provider), `union`, or `rowSet` (text). Text or typed is the side's data source,
   not the blend's.
   ```json
   { "dataSource": { "blend": [
       { "as": "sales", "dataSource": { "source": "Orders" }, "groupBy": ["Month"],
         "columns": { "Month": "Month|Format(\"MMM yyyy\")", "Sales": "Sum(Amount)" } },
       { "as": "s", "kind": "full", "on": [["sales.Month", "s.Month"]],
         "dataSource": { "rowSet": "upload:spends-2026" },
         "columns": { "Month": "Month", "Spend": "Spend|ParseDecimal()" } } ] },
     "columns": ["sales.Month", "sales.Sales", "s.Spend"], "order": [{ "column": 0 }] }
   ```
   - **`blend`** is a fourth kind in `TableDataSource`, with no other kind (a 400 at `dataSource`).
   - **A side** is its own type, modeled on `UnionBranch`: `as`, `dataSource`, named `columns`, `filters`,
     `search`, `groupBy`, `having`; and `kind` and `on` from the second side on. No `order` or `page`: a side is read
     in full (capped). A side's data source can't be a blend for now (a 400).
   - **The top layer (owner)** is the rest of the `TableRequest`, unchanged: `columns`, `filters`, `groupBy`,
     `having`, `order`, `page`, run in memory, so a value that only exists after the join (net revenue) is a column,
     a filter or an order like any other.
6. **The join (owner, 2026-12-06).** Keys are output columns, equality only: `on` is a list of pairs
   `[earlier side's column, this side's column]`, all of which must match; the left one may be on any earlier side,
   so sides join left to right. No expressions in `on`: a conversion is a column on its own side. Key types must
   match, compared on slot types (8), else a 400 at the pair; `null` never matches. Kinds `inner` (the default),
   `left`, `right`, `full`; no `cross`. An unmatched side's columns are `null`. A hash join, linear in the rows.
7. **Two families of conversion functions (owner, 2026-12-06),** with different names, since 088.4 keeps a set's
   names out of the main registry and one name with two behaviours would confuse a client anyway.
   - **Casts, in PropertySelectors' main registry:** strict, translated by the provider, no culture: `ToInt()`,
     `ToLong()`, `ToDecimal()`, `ToDouble()`, `ToText()`. Number to number and number to text translate cleanly;
     text to number translates (`CAST`) but fails differently per provider (an error on SQL Server and PostgreSQL, 0
     on SQLite, `FormatException` in LINQ to Objects), so it gets a provider probe first. No date casts until a
     probe. `ToText`, not `ToString`, which .NET reads as "always works".
   - **Parsing, QueryShaper's in-memory functions:** safe, with culture and format: `ParseInt(culture?)`,
     `ParseLong(culture?)`, `ParseDecimal(culture?)`, `ParseDouble(culture?)`, `ParseDate(format?, culture?)` (gives
     `DateOnly?`; with a format an exact match, without one the culture's parsing) and `Format(format, culture?)`, the
     other way, for numbers and dates. Text is trimmed; empty or unparsable text gives `null`. The default culture is
     invariant; an unknown culture (or any, on a server in invariant-globalization mode) is a 400 at the column,
     checked when the request is parsed.
   - **A cast that fails during an in-memory read** (`ToDecimal()` on a row set's "n/a") is a 400 at the column, not
     a 500; the docs point text to the Parse family.
   - **The in-memory set is on everywhere** on a row set and in a blend's top layer (filters, order, `having`), since
     everything there already runs in memory: amends 088.9 there only.
8. **References in the top layer (owner, 2026-12-06).** Every side's columns are `alias.Column`, the first side's
   included: no side is special. A bare name is a 400 even when only one side has it, so a column added to another
   side later can't break a saved report. Aliases are plain identifiers, unique ignoring case (a 400 at
   `blend[i].as`); a side's column names are unique ignoring case. Errors and response columns use the client's text.
   Completion and descriptions offer the aliases and each side's columns with their types (async when a side is a
   row set). **Built from what exists:** each side's output goes into a `UnionRow`, as a union branch's named
   columns do, and the sides are joined into 091's nested `JoinRow`, with aliases rewritten to paths
   (`s.Spend` → `Right.M0`). So a side has the union's caps (`MaxUnionColumns` per type), counting only the columns
   it selects, and number keys of different widths match (an `int` slot is a `long`).
9. **Other databases and providers (owner, 2026-12-06).** `WithContext` binds one object, which needn't be a
   `DbContext`: the app binds its own composite (`record ReportContext(SalesDb Sales, HrDb Hr, …)`) and registers
   sources and row sets on it. No new API. **One side is one query:** joins, relations and unions inside a side
   can't cross contexts (EF throws; the core can't see EF to check, 006), and the docs say so; across a blend's
   sides any mix works. Sides run one after another (two on one `DbContext` can't run at once, and the core can't
   tell). Future providers: any LINQ provider already plugs in through `AddSource`; others come in as row sets. The
   blend is built on an internal side contract (column names and types, rows), so a new kind of data source touches
   only that; it stays internal until a second real kind exists.
10. **Blend limits (owner, 2026-12-06),** all 400s, since the request or its data decides them:
    - `MaxBlendSides`, 4 (0 turns blends off): a 400 at `dataSource.blend[4]`.
    - `MaxBlendSideRows`, 50,000: a 400 at `dataSource.blend[i]` ("the side 'sales' has more than 50,000 rows; group
      or filter it"). A database side reads `Take(cap + 1)`; a row-set side is under this and `MaxRowSetRows`,
      whichever is lower.
    - `MaxBlendRows`, 100,000: the join counts as it goes and stops past the cap, a 400 at `dataSource.blend[i].on`
      ("joining 's' gives more than 100,000 rows; check that its keys are unique").
    - Time is the app's `CancellationToken` and request timeout.

11. **Proposed in the write-up, accepted (owner, 2026-12-06):**
    - Cursor paging on a blend's top layer is a 400, as on unions, joins and row sets.
    - A blend's top layer with no order is ordered by the sides' positions: each side's own order of reading (`Index`
      on a row set, the group keys on a grouped side, the key otherwise, as 091.d), joined left to right.
    - `search` on the top layer is a 400: a blend has no search configuration of its own, and each side has
      `search`.
12. **A side's keys are its own columns (owner, 2026-12-06, during the build).** A side's `groupBy` lists names of
    its `columns`: those columns are read on each row and are the keys; every other column is read on the group. So
    every column a side outputs has a name, grouped or not, and a key needs no text of its own. A key on a database
    side can't use an in-memory function (the database groups), a 400 at the column; on a row-set side it can.
    Amends the example in 5: the sales side's key is `"Month": "Month"`, the sheet side parses its month
    (`"Month": "Month|ParseDate(\"MMM yyyy\")"`) so the key types match, and the top layer formats it
    (`"sales.Month|Format(\"MMM yyyy\")"`).
    - Considered: keys computed after reading (the database groups by the part before an in-memory function, which
      then runs on each key): 5's example works as written, but two keys that format alike give two rows with the
      same key, which a join then multiplies. Named keys as an object (`"groupBy": { "Month": "Month" }`): a second
      shape of `groupBy` next to the top layer's list.
13. **The casts, after the provider probe (owner, 2026-12-06).** The probe (`CastProbeProviderTests`; EF Core 9, SQLite,
    SQL Server 2022, PostgreSQL 17) found more differences than 7 assumed, so the casts are narrower. Amends 7:
    - **No text to number.** `int.Parse` and friends translate nowhere, and `Convert.ToInt32(string)` and friends not on
      SQLite; where they translate, one bad row fails the query, and the providers disagree (`""` is 0 on SQL Server,
      `"0x1F"` is 31 on PostgreSQL, SQL Server's decimal is `decimal(18, 2)`). Text goes through the Parse family, in
      memory.
    - **`ToInt()` and `ToLong()` take any number and truncate on every provider** (PostgreSQL's cast rounds: the cast
      is built on `Math.Truncate`). On SQLite, truncating a `decimal` needs `UseDecimalMathAsDouble`, as `Truncate()`.
      Out of range is an error, never a wrapped value (a checked conversion in memory).
    - **`ToDouble()` takes any number.**
    - **`ToDecimal()` takes integers only** (from a `double`: `decimal(18, 2)` on SQL Server, text on SQLite).
    - **`ToText()` takes integers, `decimal` and `bool`**, not `double` (six significant digits on SQL Server); a
      decimal keeps the scale the database stores. Dates, `Guid`, `char` and enums wait for a probe.
    - **The 400 of 7 is now an overflow:** on a row set or a blend's top layer, `ToInt()` or `ToLong()` out of range is
      a 400 at the part of the request that holds it (`columns[i]`, `groupBy`, `filters`, `having`, `order`), and at
      the side's column for a side. Piped only, in the new `FunctionCategory.Conversion`.
    - Considered: rounding, or integers only with an explicit `Round()|ToInt()` (truncating matches C#'s cast and
      three of four engines); `ToDecimal()` from a `double` with the differences documented.

**Considered:**
- **A lookup through an app-written in-memory function** (a dictionary from the sheet, keyed by the month): works
  today for one known sheet, but an app can't foresee a report builder's sheets and keys, and it can't add rows
  that exist only in the sheet.
- **A join inside one query** (the 2026-12-02 options): a two-step join that filters the database by the sheet's
  keys, or a temporary table. Both keep the sheet inside one provider's query; blends don't need to.
- **A report over another report's result** (one database side, then a join): a special case of blends, with one
  side treated differently.
- **A separate package on top of QueryShaper:** splits one request across two libraries; the core grows by the same
  amount either way.
- **Typed row sets with app-declared column types** and runtime-generated row types: friction for the app (it must
  parse culture-dependent text) and `Reflection.Emit` for every column list.
- **A delegate on the upload's name**, and a structured key: the first ties row sets to uploads, the second is more
  API for what a string already carries.
- **The conversion functions as one family** (in-memory `ToInt` and friends): would take the names PropertySelectors'
  casts need (088.4).
- **One `Cast("int")`** (the result type on a string literal), **`AsInt`** (C#'s `as` doesn't convert),
  **`TryParseInt`** (long, and .NET expects a `bool` back), **`TryInt`** / **`TryDate`**.
- **Bare names in the top layer when unambiguous**; **an unprefixed first side**, as 091's source.
- **A new `WithContext` form for several contexts:** the app's composite does the same with no API.
- **`blend` as its own property of the table request,** beside `dataSource` (owner, 2026-12-06): one level less, but
  it brings back flat fields with rules between them (092), needs completion and description overloads that take
  the blend or the whole request, and leaves a nested blend (a side that's a blend) nowhere to live.

**Consequence:** QueryShaper gains `AddRowSets`, `RowSet`, `TextRow`, the `rowSet` and `blend` kinds of
`TableDataSource`, the blend side type, the Parse family and `Format`, `CompleteAsync` / `DescribeSourceAsync`, and
five options (`MaxRowSetColumns`, `MaxRowSetRows`, `MaxBlendSides`, `MaxBlendSideRows`, `MaxBlendRows`); a minor
under 032. PropertySelectors gains the casts in a minor of its own, after their probe. Names
(owner, 2026-12-06): the working names are kept (`TextRow`, `rowSet`, `blend`, `AddRowSets`, `RowSet`, the five
options), as are the function names. The side type's C# name is settled in the build.

### 094: QueryShaper and the EF add-on move to `net10.0` and EF Core 10 (2026-12-07)
**Status:** accepted (owner, 2026-12-07). Amends 037.1 for QueryShaper and the EF add-on. From Shapely Lens finding R2.
**Context:** both packages target `net9.0` with EF Core 9.0.10. .NET 9 went out of support on 2026-11-10, and the
Shapely Lens demo runs on EF Core 10.0.15 with nothing documented about it. 037 kept the preview on `net9.0` until 1.0.
**Decision:**
1. `Steverzag.QueryShaper` and `Steverzag.QueryShaper.EntityFrameworkCore` target `net10.0` only, on EF Core and
   `Microsoft.Extensions.*` 10.0.15. `0.13.0-preview` is the last release for `net9.0`; it stays on NuGet and its tags
   mark the source. No `net9` branch: one is cut from the tag if a fix is ever needed.
2. `Steverzag.PropertySelectors` stays on `net9.0`: it has no dependencies, runs unchanged on .NET 10 and needs no
   release for this.
3. The provider presets and the docs' tables are re-measured on EF Core 10. `MemberFilter.Portable` (PropertySelectors)
   isn't widened: it doesn't depend on EF and stays as measured on EF Core 9, so it is a subset of every EF 10 preset
   (`DateOnly.DayNumber` now works on all three providers but stays out of it).
**Considered:**
- **Multi-target `net9.0;net10.0`:** two EF majors to test for a runtime nobody should start on.
- **A README line only:** leaves the presets measured on an EF version consumers no longer use.
- **Widening `Portable`:** a PropertySelectors release, and a `Portable` that's wrong on EF 9.
**Consequence:** breaking for consumers on .NET 9 (package validation's PKV006, suppressed). The EF 10 re-measure
widens the presets (SQL Server: `Microsecond`, `Nanosecond`, `DayNumber`; SQLite: `DayNumber`), drops `decimal`
from SQLite's unsortable types and `ulong` `In` / `NotIn` from its unsupported conditions; `DateOnly` differences
translate on every provider without `UseDateDifferenceTranslation`, and `IsEmpty` on a complex property translates.
EF Core 10 also sends a value list as one parameter per value instead of one JSON parameter.

### 095: Remove every obsolete member and the `$FN_` hint before 1.0 (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 1. Ends the obsolete periods of 077 (the `$FN_`
hint), 083 (the `Group*` API) and 086 (the `Apply…` and `Next` names, the members moved to `IQueryShaperPipeline`).
**Context:** about 45 `[Obsolete]` members across the three packages, each with a replacement shipped at least five
previews ago, plus `LegacySyntax`: a table of the grammar 0.3 tokens that turned `$FN_ELM_FIRST` into "Write
'First()'". Both demos had moved off all of them. Removing them is allowed while the packages are `0.x` (032).
**Decision:**
1. Every `[Obsolete]` member and type is removed: PropertySelectors' `MemberFilter.Next` and
   `FunctionDescriptor.Token`; QueryShaper's `GroupRequest`, `GroupOrder`, `GroupedQuery`, `GroupedPage`,
   `GroupColumn`, `GroupColumnKind`, `ApplyGrouped(Paged)`, the `Apply…` names on `IQueryShaper` and the trusted
   extensions, `IQueryShaper.Next`, and the `IQueryShaper` members that moved to `IQueryShaperPipeline`; the EF
   add-on's `ApplyGroupedPagedAsync`, `ApplyPagedAsync` and `ApplyCursorPagedAsync`.
2. `IQueryShaper`'s `Search`, `Filter`, `Order` and both `Query` lose the default bodies that forwarded to the old
   names: a hand-written shaper implements them. `Complete` keeps a default body, which throws
   `NotSupportedException` as the other describe members do.
3. `QueryShaperPipeline.For` returns the shaper when it implements `IQueryShaperPipeline` and throws
   `NotSupportedException` otherwise; the adapter over the old members goes.
4. `$` stays reserved (077.4). Text in the grammar 0.3 form gets the generic error at its `$`, with no migration
   hint.
5. The upgrade notes for these removals stay in the changelogs (the release that obsoleted each one); the guides drop
   their "From `GroupRequest`" section.
**Considered:**
- **Keep the obsolete members until 1.0:** carries code, tests and docs for consumers who already moved.
- **Keep the `$FN_` hint for selectors saved before grammar 0.4:** only previews up to 0.3 wrote them; such a
  selector still fails at the right position.
**Consequence:** breaking for anyone still on the old names (package validation's CP0001 / CP0002, suppressed) and for
a hand-written `IQueryShaper`, which implements the five members and `IQueryShaperPipeline` to use the paging
extensions. Internally, the grouped planner's two wordings become the table's.

### 096: PropertySelectors offers what .NET can express; apps hide functions and operators per piped type (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 2, item 1. Answers the 📌 item "functions that
some providers can't run" in Phase 3, and extends 044 (member filters) and 071's guard model to functions.
**Context:** PropertySelectors knows nothing about databases (section 1), yet a function was added only if SQLite,
SQL Server and PostgreSQL all ran it: `ToDateOnly()` refuses `DateTimeOffset` and `ToTimeOnly()` was taken out. The
rule wasn't held either: grammar 0.8's `Add…`, comparisons and `Min` / `Max` on a `DateTimeOffset` fail on SQLite
with a 500, and a selector's `==` on one compares the stored text (wrong rows, no error). Members, orders and filter
conditions have a per-provider guard; functions and operators had none, and `MemberFilter` could only hide
properties. `Replace` took over a built-in's name for every piped type, and the built-ins are internal, so a
replacement for one type had to reimplement the others.
**Decision:**
1. PropertySelectors offers what .NET can express. Which functions an app exposes is the app's decision (QueryShaper,
   and through its presets the EF add-on), not the library's.
2. The mechanism is in PropertySelectors, on `MemberFilter` (its name is for theme 4): rules that hide functions,
   next to `Except` / `Only` for members, composing the same way (the strictest wins). Every path that takes the filter
   (parse, `Complete`, describe, groups, joins, blends) applies them. The presets stay in the EF add-on, built from a
   probe as 071's are.
3. A rule sees `FunctionContext(Name, PipedType, IsBuiltIn)`: the function's grammar name, the type of the piped
   value (`null` for a function with none, such as `Now()`), and whether the overload that accepts that type is a
   built-in. Not the full overload: no known provider gap depends on argument types; a field can be added later.
4. A hidden function is reported plainly, as a `SelectorParseException` at its position ("'AddDays' isn't available
   for a DateTimeOffset value.", wording to settle), a 400 at the field's path in QueryShaper. Unlike a member it
   isn't masked as missing: functions are the documented grammar, not the app's model. `Complete`,
   `FunctionCatalog.After` and the descriptions leave it out for that piped type.
5. Provider presets hide built-ins only (`IsBuiltIn`). A function the app registers is the app's responsibility; it
   can hide it with its own rule.
6. `Replace` becomes an override per name and piped type, the unit exclusion uses: an app's overloads under a
   built-in's name win for the piped types they accept, and the built-in keeps the rest. An app that declares every
   type takes the whole name. When both accept a piped type, the app's wins; no ambiguity error. The option's name is
   for theme 4.
7. Operators inside a selector (`==`, `!=`, `<`, `<=`, `>`, `>=`, arithmetic) go through the same rules: the symbol
   is the name, the left operand's type the piped type, and `IsBuiltIn` is always true (no registration takes a
   symbol).
**Considered:**
- **Keep offering only what every provider runs:** blocks `ToDateOnly()` for apps whose timestamps are all
  `DateTimeOffset` (the Shapely Shop), and doesn't hold for what already shipped.
- **The guard in QueryShaper only (`QueryShaperOptions.UnsupportedFunctions`):** `Complete` and the catalog would be
  filtered after the fact, and an app using PropertySelectors alone gets nothing.
- **A separate `FunctionFilter` type:** a second object through the ~60 places that take the member filter, more
  overloads on `Parse` / `CompleteWith`, and two presets per provider.
- **Name only, or whole signatures:** a name is too coarse (`ToDateOnly()` on `DateTime` vs `DateTimeOffset`);
  signatures are finer than any known gap and harder to fill while completing.
- **Mask a hidden function as unknown:** protects nothing, and confuses a client reading the docs.
- **Make the built-in selectors public so a replacement can delegate:** a large API to freeze for one use.
- **A separate operator rule, or operators left out:** a second API for the same idea, or the wrong-rows case stays
  silent.
- **Turn EF's translation error into a 400 in the add-on:** only after the query runs, no help for `Validate` or the
  descriptions, and wrong-rows cases never throw.
**Consequence:** with no preset configured (`MemberFilter.All`), the database still throws, as it does for members.
Functions waiting on the guard can be built: `ToTimeOnly()` from a `DateTime`, `ToDateOnly()` / `ToTimeOnly()` from a
`DateTimeOffset`; the shipped `DateTimeOffset` gaps and the `Diff…` gaps (065) get preset rules. `FunctionCatalog`
lists an overridden name's overloads from both sources. Breaking for an app relying on `Replace` taking every type:
it now keeps the built-in for the types it doesn't declare.
**Settled in the build (2026-12-10, step 4a, with 109.2, 113, 114 and 125):**
8. The piped type a rule sees, and that picks between an app's function and a built-in (6), is the value the function
   works on: the target for a function that takes it as its target, the piped value or else the first argument for one
   that takes it as its first argument (`Round(Price, 2)` sees `decimal`, as `Price|Round(2)` does), and `null` for one
   that refuses a piped value. A nullable's underlying type; a collection as it is. `FunctionContext` has no argument
   types (3), so `Lines|Max(At)` shows the rule a collection of rows, not `At`'s type; a preset that needs it is for 4b.
9. The non-generic form parses before types are known: there the app's function is used, and a rule sees a `null`
   piped type. QueryShaper builds generic selectors only (108), so requests aren't affected.
10. The wording: "'AddDays' isn't available for a DateTimeOffset value.", "'Now' isn't available here." for a
    function with no piped value, and the same for an operator ("'==' isn't available for a DateTimeOffset value."),
    each with the name as the error's `Token` at its position. An operator's rule always sees `IsBuiltIn` true.
11. Added beside 113.1: `OperatorCatalog.After(type, policy)`, since completion and descriptions offer operators too.
    `FunctionDescriptor.IsBuiltIn` and `FunctionMatch.ShadowsBuiltIn` (working names) carry 125.2's mark;
    `FunctionCatalog.Find(name)` returns the app's function when there is one.
12. The shaper's policy adds the preset's function rules to the app's (`OnlyFunctions(preset.Allows)`), as it already
    did for members; `IQueryShaper.Policy` (113.2) is that policy, with the relations of a shaper bound to a context.

### 097: The EF add-on makes what the libraries build run; provider fallbacks move into per-source presets (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 2, item 2. Builds on 096 (function rules and
overrides on `MemberFilter`); replaces the fallbacks of 065 (`UseDateDifferenceTranslation`) and the decimal and
double rounding fallbacks.
**Context:** the EF add-on holds provider-specific code of two kinds. `ValueOverflow` turns a database overflow from a
request's casts or arithmetic into a 400, recognizing SQLSTATE `22003` and SQL Server's errors 8115 / 232 (by type
name and reflection). Three interceptors (`UseDateDifferenceTranslation`, `UseDecimalMathAsDouble`,
`UseDoubleRoundingAsDecimal`) rewrite EF's query tree so `Diff…` and the rounding functions run on SQL Server, SQLite
or PostgreSQL; they rewrite every matching expression in the context, the app's own LINQ included, and must be
registered for every context of a type because EF caches by the original expression. A fourth,
`UseAccentInsensitiveSearch`, rewrites only the libraries' own `SearchText.FoldAccents` marker (`unaccent()` on
PostgreSQL, `COLLATE` on SQL Server, an error on SQLite), but shares the setup on the context and the reflection
lookups (added to this decision the same day, from theme 2 item 3). The member filter is one per
shaper, so a report builder reading databases on different providers (Shapely Lens' blends) can't give each its
preset.
**Decision:**
1. The line: the EF add-on makes what the libraries build run on the providers it supports, and reports what the
   libraries build going wrong as a request error. Patching a provider for the app's own queries is the app's job.
2. `ValueOverflow` stays: recognizing a provider's overflow codes for the casts and arithmetic the libraries built is
   the add-on's job; reflection keeps it free of provider packages.
3. Each fallback becomes a provider version of the conflicting built-in, an ordinary LINQ expression built when the
   selector is parsed, carried by the provider preset next to its hide rules (096): `Diff…` on SQL Server
   (`EF.Functions.DateDiffMinute` plus microseconds) and SQLite (ticks), `DiffMonths` / `DiffYears` where they need
   it, `Round` / `Ceiling` / `Floor` / `Truncate` on a `decimal` on SQLite (in `double`), and `Round(n)` on a `double`
   on PostgreSQL (in `numeric`). Which build wins: the app's own override (096.6), then the preset's, then the
   built-in. The built-in definition is unchanged and is the one that runs in memory. Accent-insensitive search
   (`ignoreAccents`) the same way: the preset carries the provider's way to fold accents (`unaccent()`, `COLLATE`),
   built with the search expression; with none (SQLite), an `ignoreAccents` search is refused.
4. The four interceptors and their `Use…` methods are removed.
5. A source can carry a preset: `AddSource(name, factory, preset)`. It combines with the shaper's filter: hiding takes
   the strictest of both (the shaper's holds the app's rules, the source's the provider's), and the provider versions
   come from the source's preset. A source with none uses the shaper's filter alone; an app on one database can keep
   setting the preset on the shaper. `Complete` and the descriptions read the preset from the registration, so they
   need no context. Each blend side parses with its own source's preset; the top layer stays in memory with the
   built-ins. **Amended by 099 (same day):** the preset goes on a store (a group of sources one query engine reads),
   not on each source; the top layer in memory applies the shaper's filter (the app's rules), not `All`.
**Considered:**
- **Keep the interceptors, document that they reach the app's queries:** crosses the line of 1, and keeps the
  "register it for every context of a type" caveat.
- **Detect the provider from the `DbContext` at read time:** describing and completing have no context, and the
  choice would be invisible in code.
- **One preset per shaper only:** a report over databases on different providers gets the wrong rules on all but one.
**Consequence:** breaking for apps calling the four `Use…` methods: they set the preset instead (on the shaper or the
source). SQL Server's `EF.Functions` is still found by reflection (per-provider packages: theme 2, item 3). Where
QueryShaper evaluates in memory, and unions across contexts: theme 2, item 4. `MemberFilter` now also carries provider
versions of functions, which weighs on its name (theme 4).

**Settled in the build (2026-12-10, step 4b, with 098.4, 101 and 116.3; names confirmed by the owner the same day):**
6. A provider version is `SelectorPolicy.RewriteBuiltIn(name, appliesTo, rewrite)`: when the built-in
   `name` is chosen at parse time for a piped type `appliesTo` accepts, the expression it builds goes through `rewrite`.
   The result must have the same type (an `InvalidOperationException` otherwise, naming both types: a bug in the
   preset, not a request error); an app's function under the name is never rewritten; several rewrites of a name run
   in the order added. The built-in itself is unchanged, so memory runs it as defined (099.2).
7. The shaper's policy is `options.SelectorPolicy.And(preset.Policy)`: members and functions
   pass where both allow them, and the rewrites of both apply, the app's first. It replaces 096.12's
   `OnlyFunctions(preset.Allows)`, which couldn't carry rewrites. `IQueryShaperFactory.Create(policy)` composes the
   same way.
8. Accent folding is `QueryPreset.FoldAccents`, a `Func<Expression, Expression>?`. The shaper's search
   replaces each `SearchText.FoldAccents` call on a row's value with it; the search text stays folded in .NET, which
   EF sends as a parameter. The default folds in .NET (in memory). `null` means the database can't fold, and a shaper
   whose configured search ignores accents then fails at startup (`InvalidOperationException`), as 3 asks.
   `WhereSearch(…, ignoreAccents: true)` used directly on an EF query, outside the shaper, isn't translated.
9. The presets: SQL Server rewrites `Diff…` (`DateDiffMinute` plus microseconds, `DayNumber` through `DateDiffDay`,
   `UtcDateTime` through `AT TIME ZONE`) and `Round`, and folds with `COLLATE Latin1_General_100_CS_AI`; PostgreSQL
   rewrites `Round` and folds with `unaccent()`; SQLite rewrites the decimal math (`Round`, `Ceiling`, `Floor`,
   `Truncate`, `ToInt`, `ToLong`) into `double` and `Diff…` on `DateTime` into ticks, hides `Diff…` and `Add…` on
   `DateTimeOffset`, and has no fold.
10. Fixed on the way: an order the client sent as text was parsed a second time without the policy, which dropped
    the rewrites; the shaper now applies the order it checked.
11. Left open: an app's own default orders and tiebreakers, configured in code, are still parsed without the
    policy; and a rule still can't see an aggregate's argument type (096.8), so SQLite's `Min` / `Max` on a
    `DateTimeOffset` and `Lines|Max(At)` aren't covered by the preset.

### 098: One preset per provider, a promise for supported providers, and a package per EF provider (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 2, item 3. Builds on 096 and 097; answers theme 6's
"package layout" item (versioning and the repository split stay there).
**Context:** a provider's facts were spread over three settings, each with its own class and `For(providerName)`:
`ProviderMemberFilters` (`MemberFilter`), `ProviderUnsortableTypes` (`UnsortableTypes`) and
`ProviderUnsupportedConditions` (`UnsupportedConditions`), with 096/097 adding function rules, provider versions and
accent folding. The last two were one per shaper, which a blend over databases on different providers can't use.
"Supported" was nowhere written down: in practice SQLite, SQL Server and PostgreSQL, measured by a probe and run by
the provider tests. An unknown provider got nothing unless the app chose `MemberFilter.Portable`. The single EF
add-on reached provider APIs by reflection (`EF.Functions.DateDiff*`, `Unaccent`, `SqlException.Number`). Some
databases have several EF providers that translate independently (MySQL: Pomelo, Oracle's, Devart's, Microting's),
and the server matters too (MySQL vs MariaDB).
**Decision:**
1. One preset object per provider (`ProviderPreset`, working name) holds what the provider can't run or runs
   differently: the member filter with its function rules and provider versions (096, 097), unsortable types,
   unsupported conditions, accent folding, and a hook to recognize the provider's overflow errors. It's set on the
   shaper (`o.Provider`, working name) or on a store (099, which amends 097.5's per-source preset). The three
   `Provider…` classes stop being separate settings; the app's own additions on top of a preset stay possible.
2. A provider is supported when it has a preset built from the probe and the provider tests run against it. The
   promise: with its preset configured, everything the libraries build runs and returns the right rows, or is a 400 at
   the request's path, for the provider versions listed in the docs. A gap is a bug, fixed by a rule or a provider
   version in the preset. The probe and the provider tests are the release gate; a new major version of EF Core or of
   a provider is probed before it's claimed. The app's own queries and performance are outside the promise.
3. An unknown provider gets no preset and no promise. `ProviderPresets.For(name)` throws for it; anyone can build a
   preset from the public building blocks.
4. `MemberFilter.Portable` is removed: an app that picks its database at deploy time uses
   `ProviderPresets.For(name)` at startup.
   **Amended by 109.5 (same day):** `ProviderPresets.For(name)` is removed (the base package can't see the provider
   packages); presets live in a static class per provider package, and such an app writes a `switch` over them.
5. A package per EF provider. The base EF add-on is provider-neutral (async entry points, `ValueOverflow` with
   SQLSTATE `22003`, the preset type and its building blocks). Each provider package depends on its EF provider, calls
   its API directly, and holds its presets; server variants are presets inside it. Now: SQLite, SQL Server and
   PostgreSQL. The unit of support is the EF provider, not the database: a package can't depend on two providers, and
   a preset describes one translator.
6. Where a database has several EF providers, the most used one is supported; the others are served by publishing the
   probe and the provider test kit (theme 6), so their users or vendors build and verify a preset in their own
   package. Providers that measure the same share a preset.
**Considered:**
- **Keep the three settings separate:** a source would need three per-source settings, and an app three lines per
  provider.
- **A promise of no 500s only, wrong rows documented:** leaves the silent cases, which are the worst.
- **A "Portable" preset for unknown providers:** the common ground of three providers isn't safe on a fourth; it
  would promise what isn't measured.
- **Refuse to run without a preset:** breaks in-memory and non-EF uses, and unmeasured providers that work.
- **One add-on with reflection:** provider renames break consumers' queries instead of our build, and the reflection
  grows with 097.
- **A package per database, or every EF provider of a database:** a dependency on two providers, or the probe,
  tests and releases multiplied for one database.
**Consequence:** breaking: `ProviderMemberFilters`, `ProviderUnsortableTypes`, `ProviderUnsupportedConditions` and
`MemberFilter.Portable` give way to the preset; apps reference their provider's package. Four packages to release
instead of one (versioning: theme 6). Package and type names (`.PostgreSql` or `.Npgsql`, `ProviderPreset`): theme 4.
No new provider is planned now.

**Settled in the build (2026-12-10, step 4b):**
7. `SelectorPolicy.Portable` is removed (4), and so is `ProviderNames`, the reflection behind the interceptors: the
   provider packages call their EF provider's API directly. The PropertySelectors tests that used `Portable`'s date
   rules use a stand-in policy of their own.

### 099: Stores group sources under one preset; in memory, the app's rules apply (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 2, item 4. Amends 097.5 (a preset per source) and
098.1 (where the preset is set).
**Context:** QueryShaper's core has no hidden EF Core dependency: its provider settings start empty, the primary-key
fallback, `Navigations` and the async entry points come from the add-on, a union is one query on one context (two
contexts are a 400 that points to blends), and row sets read their own text rows. Its XML docs still point to
`UseAccentInsensitiveSearch()` and `MemberFilter.Portable`, which 097 and 098 remove. In memory (row sets, a blend's
top layer), `QueryShaperOptions.InMemory()` resets the filter to `MemberFilter.All`, which after 096 would also drop
the app's own function rules and overrides. 097.5 put a preset on each source, but a preset describes what runs the
query, not a source: sources read from one database repeated it and could disagree, and a union or join had to pick
one (the first branch's, the root's).
**Decision:**
1. The core keeps no EF Core assumption; updating its docs is part of building 097 and 098.
2. In memory, the shaper's filter applies (the app's rules and overrides); the provider preset doesn't (no provider
   rules, no provider versions; the built-ins run). Provider versions such as `EF.Functions.DateDiffMinute` never
   reach in-memory evaluation.
3. A store (`Store`, working name) groups the sources one query engine reads together, a `DbContext`, an in-memory
   list or another `IQueryable` provider, under at most one preset:
   ```csharp
   b.Store("Sales", ProviderPresets.Sqlite, s => s
           .AddSource("Leads", (ReportContext c) => c.Sales.Leads)
           .AddSource("Tours", (ReportContext c) => c.Sales.Tours))
    .Store("Marketing", ProviderPresets.SqlServer, s => s
           .AddSource("Campaigns", (ReportContext c) => c.Marketing.Campaigns));
   ```
   A store without a preset is valid: an in-memory list (the app's rules, built-ins), or an unmeasured provider (no
   preset, no promise, 098.3). Sources registered outside a store use the shaper's preset (`o.Provider`), so an app on
   one database writes nothing new.
4. A union's branches and a request's joined sources must be in one store, checked when the request is planned (a
   400, as the context check gives today, which stays as a safety net); that store's preset checks the whole query,
   branches, top layer and joined sources. Each blend side uses its store's preset; the top layer follows 2.
5. Describing and completing read the store's preset from the registration, so they need no context.
6. `MappedOnly(model)` moves to the preset (`ProviderPresets.Sqlite.MappedOnly(salesModel)`), so each store is
   narrowed by its own model; it doesn't apply in memory. Today it's chained on the shaper's filter once per model
   (Shapely Lens R1), which narrows a CLR type mapped in two models by both. How a store gets its model at startup
   with less code (today a context from `IServiceScopeFactory` in `Configure`) is for theme 5's setup path. Added
   the same day, from theme 2 item 5.
**Considered:**
- **A preset per source (097.5):** repeats one fact per source and lets sources of one database disagree; a union or
  join must pick one.
- **A preset per `DbContext` type:** a source's factory may take a context that holds several (`ReportContext`), and
  only the factory knows which one a source reads; describing runs without one.
- **Detect the provider from the query at read time:** describing and completing have no query; core can't see EF.
  A read-time check that a store's sources really use its preset's provider (in the add-on) is left out until it's
  known whether EF exposes the context from an `IQueryable` cleanly.
- **`Database` as the name:** a store can be a static list or a provider that isn't a database.
**Consequence:** `AddSource(name, factory, preset)` from 097.5 isn't built; stores are. A misregistered store (a
SQLite context under the SQL Server preset) isn't detected. The name `Store`: theme 4.

**Settled in the build (2026-12-10, step 4c):**
7. The API is `builder.Store(name, preset, s => s.AddSource(…))`, both `AddSource` forms on `StoreBuilder` (name
   confirmed by the owner); `preset` may be `null` (no preset, 3). Store names are unique ignoring case, as source names are, and source
   names stay unique across stores. `SourceDescription.Store` names the store (109.4), `null` outside one.
8. A store's policy is the app's (`QueryShaperOptions.SelectorPolicy` and a factory's policy) `And` the store's
   preset; its options take the preset's unsortable types, unsupported conditions, navigations and fold. The shaper
   switches to the store's when it resolves a source: a table, a cursor table, a union, describing and completing.
9. Unions (4): every branch's source in one store, else a 400 at `dataSource.union[i].dataSource.source` naming both
   stores ("in no store" for one outside). Relations: read from a store's source, a relation whose target is in
   another store, or in none, is unavailable, with the reason as its error (a 400 at the column or at
   `dataSource.join[i].relation`). From a source outside any store, the existing one-context check alone applies.
10. Startup: a store's preset runs its startup steps with the shaper's (110.4); a store that can't fold accents
    refuses a search with `ignoreAccents` configured on the type of one of its sources (the shaper's own preset keeps
    the coarser check of 097.8, since the app's own queries can be of any type).
11. In memory (2): the app's rules apply on a blend's top layer and in a row set, completion and descriptions
    included, and neither the shaper's preset nor a store's.

### 100: A table order names a column or a field (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 3, item 2. Additive.
**Context:** a `TableRequest` orders by 0-based column (`{ "column": 2 }`, the keys first), the index the result's
`columns` array uses; a `QueryRequest` orders by any selector (`{ "field": "Reviews.Stars|Average()" }`), shown or
not. So a table can't order by a value it doesn't show (orders by `CreatedAt` without that column, categories by
`Count()` without showing it): the client adds the column and hides it. Ordering by name alone isn't possible either,
since a table's columns are selectors with no names.
**Decision:**
1. `TableOrder` takes `column` (the index, as today) or `field` (a selector); exactly one, else a 400 at `order[i]`.
2. A `field` parses as a column would: on each row without `groupBy`; with it, a key or a value read on each group
   (`Count()`, `Sum(Amount)`), as `having` is. On a union it uses the union's column names, on a blend's top layer
   `alias.Column`. Errors point to `order[i].field`.
3. The usual order guards apply (`MaxOrders`, `UnsortableTypes`, the member filter with 096's function rules); it
   counts toward no column cap.
4. The result is unchanged: a `field` that isn't shown doesn't appear in `columns`.
5. A cursor table carries a hidden order value in its cursor, as it does the key tiebreakers (how the cursor encodes
   it is checked when building).
**Considered:**
- **Keep the index only:** the gap stays, and tables and grids keep two meanings of an order.
- **Replace `column` with `field`:** one form, but sorting by a shown, complex column means writing it twice, and
  every client breaks.
- **Named columns in table requests (`"columns": { "Share": "…" }`), ordering by name:** a larger feature (names in
  results); for theme 4 if it's ever wanted.
**Consequence:** two ways to order by a shown column (`column: 1` or `field: "Quantity"`). Saved reports that order by
`field` survive reordered columns. Theme 4's "generic vs. table methods" check notes that orders are aligned.

**Settled in the build (2026-12-10, step 4g):**
6. `TableOrder.Column` becomes `int?` (no longer `required`), with `Field` beside it and a `TableOrder(string field,
   direction)` constructor. An order with neither is a 400 at `order[i]` where it was a `JsonException`: a source
   break for code that reads `Column` as `int`, noted in the upgrade guide.
7. A field isn't a hidden column: it's an order on its own value (SQL `ORDER BY` on the expression), so it's never
   read unless a cursor needs it. In a cursor table it's one of the keyset's values, which is 5's hidden value.
8. With `groupBy`, a field written as a `groupBy` key is that key (so ordering it twice is a 400); anything else is
   read on the group, and a key in another form is the "reads the group's key" 400 with an order's advice. A
   collection gets the per-group message ("not one per group").
9. A field that's computed after reading (an in-memory function, `Previous`) is a 400, as an order on such a column
   is. Union, row set and blend rewrites, and join aliases, rewrite `order[i].field` like the other selectors.

### 101: The numeric promise, and `Round` rounds half away from zero everywhere (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 3, item 5. Complements 098.2's promise; changes
the in-memory result of 024's `Round` at midpoints.
**Context:** `decimal` is exact in memory, on SQL Server and on PostgreSQL, and stored as text on SQLite, where EF
can't order it or take its `Min` / `Max` and the rounding functions run in `double` (024's fallback, a provider
version since 097). `double` is IEEE everywhere. The built-in `Round` builds `Math.Round(x)` / `Math.Round(x, n)`,
which .NET rounds half to even, while SQL Server, PostgreSQL and SQLite round half away from zero; it was documented
as a provider fact. With blends and row sets evaluated in memory, the same report could give `10.3` from a database
side and `10.2` from the top layer, which 098's "runs right" promise doesn't allow.
**Decision:**
1. **The numeric promise**, stated next to 098.2's: `decimal` is exact wherever the engine computes in decimal (in
   memory, SQL Server, PostgreSQL); on SQLite, which stores it as text, the rounding functions work in `double`
   precision, and what SQLite can't do on a `decimal` (order, `Min` / `Max`) is a 400 through its preset. `double`
   is IEEE double everywhere; its last digits may differ between engines. Types aren't combined with silent loss: a
   `decimal` with a `double` is refused in a union (089) and, since 103, in arithmetic and the functions that pick a
   common type (a literal takes the other operand's type).
2. **`Round` rounds a half away from zero everywhere** (`2.5` → `3`, `10.25` to one digit → `10.3`), the rule every
   supported database and Excel's `ROUND` use. In memory it builds `Math.Round(x, n, MidpointRounding.AwayFromZero)`.
   Whether EF translates that overload is checked when building; where it doesn't, the provider preset carries a
   version that emits the plain `Math.Round`, which the database already rounds away from zero (097).
**Considered:**
- **Keep .NET's to-even in memory, documented:** one function with two answers depending on where it runs.
- **A rounding mode argument (`Round(2, "even")`):** API nobody asked for, and the even mode would need its own
  translation. Banker's rounding can come later as its own function if asked for.
**Consequence:** breaking in memory at exact midpoints (mostly `decimal`): a compiled selector, a row set or a blend's
top layer now gives `3` for `Round(2.5)`. Databases are unchanged. Without a preset, a database whose EF provider
doesn't translate the `MidpointRounding` overload fails where the plain call worked (098.3: no preset, no promise).
The docs that call the difference a provider fact (`property-selectors.md` under `Max` / `Min`, `query-shaper.md`
under "`ROUND` with digits on PostgreSQL") change when it's built.

**Settled in the build (2026-12-10, step 4b):**
3. None of the three EF providers translates the `MidpointRounding` overload, `int` included. Their presets rewrite
   `Round`: SQL Server and SQLite to the plain `Math.Round` (on SQLite, a `decimal` through `double` as well, 097),
   PostgreSQL through `numeric`, since it rounds a `double precision` half to even. The provider tests compare each
   preset with memory at midpoints. The markdown docs change with step 7.

### 102: Nullability rules confirmed; optional navigations come from the EF model (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 3, item 6. Confirms 076, 079.5 and 090b; extends
076.2 through 099.6's model.
**Context:** null propagates like `?.` (076), and "can be null" is a `Nullable<T>`, a reference whose C# nullable
annotation says so, or anything read through one; unannotated code counts as not null (076.2). `&&`, `||` and `!`
refuse a `bool?` with a hint (079.5); relation keys of `int` and `int?` are lifted at registration (090b); a cast in
the non-generic form declares no type until built. All of them hold together. The gap: in an app without nullable
annotations, a value read through an optional navigation (`Shipment.ShippedAt`, a `DateTime`, on an order without a
shipment) is declared non-nullable, SQL returns `NULL`, and EF fails to materialize it, a 500 against 098.2's
promise (in memory, a `NullReferenceException`).
**Decision:**
1. 076, 079.5, 090b and the casts' rule are confirmed unchanged.
2. A member filter can say a member can be null even when its type and annotation don't (a provider-neutral hint in
   PropertySelectors, read wherever 076.2 decides "can be null").
3. The EF add-on fills it from the model the store's preset already holds for `MappedOnly` (099.6): a navigation
   whose foreign key isn't required can be null, annotated or not. Then 076's lifting does the rest: `ShippedAt`
   reads as `DateTime?`.
**Considered:**
- **Document it only (turn on nullable annotations):** the 500 stays for unannotated apps, common in older EF code.
- **Every unannotated reference nullable:** rejected in 076; every value behind a required navigation would become
  nullable.
**Consequence:** in unannotated apps, values behind optional navigations change from `T` to `T?` in declared types
and descriptions (breaking for those, and what SQL already returned). Without a store model (no preset or no
`MappedOnly`), 076.2's annotation rule alone applies.

**Settled in the build (2026-12-10, step 4c):**
4. The hint is `SelectorPolicy.MayBeNull((type, property) => …)` (name confirmed): the type the member is read on and
   the member. It applies to references other than collections (a value type already says whether it can be null),
   hides nothing, keeps `IsAll` false, and `And` joins two hints with "or". A selector keeps the hint it was parsed
   under, as it keeps its custom members, and building puts it back in scope, so the declared type, the built type and
   the value agree (076).
5. `MappedOnly` fills it: a reference navigation whose foreign key isn't required (on the dependent), or whose
   dependent isn't required (on the principal), can be null. Collections are left alone.
6. What 102's context called a 500 is, for a table, a column declared `DateTime` that reads `null` (tables read
   boxed values); a typed result fails. With the model, it's declared `DateTime?`.

### 103: Numeric types combine by C#'s promotion; a literal takes the other operand's type (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 3, item 7. Confirms the literal forms (`42`,
`5L`, `9.99`, `9.99m`); changes how arithmetic, `Coalesce`, `If` / `Switch` and `Max` / `Min` pick a common type.
**Context:** literals follow C#: an integer is `int` (`long` if it doesn't fit), a `.` or an exponent makes a
`double`, `L` a `long`, `m` a `decimal`. The common type comes from one rank list (`byte` < `short` < `int` < `long`
< `float` < `double` < `decimal`, signed and unsigned sharing a rank), which departs from C# three ways: a `decimal`
with a `double` gives `decimal` (C# refuses it, and a union refuses it, 089); `byte + byte` stays `byte`, which
expression trees don't define `+` on, so it fails when built rather than as a 400; and `int` with `uint` gives
whichever operand comes first, so `a + b` and `b + a` differ.
**Decision:**
1. Types below `int` (`byte`, `sbyte`, `short`, `ushort`) are promoted to `int`, as in C#.
2. `uint` with a signed type gives `long`; `ulong` with a signed type is a 400 with a cast hint (`ToLong()`). The
   result no longer depends on the operands' order.
3. A `decimal` with a `double` or `float` is a 400 with a hint (`ToDecimal()`), as in a union.
4. A numeric literal takes the other operand's type: `Price * 1.1` on a `decimal` is `Price * 1.1m`; `Count() * 2.5`
   stays `double`. Only two non-literal values of different families need an explicit cast. A literal that doesn't
   fit the other operand's type (`1e30` with a `decimal`) is a 400 at the literal.
5. Integer division stays as in C# and SQL (`7 / 2` is `3`).
**Considered:**
- **Keep the rank list:** silent `double` → `decimal` conversions, a failure on `byte`, and order-dependent types.
- **C#'s rules with no literal convenience:** `Price * 1.1` becomes a 400 that every report author would hit.
**Consequence:** breaking for selectors that combine a `decimal` value with a `double` or `float` value (a cast is
needed; literals are unaffected) and for `ulong` mixed with signed types. Small integers and `uint` change only in
cases that failed or depended on the order. Declared types and descriptions follow. 101.1's "no silent loss" now
holds in arithmetic too.

**Settled in the build (2026-12-10, step 4d):**
6. The hint of 3 is `ToDouble()` on the `decimal` value ("Cast the decimal one: 'Price|ToDouble()'"), not
   `ToDecimal()`: `ToDecimal()` takes integers only (101), so `Ratio|ToDecimal()` is itself an error.
7. A literal adapts where C# would refuse the pair, and where C# converts an integer constant to an unsigned type
   (`Unsigned + 1` is `uint`). It's refused only where C# would refuse the pair: `Unsigned * -1` is `long`, as in C#,
   and `Price * 1e30` is the error at the literal, quoted as written.
8. Values of one type keep it in `Coalesce`, `If`, `Switch`, `Greatest` and `Least` (`If(c, Tiny, Tiny)` is `byte`), as
   C#'s `??`, `?:` and `Math.Max` do; only arithmetic promotes `byte + byte` to `int`. `-` gives `int` below `int`,
   `long` on a `uint`, and is refused on a `ulong`.
9. Comparisons keep their widening (`Price > Ratio` compares as before): 103 names arithmetic and the value functions.
10. In conditions, a literal is a parameter and adapts the same way (`Price * 1.1 > 10.5`). The selector's text keeps
    the literal as written (`Price * 1.1`, not `1.1m`).

### 104: A cursor is for stable paging; it covers grouped tables and joins (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 4, feature matrix, cursor gap. To build.
**Context:** a cursor table needs an order that ends in a unique key, and today that key comes only from the source
entity's default order (`ConfigureDefaultOrder<T>`) or the `uniqueKey` callback. So grouped tables, joins, unions,
row sets and blends are a 400 that says "page by number", with no reason given beyond that.
**Decision:**
1. A cursor's purpose is stable paging: no row repeated or skipped when data changes between pages, and one paging
   style for infinite scroll. It's offered wherever the engine can know a unique key, even where it reads no less
   than paging by number.
2. A grouped table can be paged by cursor. The group keys together are the unique key, appended to the order as the
   default order is for rows. The `after` condition applies to the grouped rows (after `having`).
3. A table with joins can be paged by cursor. The unique key is each joined source's key (its default order or the
   `uniqueKey` callback) in join order. A joined source without one is the same configuration error as a lone
   source without one.
4. Row sets and blends stay refused on purpose: they're read whole in memory and don't change between pages, so
   paging by number is already stable. The 400 says so.
5. Unions come later (a branch tag plus each branch's key): the 400 stays until then, as a ROADMAP item.
6. `Previous` / `Next` in a cursor table stays refused (the page has no rows before it).
**Considered:**
- **A cursor only where it reads less (single sources and joins):** a client's infinite scroll would have to switch
  paging styles as soon as a report groups.
**Consequence:** additive. Cursors issued today keep working (the fingerprint covers the order, which is unchanged
for per-row tables without joins).

**Settled in the build (2026-12-10, step 4g):**
7. A grouped cursor orders by the request's orders and then every key, through the keyset (so the order and the
   `after` condition place empty values the same way), and applies `after` to the groups after `having`. A key that
   can't be ordered (`UnsortableTypes`) is a 400 at `groupBy[i]`; a key filled in after reading is constant and left
   out.
8. `Keyset<T>` is built from order expressions as well as selectors, and sorts by its own keys; a selector order's
   fingerprint is unchanged, so cursors issued before still work.
9. A joined cursor reads the sides' keys (`ConfigureDefaultOrder`, or the primary key through the reader's
   `uniqueKey`), as a number-paged join does; a side with none is the lone source's `InvalidOperationException`,
   naming its type. Grouped joins need no side keys.
10. The 400s: a row set or blend says it's read whole and paging by number is already stable; a union says "not yet"
   (a Phase 6 item in the ROADMAP).

### 105: Trusted keyset paging; no trusted `let` or `Previous` / `Next` (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 4, feature matrix, trusted-layer gap. To build.
**Context:** the trusted extensions on `IQueryable` (`Where`, `WhereSearch`, `OrderBy`, `Paginate`, `GroupBy`,
`Having`, `SelectValues`, `Map`) lack three request features: `let`, `Previous` / `Next` and cursor paging.
**Decision:**
1. A trusted keyset method (working name `CursorPaginate`, with `CursorPaginateAsync` in the EF add-on) pages an
   `IQueryable<T>` by cursor and returns a `CursorPage<T>`. It takes the order itself (as `Paginate` takes the page),
   rather than reading it from an earlier `OrderBy`, and reuses `Keyset<T>`: the comparison over several keys, null
   ordering and the encoded cursor. The order must end in a unique field; trusted code is responsible for that, and
   the docs say so.
2. No trusted `let`: trusted code has C# variables, and `let` exists because a client can't send them.
3. No trusted `Previous` / `Next`: comparing a read row with its neighbor is a few lines of C# (no API for
   one-liners).
**Consequence:** additive. The query-shaper docs' trusted-layer section lists what has no trusted form and why.

**Settled in the build (2026-12-10, step 4g):**
4. `CursorPaginate(order, pageSize, after = null)` in `Steverzag.QueryShaper.Linq`, and `CursorPaginateAsync` in the
   EF add-on's same class as `PaginateAsync`. No `PageRequest` overload: a client's page is `page.Size` and
   `page.After`, one line.
5. The add-on can't see the core's internals, so the shared building block is public: `ForCursor(order, pageSize,
   after)` returns the existing `CursorQuery<T>`, as `TableQuery.ForPage` does for tables (working name).
6. Empty values sort last, fixed: the order and the cursor's comparison must agree, and there are no options here.
   The cursor's fingerprint is the shaper's for the same order, so the two read each other's cursors.
7. A wrong call is an argument error (an empty order, a page below 1, binary values); a cursor that isn't this
   order's is a `QueryRequestException` (path empty), since a client sent it.

### 106: Neighbors and in-memory functions in union branches and blend sides (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 4, feature matrix, the cells the docs left open.
To build.
**Context:** a union branch is parsed by the member filter alone, so `Previous`, `Next` and the app's in-memory
functions there are an "unknown function" 400, although they exist. A blend side reads through the full table path,
so its columns appear to accept both, untested; but a side has no order of its own, so a neighbor follows whatever
order it was read in.
**Decision:**
1. A union branch keeps refusing in-memory functions, `Previous` and `Next`; the 400 names the function and says to
   use it in the union's columns (which run after the branches are stacked and ordered).
2. A blend side refuses `Previous` and `Next`, with a 400 that says to use them in the blend's columns (ordered by
   the client). The app's other in-memory functions are allowed in a side: they read only their own row. Both get
   tests.
3. Confirmed: `Previous` / `Next` stay in columns only, also where everything runs in memory (row sets, the blend's
   top layer). A neighbor depends on which rows a filter keeps, so a neighbor in a filter would be circular; SQL
   refuses window functions in `WHERE` for the same reason. A client adds a column (`Revenue - Previous(Revenue)`)
   instead.
**Consequence:** a side column using `Previous` / `Next` becomes a 400 (it ran before, in an order nobody chose).
Branch errors change wording only.

**Settled in the build (2026-12-10, step 4g):**
4. A branch column that parses only with the in-memory functions is a 400 at it: "'Previous' is computed after the
   rows are read, and a branch's rows are read in the database. Use it in the union's columns, which are computed
   after the branches are stacked and ordered." The function named is the first in-memory one the column uses.
5. A side's neighbor column is found from the side's read plan (which columns read neighbor rows), so the 400 is at
   `dataSource.blend[i].columns.Name`, naming the column's text. `Format` and the parse family run in a side.

### 107: What the client chooses is read asynchronously (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 4, sync vs. async. To build.
**Context:** every core read has an EF async form and the reverse. But the sync forms that read named sources
throw `InvalidOperationException` (a 500) when the request reaches something read asynchronously: a row set (its
resolver is async), a blend (it reads its sides while planning) or a source with an async factory. The client
decides what a request reaches, so a client can make a working sync endpoint fail. A sync row-set resolver
overload was considered and set aside: the static case is already `ValueTask.FromResult(…)` (no API for one-liners),
and an endpoint would still fail or not depending on the key the client sends.
**Decision:**
1. When the client chooses what's read (a request's `dataSource`), only async forms exist. Removed: the sync
   `IQueryShaper.QueryTable(TableRequest, …)`, `QueryCursorTable(TableRequest, …)`, `Complete(TableDataSource, …)`,
   `CompleteWithInMemory(TableDataSource, …)` and `DescribeSource(TableDataSource, …)`; the sync extensions
   `Table(shaper, request)`, `CursorTable(shaper, request)` and `Validate(shaper, request)`. Their async forms stay.
2. When the app chooses (it passes its own `IQueryable<T>`, or a type), sync forms stay: `Query<T>`, `Page`,
   `CursorPage`, `Table<T>(source, request)`, `CursorTable<T>(source, request)`, `Validate<T>`,
   `Complete(Type, …)`, the trusted extensions, and the catalog reads (`DescribeSources`, `DescribeSource(name)`).
3. The "read it asynchronously" exceptions go away with the sync paths that threw them.
4. The static row-set case is documented: `(db, key, ct) => ValueTask.FromResult(…)` costs no wait and no
   allocation.
**Considered:**
- **A 400 on the sync path:** the client gets a sensible error, but a sync endpoint quietly supports less.
- **A sync row-set resolver overload:** see Context.
**Consequence:** breaking for apps calling the removed sync forms; the fix is the async form (and `await`). The
async forms' default interface implementations no longer delegate to sync ones.

### 108: QueryShaper builds generic selectors only; PropertySelectors keeps both forms (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 4, PropertySelectors generic vs. non-generic.
To build.
**Context:** a non-generic `PropertySelector` can be built directly: members and types are checked when built,
names (`:total`) can't be built, and overloads are resolved again then. Its original need inside QueryShaper
(grouped selects, `PropertySelector<IGrouping<K,T>>` couldn't resolve `Key`) went away with 023. The member filter
isn't a difference between the forms: only `filter.Parse<T>()` checks members, and a plain generic parse doesn't
either.
**Decision:**
1. PropertySelectors stays as it is, with both forms. The non-generic form is for types known only at runtime
   (build against an `Expression` parameter of a `System.Type`, no reflection). Its docs state the trade-off: checked
   when built, no names, and members filtered only through `Parse<T>` in either form.
2. QueryShaper builds generic selectors only. The request path already does (`ToGeneric<T>` / `filter.Parse<T>`).
   The one public exception, the trusted `OrderBy<T>(IQueryable<T>, PropertySelector, OrderDirection)`, takes a
   `PropertySelector<T>`; a string still converts implicitly, so calls read the same.
3. DTO fields that carry a selector (`FilterNode.Field`) and the JSON converter stay non-generic: they carry text and
   are converted before anything is built.
**Consequence:** breaking only for callers that pass an already-parsed non-generic selector to `OrderBy`
(`selector.ToGeneric<T>()` fixes it). No change in PropertySelectors beyond docs.

### 109: Naming pass (2026-12-09)
**Status:** accepted point by point (owner, 2026-12-09). Prerelease sprint, theme 4, naming. To build. Groups: A,
names from this sprint (unreleased); B, released working names; C, consistency across both libraries.
**Decision:**
1. **`MemberFilter` becomes `SelectorPolicy`.** Since 096 it rules members, functions and operators, carries extra
   members and names and the "can be null" hint, and is what `Parse<T>` checks against: "member" understates it, and
   "filter" clashes with QueryShaper's row `filters`. Follows: `SelectorPolicy.All`, `policy.Parse<T>(text)`,
   `QueryShaperOptions.SelectorPolicy`, `IQueryShaperFactory.Create(SelectorPolicy)`. `MemberContext`,
   `FunctionContext` and `MemberRulesBuilder<T>` keep their names. Rejected: `SelectorRules` (clashes with
   `MemberRulesBuilder`), `SelectorFilter` (keeps the clash), `SelectorGrammar` (suggests the syntax itself).
2. **Function rules are `ExceptFunctions` / `OnlyFunctions`** on `SelectorPolicy`, over `FunctionContext`, next to
   `Except` / `Only` for members. Operators go through them too, named by their symbol (`f.Name == "/"`), documented
   once; no `ExceptOperators`. Rejected: overloads of `Except` / `Only` (a lambda reading a property both contexts
   have doesn't compile without the parameter type), `HideFunctions` (mixes verbs with `Except`; `Hide<T>` already
   names members of `T`).
3. **`Replace` becomes `Override`** (`FunctionOptions.Override`, `[SelectorToken(Override = true)]`), with 096's
   meaning: the app's overloads win for the piped types they accept, and the built-in keeps the rest, as a C#
   override replaces its own signature. Still opt-in: a built-in's name registered without it is an error. Rejected:
   keeping `Replace` (promises the whole function), `OverridesBuiltIn` (longer; it only applies to built-ins).
   **Amended by 125 (same day):** the flag is removed; an app's function always shadows a built-in per piped type.
4. **`Store` stays** (099): `b.Store(name, preset, …)`, its builder, and `store` in source descriptions. It covers a
   database, an in-memory list or any `IQueryable` provider. A clash with an app's own `Store` entity stays in
   different namespaces. Rejected: `DataStore` (longer, generic), `Database` (a list isn't one), `Engine` /
   `QueryEngine` (sounds like part of QueryShaper), `Connection` (EF's word, suggests an open connection).
5. **Presets.** The type stays `ProviderPreset` (still a preset once the app adjusts it). Each provider package holds
   its presets in a static class of its own (`SqlitePresets.Default`, `SqlServerPresets.Default` with server
   variants beside it, the PostgreSQL one named after its package, point 6). The shaper's option is
   `o.ProviderPreset` (`o.Provider` read as picking EF's provider). **Amends 098.3–4:** `ProviderPresets.For(name)`
   is removed, since the base package can't see the provider packages; an app that picks its database at deploy time
   writes a `switch` over the packages it references. Rejected: `ProviderProfile`, `ProviderRules`.
6. **Provider packages are named by database**, as EF's own providers are: `Steverzag.QueryShaper.EntityFrameworkCore`
   plus `.Sqlite`, `.SqlServer` and `.PostgreSql` (not `.Npgsql`), with `SqlitePresets`, `SqlServerPresets` and
   `PostgreSqlPresets`. One provider per database is supported (098.6), so the name is unique; a second one would
   take a qualified suffix. Casing follows the .NET guidelines and our own types (`PostgreSql`, not Npgsql's
   `PostgreSQL`; NuGet IDs ignore case).
7. **`CursorPaginate` / `CursorPaginateAsync` stay** (105): `Page` → `Paginate` as `CursorPage` → `CursorPaginate`,
   listed next to `Paginate`. Rejected: `KeysetPaginate` (a second word for what the client calls a cursor),
   `PaginateAfter` (odd for the first page, which has no cursor).
8. **Released working names are kept** (group B): `IQueryShaper.Limits` / `QueryLimits`, `FunctionSet.Hint`,
   `SelectorMembers.AddUnavailable`, `SelectorMembers.WithMaxDepth`, `QueryShaperOptions.MaxDescribeDepth`,
   `TableQuery.ForPage` / `TablePageQuery`, `DataSourceKind`, `TextRow`, "in-memory" (`IInMemoryFunctionSelector`,
   `CompleteWithInMemory`) and `ToDateOnly()`. `Relevance()` isn't built; it's named when it is.
9. **The policy's `Apply` pair becomes `WithRules(rules)` / `WithRulesFromAssembly(assembly)`** (group C, after 086),
   next to `WithMembers` and `WithMaxDepth`: the policy is immutable and returns a new one. The other assembly scans
   keep their type's convention: the registry's `Register` / `RegisterAssembly`, the QueryShaper builder's
   `AddInMemoryFunction(s)` (every builder method is `Add…`).
10. **Cursor-table types follow their methods:** `TableCursorPage` becomes `CursorTablePage` and `TableCursorQuery`
    becomes `CursorTableQuery`, sorting next to `CursorTable` / `QueryCursorTable`. `PaginatedList<T>` stays: it's
    shared with `Paginate` and is a list; `Page<T>` would sit next to Razor's `Page` in endpoint files.
11. **The explorer:** `PropertiesExplorer<T>` becomes `MemberExplorer<T>`, `ExplorePropertiesTree(maxDepth, filter)`
    becomes `Explore(maxDepth, policy)`, `SelectorsMetaDataTree` becomes `MemberTree`, and its `Selectors` become
    `Members`: it lists custom members too, "MetaData" didn't match the `Metadata` namespace, and the nodes are members.
    It stays apart from QueryShaper's `Describe…`: the explorer lists what a path can reach, a description what a
    client may use.
**Consequence:** breaking renames, all before 1.0; `[Obsolete]` forwarders where a type isn't renamed (a renamed
type can't forward), and the upgrade notes list every one.

### 110: A preset reads its model from the context type (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 5, the setup path. To build.
**Context:** both demos open a DI scope in `Configure` only to get a `DbContext`'s model for `MappedOnly` and
`NavigationsOf` (Shapely Lens about 15 lines, Shapely Shop 8). 098 folds the three `Provider…` settings into one
preset; the model is what's left. Lens also applies the Sales preset to the Events database.
**Decision:**
1. `preset.MappedOnly<TDbContext>()` (EF add-on) records the context type; the add-on reads its model once from DI,
   on first use, as the demos do by hand. One database: `o.ProviderPreset = PostgreSqlPresets.Default.MappedOnly<AppDbContext>()`.
   Several: one preset per store (`b.Store("Sales", SqlServerPresets.Default.MappedOnly<SalesDbContext>(), …)`).
2. `NavigationsOf` folds into it: once a preset knows its model, joins follow that model's navigations. The separate
   option goes away.
3. `MappedOnly(model)` stays for apps that already hold a model (tests, compiled models).
4. The hook through which the core hands `IServiceProvider` to the add-on is settled in the build; the app writes no
   call for it.
**Consequence:** the scope-in-`Configure` pattern disappears from the docs and demos (demo changes go through their
own sessions). Breaking for `NavigationsOf`.
**Settled in the build (2026-12-10, step 3c):**
5. The hook (point 4) is `QueryPreset.AtStartup(Func<IServiceProvider, QueryPreset, QueryPreset> step)` (working
   name), public so the EF add-on uses it like any third party (118). `AddQueryShaper` registers a post-configure of
   `QueryShaperOptions` that runs the steps once, when the options are first built; a shaper given a preset whose steps
   never ran refuses to start.
6. `MappedOnly<TDbContext>()` reads the model through `IDbContextFactory<TDbContext>` when one is registered, else from
   a scoped `TDbContext`; neither registered is a startup error that says so.
7. Navigations live on the preset (`QueryPreset.Navigations`); `QueryShaperOptions.Navigations` and `NavigationsOf`
   are removed, and `MappedOnly` sets both the policy and the navigations from one model.
8. `MappedOnly` is on the preset only (099.6): `SelectorPolicy.MappedOnly` and the `DbContext` overloads are removed.
   The extension class is `ModelPresets`.

### 111: Namespaces for the sprint's new types (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 5, namespaces. To build with the types.
**Context:** 082 holds in the demos: a read endpoint needs only `Steverzag.QueryShaper`; completion and describe
endpoints add `Steverzag.PropertySelectors.Metadata` (UI tools, by design). A Lens endpoint's import of the EF
namespace is stale.
**Decision:** following 082, `SelectorPolicy` and `FunctionContext` go in PropertySelectors' root; `ProviderPreset`,
its building blocks, `MappedOnly<TDbContext>()` and every provider package's presets class in
`Steverzag.QueryShaper.EntityFrameworkCore` (one namespace whatever the database, as EF's providers share
`Microsoft.EntityFrameworkCore`); the `Store` builder in `Steverzag.QueryShaper.Configuration`; `CursorPaginate` /
`CursorPaginateAsync` in `Steverzag.QueryShaper.Linq`; `CursorTablePage` / `CursorTableQuery` stay in the root.

### 112: `PaginatedList<T>` carries its items in `Items` (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 5, demo helpers. To build.
**Context:** `PaginatedList<T>` implements `IReadOnlyList<T>`, so System.Text.Json writes it as a bare array and
drops `PageIndex`, `TotalCount` and the rest. Shapely Shop wrote `QueryPage<T>` and `ToResponse()` to get them back.
`CursorPage<T>` and `TablePage` are plain objects and serialize whole.
**Decision:**
1. `PaginatedList<T>` is no longer a list: its rows are in `Items` (`IReadOnlyList<T>`), like `CursorPage<T>`, and
   it serializes as `{ items, pageIndex, pageSize, totalCount, totalPages, hasPreviousPage, hasNextPage }` with no
   converter. The name stays (109.10); its "it's a list" reason no longer holds, the concept does.
2. `TablePage` gains `HasPreviousPage` / `HasNextPage`, matching `PaginatedList` field for field.
**Considered:** a JSON converter that writes the list as an object: the type would serialize unlike how it reads in
C#.
**Consequence:** breaking for code that enumerates or indexes the page (`page.Items` instead).

### 113: The function catalog through a policy; `IQueryShaper.Policy` (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 5, demo helpers. To build with 096.
**Context:** Shapely Shop lists the functions a UI offers per type with the static `FunctionCatalog.After(type)`.
Once 096 hides functions per provider, that list offers what the shaper refuses; completion and descriptions already
go through the policy. Filtering it by hand means building a `FunctionContext` per function and running the policy's
rules.
**Decision:**
1. `FunctionCatalog.After(Type pipedType, SelectorPolicy policy)` leaves out what the policy hides, as
   `MemberExplorer.Explore(maxDepth, policy)` does for members. Without a policy it lists the grammar, and the docs say
   so.
2. `IQueryShaper.Policy` exposes the shaper's `SelectorPolicy`, next to `Limits`: what this shaper accepts.
**Consequence:** additive.

### 114: The in-memory function set is public (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 5, demo helpers. To build.
**Context:** to mark in-memory functions in completion, Shapely Lens rebuilds the set from
`SelectorRegistry.Set<IInMemoryFunctionSelector>()`, importing `PropertySelectors.Registration` and
`QueryShaper.Extensibility` for a question the library answers internally (`InMemoryFunctions.Set`).
**Decision:** the set is public in QueryShaper's root as `QueryShaperFunctions.InMemory` (`f.Set ==
QueryShaperFunctions.InMemory`). No `IsInMemory()` extension on top (no API for one-liners).
**Consequence:** additive.

### 115: Contracts kept apart inside one package, ready to split (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 6, non-relational sources. To build.
**Context:** a non-relational source such as Elasticsearch is another provider, and QueryShaper shouldn't know which
provider runs a request. QueryShaper holds two layers: the contracts (requests, the filter tree, results,
descriptions, limits, exceptions), plain data and already source-neutral, and the engine that turns a request into
an `IQueryable`. A second engine would read the same contracts (grids map to a search DSL; grouped tables to
aggregations; joins and unions would be refused by its preset; blends would work if they read sides through the
engine). A `MediatR.Contracts`-style package now means another package to release with no second engine to need it.
**Decision:**
1. No `Abstractions` package and no new namespace now. A type moved to another assembly keeps its full name through
   `[TypeForwardedTo]`, so the namespace needn't change; a new one would break every `using` and undo 082's single
   `using`.
2. The contract types move into a `Contracts/` folder of `Steverzag.QueryShaper` (folders needn't match namespaces,
   082.7).
3. An architecture test fails if a contract type exposes an engine type (`IQueryable`, `Expression`, anything from
   EF) in a public member, or depends on a non-contract QueryShaper type. It stands in for the compile-time check a
   separate package would give.
4. "Contracts carry no engine types" is part of the 1.0 promise.
5. When a second engine exists: create `Steverzag.QueryShaper.Abstractions`, move `Contracts/` into it, forward each
   type from `Steverzag.QueryShaper`, and extract the engine interface from the two real engines (a store, 099, would
   carry an engine besides its preset). No user code changes.
**Considered:** the package now (another package to version and release); an `IQueryEngine` interface now (shaped by
one implementation, likely wrong).
**Consequence:** none for users.
**Settled in the build (owner, 2026-12-10, step 3a):**
6. `ConditionNode.Field` is a `string`, like `OrderParameters.Field` and every field of `TableRequest`; the engine
   parses it. A parsed `PropertySelector` exposes `Expression` (`PropertyAccess`). Rejected: allowing PropertySelectors
   types in contracts. Breaking.
7. `PaginatedList<T>.Create(IQueryable<T>, …)` is removed: a result doesn't read queries; `Paginate` does the same.
8. The descriptions keep `FunctionMatch` and `OperatorMatch` (PropertySelectors.Metadata): the grammar's catalog,
   shared by any engine. The architecture test allows these two by name and follows any other PropertySelectors type
   through its public members. Rejected: a QueryShaper-owned function description (breaking for describe consumers,
   duplicates the catalog).

### 116: The provider recipe: tests assert the preset, probes draft it (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 6, more EF providers. To build.
**Context:** adding a provider today takes a fixture, one test subclass per test class (about 26), presets in three
classes (one under 098), reading four probes' failures by hand, and editing 32 expectations that branch on a closed
`Provider` enum. The enum is what stops a third party from using the test kit (098.6): they can't add their provider
to it.
**Decision:**
1. Provider tests assert the promise against the fixture's preset, not a provider name: the request runs and returns
   the right rows, or the preset refuses it with a 400. Branches on `Provider` become preset lookups.
2. Genuine data quirks (SQL Server's datetime precision, for example) are properties the fixture declares. The
   `Provider` enum goes away.
3. The probes write a draft preset: what failed, in preset terms ("hide `AddDays` on `DateTimeOffset`", "`TimeSpan`
   unsortable"), instead of raw test failures.
4. The recipe is documented: a fixture, the probes, the preset from their draft, one test subclass per test class,
   the kit.
5. How the kit is published goes with versioning (theme 6, package layout).
**Consequence:** internal to the test project; the 32 branches are rewritten.
**Settled in the build (owner, 2026-12-10, step 3d):**
6. The fixture (`ProviderFixture`) declares `Name` (for report lines) and `Preset`; a test that depends on what the
   database can run reads the preset (`UnsortableTypes`, `UnsupportedConditions`, `Policy`).
7. Data quirks are virtual properties on the fixture, defaulting to the common behavior: `UtcOnlyTimestamps`,
   `DurationsWithinOneDay`, `ReadsDateLiteralColumns`, `FailsOnOverflow`, `ComparesComputedDecimals`, `NullsSortHigh`,
   `ComparesCase`, `FoldsNonAsciiCase`, and `OnCreatedAsync` for setup such as PostgreSQL's `unaccent` extension. The
   seeds take the quirks they need, not a provider.
8. What the interceptors cover today (decimal rounding, double rounding to digits, `DateTimeOffset` adds, date
   differences and their fallback SQL, accent folding SQL) are fixture properties too, until presets carry function
   rules (097); then they move into the preset. 116.3, the probes' draft preset, is built with those rules (step 4).
9. Every provider fact sits on the fixture, so a provider's test subclasses are empty: one file per provider holds the
   fixture and its subclasses (`tests/Steverzag.ProviderTests/SqliteTests.cs`). The checks that compare the three
   presets (`PresetConsistencyTests`) stay in the repository's test project, which references all three packages.

**Settled in the build (2026-12-10, step 4b):**
10. The gap properties of 8 are gone: the tests run through `fixture.Shaper`, a shaper with the fixture's preset, and
    count a selector as refused only on the function rule's error ("isn't available for"). `DateDifferenceSql` and
    `AccentFoldingSql` stay, as the SQL each preset's version is expected to write.
11. The draft (3) is `PresetDraftProviderTests`: it runs the probes without a preset and writes C# lines
    prefixed `DRAFT|<name>|`: `Only<T>(…)` with the members that pass on every column of each framework type,
    `ExceptFunctions(…)` per built-in and piped type that fails (a new `FunctionProbe`, which checks translation only),
    `UnsortableTypes` and `UnsupportedConditions`. It never fails; choosing a provider version (`RewriteBuiltIn`)
    over a refusal is the preset author's call. On the three supported databases, its output matches what their
    presets hide or rewrite.

### 117: The EF family versions in lockstep; the test kit is a package (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 6, package layout. Applies from 1.0.
**Decision:**
1. The EF base package and every provider package (`.Sqlite`, `.SqlServer`, `.PostgreSql`) share one version
   number, its major following EF Core's (037), as EF Core's own provider packages do. A preset fix for one provider
   releases the family with a patch. Lockstep is the number, not the day: a provider package can ship a major later
   when its EF provider does (Npgsql's usually follows EF by weeks).
2. The repository split stays as 039: PropertySelectors in one repository; QueryShaper and the whole EF family in
   the other.
3. The provider test kit (116) is published as `Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests`:
   the abstract xUnit test classes, the fixture base and the probes, versioned with the EF family, after EF Core's
   own `…Specification.Tests` packages.
**Settled in the build (owner, 2026-12-10, step 3d):**
4. The kit is in `src/` and packs like the family's packages: it references the EF base, `xunit.extensibility.core`
   and `xunit.assert`, and no provider or Testcontainers. Its namespaces are
   `Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests` (test classes) and `….Infrastructure` (fixture
   base, seed model, probes). Only the fixture base is documented; CS1591 is off for the test classes.

### 118: Provider packages are built on public API only (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 6, extension points. To build with 098.
**Context:** `InternalsVisibleTo` appears once, for PropertySelectors' own tests; the EF add-on is built on
QueryShaper's public API (`IQueryShaperPipeline`), so a third party could write it today. After 096–098 a provider
package also builds a preset, defines provider versions of built-ins, and verifies them.
**Decision:**
1. Our provider packages (`.Sqlite`, `.SqlServer`, `.PostgreSql`) use only the EF base's and the core's public API;
   never `InternalsVisibleTo`. Whatever they need that's internal becomes public, so a third party has it too. The
   architecture test (115) checks that no library grants `InternalsVisibleTo` to a provider package.
2. Provider versions of built-ins are defined with the same public registration API apps use (`FunctionSignature`,
   `FunctionOptions` with `Override`, 109.3), scoped to the preset instead of the global registry: one way to define
   a function, for an app or a provider.
3. The preset's building blocks are public (098.3); the published kit (117) verifies the result.
**Consequence:** additive; it fixes what "public building blocks" has to cover when 098 is built.
**Settled in the build (owner, 2026-12-10, step 3b), amending 098.1, 109.5 and 111:**
4. The preset type is in the core, in the root namespace: the shaper's options, stores (099), describing and
   completing read it without EF, and nothing in it is EF-specific (a policy, sets of types and conditions; later
   function rules, provider versions, accent folding, an overflow hook). Only the provider packages' presets classes
   stay in `Steverzag.QueryShaper.EntityFrameworkCore`.
5. The core doesn't say "provider": the type is `QueryPreset` and the option `QueryShaperOptions.QueryPreset` (working
   names). It holds `Policy`, `UnsortableTypes` and `UnsupportedConditions`; an app adjusts one with `with`.
6. `QueryShaperOptions.UnsortableTypes` and `UnsupportedConditions` are removed: what the database can't run is one
   setting (098.1). The app's own rules stay on `QueryShaperOptions.SelectorPolicy`; the shaper allows a member only if
   both allow it.
7. An architecture test checks that no library grants `InternalsVisibleTo` to a provider package (118.1).

### 119: Three kinds of error; failures caused by the data are a 400 (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 7, the error rule. To build with 098.
**Context:** the checked layer turns every request problem into `QueryRequestException` with a path; app mistakes
throw `InvalidOperationException` / `ArgumentException`; the trusted layer throws raw exceptions, its caller owning
its input. What still reaches a 500 depends on the data: only overflow is caught (`ValueOverflow`: SQLSTATE 22003,
SQL Server 8115 / 232). Division by zero is a 500 on SQL Server and PostgreSQL, `null` on SQLite, a 500 in memory on
`int` and `null` in in-memory columns; a date out of range (SQL Server 517, PostgreSQL 22008) is a 500.
**Decision:**
1. **The request's fault, found before running:** `QueryRequestException`, a 400 at the request's path (as today).
2. **The app's fault:** `InvalidOperationException` / `ArgumentException`, at startup wherever possible (as today).
3. **The data's fault while running:** a `QueryRequestException` (400) at the request level that names what failed
   on the data (overflow, division by zero, a date out of range) and lists the selectors that could cause it, as the
   overflow hint does. `ValueOverflow` becomes a general data-error guard; each preset's hook (098) recognizes its
   provider's codes, and in memory the matching .NET exceptions (`OverflowException`, `DivideByZeroException`, an
   `ArgumentOutOfRangeException` from date math) map the same way.
4. What's left as a 500 is a server problem (connection, timeout) or a provider without a preset (no promise, 098.3).
**Consequence:** the known data 500s become 400s; division by zero's own semantics are decided apart (120).
**Amended by 120 (same day):** division by zero gives `null` everywhere, so it never reaches this guard.

**Settled in the build (2026-12-10, step 4e):**
5. The kinds are `DataError` (`Overflow`, `DateOutOfRange`) and the preset's hook `QueryPreset.RecognizeDataError`
   (`Func<Exception, DataError?>`; names confirmed by the owner, with `IQueryShaperPipeline.DataErrorOf`), in the core: stores and in-memory reads use it, and nothing in it is
   EF's. The SQL standard's codes (`DbException.SqlState` `22003`, `22008`) and .NET's `OverflowException` are
   recognized without a hook; a hook is asked first, about the exception and each inner one.
6. .NET's date arithmetic is recognized by `ArgumentOutOfRangeException.ParamName` (`value`, `months`, `years`), the
   names `DateTime`, `DateTimeOffset` and `DateOnly` give: the BCL hides its throwing frames, so the stack can't tell.
7. The shaper answers through `IQueryShaperPipeline.DataErrorOf(exception)`, with a default implementation for a
   hand-written pipeline; the registered shaper asks its preset and its stores' presets. The EF add-on's readers wrap
   their reads in it (the former `ValueOverflow`). A date error lists the request's `Add…()` date functions, as an
   overflow lists the casts.
8. SQL Server's numbers (8115, 232, 220; 517 for a date) move into `SqlServerPresets.Default`'s hook, calling
   `SqlException` directly (098.5); the base add-on no longer matches type names. PostgreSQL's codes are the SQL
   standard's, so its preset needs no hook. SQLite gives `null` for a date past its range, and wraps or saturates
   numbers, so it rarely reaches the guard (`ProviderFixture.FailsOnDateOutOfRange` is `false` there).
9. A `let` value computed in memory (one that reads no rows) maps the same way, at its path (`let.far`).

### 120: Division by zero gives `null` everywhere (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 7. To build. Amends 119.3: division by zero is no
longer a data error.
**Context:** `x / 0` is `null` on SQLite and in in-memory columns, and fails the whole read on SQL Server,
PostgreSQL and in memory on `int`.
**Decision:**
1. A division (`/`) builds as `b == 0 ? null : a / b`, translated to a `CASE`; one zero row gives one empty
   cell, as a spreadsheet's `#DIV/0!` marks a cell without failing the sheet.
2. Its declared type is nullable (`decimal` → `decimal?`), under 102's rules: the value can be missing.
3. Same in every engine: SQLite, SQL Server, PostgreSQL, in memory and in-memory columns.
**Considered:** a 400 everywhere (after 119): types unchanged, but one zero row fails the whole report and every
author writes `If(Orders == 0, null, Revenue / Orders)`.
**Consequence:** breaking for declared types of divisions; a `CASE` per division in the SQL.

**Settled in the build (2026-12-10, step 4d):**
4. A division by a literal other than zero (`Quantity / 2`, `Price / 100`) has no guard and keeps its type: it can't
   divide by zero. A division by a zero literal (`Price / 0`) is guarded, and gives `null`.
5. There is no `%` in the grammar, so nothing else divides.
6. `DivisionProviderTests` in the kit holds each provider to it: `int`, `double` and `decimal` divided by a value
   that's zero on one row give `null` there and the in-memory values elsewhere, and `x / y == null` filters in SQL.

**Amended (owner, 2026-12-17, finding R33):**
7. In a request, `Sum` of a value that is always `null` is `0`, and `Min` and `Max` are `null`, with nothing read: what rows in memory give.
   Some databases refuse an aggregate of a bare `NULL`. The rule is the core's, since it's true of any source; a version per preset was
   considered. The app's own selectors (maps, default orders) don't have it. `Max(If(Flag, Id / 0, Id / 0))` and
   `Max(DateOnly("2000-01-01"))` still fail on SQL Server: after 1.0.

### 121: A client reads only messages the libraries wrote (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 7, message style. To build.
**Context:** the style is consistent (one or two sentences, what's wrong then what to do, names in single quotes,
paths like `filters[0].value`). Fifteen sites forward a wrapped exception's `Message`; most wrap our own
`SelectorParseException`, but some forward .NET's text (`FilteringExtensions`: `InvalidCastException`,
`FormatException`, `ArgumentException`; `RequestVariables`: also `InvalidOperationException`,
`ArithmeticException`), which can name an internal type or mean nothing to a client.
**Decision:**
1. A wrapped exception's `Message` reaches the client only when it's ours (`SelectorParseException`,
   `QueryRequestException`, or one of our internal types). Anything else gets a fixed message for its path ("This
   value can't be read as a date."), and stays in `InnerException` for logs, as a hidden member's reason does.
2. Our own throws of .NET types in value conversion (`InvalidCastException`, `FormatException` with our messages)
   become an internal exception type of ours, so the rule is a type check.
3. A test sends bad values of every kind (filters, `let`, cursors, casts) and checks no message carries a .NET
   type's full name or a framework phrase.
4. The style is written into both libraries' error docs: sentences, quoted names, paths.
**Consequence:** some 400 messages change wording; no shape change.

**Settled in the build (2026-12-10, step 4e):**
5. Ours are `SelectorParseException`, `QueryRequestException`, `FilterNotSupportedException`,
   `FilterConditionAndValueNotSupportedException`, the in-memory column error, and the internal `ValueCastException`,
   `ValueFormatException`, `ValueOverflowException` and `ValueArgumentException`, which derive from the .NET types
   they replace: `FilterValue`'s public casts still throw `InvalidCastException` and the rest.
6. The fixed messages: "This value can't be used with '{field}'." at a filter's `value`; "This value can't be
   computed." at a `let`, unless it's a data error (119.9).
7. The sweep found no .NET message reaching a client today; it found our own message printing a list's .NET type
   (`System.Collections.Generic.List`1[…]`), now "A list cannot be used for type int; use 'In' …". The JSON
   converter checks an empty group itself instead of forwarding `ArgumentException`'s "(Parameter 'Filters')".
8. `MessageLeakTests` sends 29 bad requests (filter values of every kind, `let`, casts, cursors) and checks no
   detail carries a .NET type name or a framework phrase.

### 122: Safe defaults for a public endpoint; blends are opt-in (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 8, guard rails. To build.
**Context:** the limits on what the database does (selector length 2,000 and depth 32, 50 filters, 100 list values,
10 orders, page 100, 5 group keys, 3 joins, relation depth 3, 10 branches, describe depth 5) are safe for a public
endpoint. What a request holds in server memory isn't: a blend row is a fixed slot type of about 1 KB, so the
defaults (4 sides of 50,000 rows, 100,000 blended rows) let one request hold some 250–300 MB.
**Decision:** these are defaults only; every one is a `QueryShaperOptions` property an app sets to any value, with
no ceiling (startup checks only that a value makes sense).
1. Blends are opt-in: `MaxBlendSides` defaults to 0 and a blend is a 400 ("This endpoint doesn't blend.") until the
   app sets it; 0 is a valid value. Row sets are already opt-in (`AddRowSets`).
2. When enabled, the in-memory defaults are 10,000 rows per side (`MaxBlendSideRows`) and 20,000 blended rows
   (`MaxBlendRows`), some 30–50 MB at worst.
3. The docs give the worst-case memory beside each in-memory limit.
4. `MaxAggregates` caps every table column, not just aggregates: it becomes `MaxColumns` (and in `QueryLimits`).
5. Command timeouts, rate limiting and request body size are ASP.NET's and EF's settings, listed in "What the
   libraries leave to you".
**Consequence:** breaking for apps that blend (they set `MaxBlendSides`) and for those that rely on the larger
defaults or on `MaxAggregates`.

**Settled in the build (2026-12-10, step 4f):**
6. Only the three blend options changed defaults; the row-set caps (`MaxRowSetRows` 50,000) stay, since a row set
   is already opt-in and a table reads it through one source. 4 is named as the usual `MaxBlendSides` in its docs.
7. The worst-case memory sits in the XML docs of `MaxBlendSideRows` (about 10 MB) and `MaxBlendRows` (about 20 MB),
   and in the blend section of `query-shaper.md`.
8. "Time, rate and size" is a row of "What the libraries leave to you": EF's `CommandTimeout`, ASP.NET's
   `AddRateLimiter`, Kestrel's `MaxRequestBodySize`.
9. The test helpers that blend opt in with `MaxBlendSides = 4`, as an app would. Shapely Lens blends, so it sets
   `MaxBlendSides` when it moves to this release (its own session).

### 123: Property-based tests for the parser and the request binder (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 8, fuzzing. To build.
**Context:** no test project uses property-based or fuzz testing; the parser has some 120 probe selectors (030),
the binder its example tests.
**Decision:**
1. CsCheck property tests (MIT, shrinks a failure to its smallest form), on invariants, not expected outputs.
2. **The parser:** random strings and grammar-shaped ones (real tokens, then mutated). It parses or throws
   `SelectorParseException` (never another exception or a stack overflow), within a time budget; what parses
   round-trips through `ToString()`; the generic and non-generic forms agree on validity.
3. **The binder and the shaper:** valid sample requests (grid, table, union, blend, cursor) mutated (wrong JSON
   types, huge or negative numbers, deep nesting, nulls, unknown fields). Binding gives the request or a
   `JsonException`; shaping gives a result or a `QueryRequestException`; every message passes 121's check; each case
   ends within its budget.
4. A few hundred cases per property in the normal run; a `Fuzz` category with many thousands before each release. A
   failing seed becomes a regular regression test.
**Considered:** coverage-guided fuzzing (SharpFuzz with libFuzzer) now: a separate harness and long runs; a later
item if the property tests keep finding bugs.
**Settled in the build (2026-12-10, step 5b):**
5. 2 is `ParserPropertyTests` (PropertySelectors tests, CsCheck 5.0.2) over a model with every scalar kind, a
   navigation and collections. Text comes from five generators: grammar-shaped (paths, literals, functions, operators,
   groups, nested to depth 3), the same with one edit (a token put in, a piece taken out or repeated, cut short), token
   soup, random characters, and deep text past the limits (3,000 parentheses, minus signs, pipes, operands). The time
   budget is one second a parse. A round trip compares `ToString()` written twice and the expressions built from both;
   a guard test checks that at least 15% of grammar-shaped text parses, so the round trips aren't empty. 300 cases a
   property in the normal run; the `Fuzz` category comes with 5c.
6. Sweeps of 100,000 cases a property found six bugs, fixed in the build, each now a regular test (4): a piped number
   with a signed exponent (`1E+30|Sign()`) recursed to the depth limit; a piped negative literal lost its parentheses
   in `ToString()`; `-(0)` was written `-0`, which reads back as `0`, so a minus before a number in parentheses now
   folds into it as one without parentheses does; a grouped literal piped in a condition was a parameter, not a
   constant (079.7); `(null)` piped in a condition threw `ArgumentNullException` (generic) or parsed (non-generic), and
   is refused; a division by a literal past `decimal` overflowed in the division-by-zero check (120).
**Settled in the build (2026-12-10, step 5c):**
7. 3 is `RequestPropertyTests` (QueryShaper tests): twelve valid requests (grid, cursor, table, grouped table, a named
   source, a union, a blend, cursor tables) mutated one to three times at the JSON level (a value replaced by one of
   the wrong types, extremes, long text, deep nesting, nulls; a property removed, renamed or added; an array item
   repeated; the text cut short), then bound and run on the SQLite test database through `SqlitePresets.Default`, as
   124's promise holds with a preset. Binding gives a request or a `JsonException`; running gives a result or a
   `QueryRequestException` that passes 121's check (`MessageLeakTests`' pattern), within five seconds. A test checks
   that each unmutated sample runs. About 45% of mutated requests bind.
8. The `Fuzz` category is a `[FuzzFact]` in each test project, skipped unless `FUZZ` is set:
   `$env:FUZZ=1; dotnet test --filter Category=Fuzz`. It runs the same properties with 100,000 cases (parser; 10,000
   for deep text) and 20,000 (requests). A failure becomes a regular test of the shrunk input, named for what it
   checks, rather than a replayed seed: the seed depends on the generators, which change.
9. The request sweeps found one bug, fixed: a filter or `having` condition with an empty `field` threw a
   `NullReferenceException`; it's a 400 ("The field can't be empty.", as a table order already said). The empty
   selector stays the root itself (the grammar's `empty` rule, frozen by 126); QueryShaper refuses it where a field
   is needed.

### 124: The trust model in one place; `MaxValueLength` (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 8, the trust model. To build (docs and one option).
**Context:** what the libraries promise about client input is spread over `query-shaper.md`'s Security section, the
"two layers" section, PropertySelectors' "What's left to you", and decisions 047, 060, 108, 119 and 121. The
Security section also says no option limits the length of a single filter value.
**Decision:**
1. A "Trust model" section opens Security in `query-shaper.md`; PropertySelectors' docs link to it and keep a short
   version for apps that use it alone. Four parts: who is trusted (app code and configuration, not anything in a
   request); what the libraries promise for client input (only what the policy allows is reachable on every path
   client input takes, a hidden member reads as missing, the guard rails hold, only the libraries' messages reach a
   client, with a preset a request runs right or is a 400); where the promise stops on purpose (the trusted layer
   and plain parses, row-level access and navigations, query cost, custom functions and `ConfigureSearch`
   expressions, HTTP); and a checklist for a public endpoint.
2. `QueryShaperOptions.MaxValueLength` (default 1,000 characters, configurable like every limit, 122) caps a single
   filter value, as `MaxSearchLength` caps `search`; it's in `QueryLimits` too.
**Consequence:** a filter value longer than 1,000 characters becomes a 400 unless the app raises the limit.

**Settled in the build (2026-12-10, step 4f):** 2 is built: a text value, and each text in a list on its own, is
checked where the list count is (`filters`, `having`, groups, union branches and blend sides alike), a 400 at the
`value`: "A value can be at most 1000 characters long, not 1001.". Numbers, dates and the rest aren't text, so they
aren't measured. The startup check wants at least 1. Part 1, the trust model section, goes with step 7.

### 125: An app's function shadows a built-in of the same name; no `Override` flag (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 9, grammar freeze. To build with 096. **Amends
109.3:** the `Override` flag (formerly `Replace`) is removed.
**Context:** 077.8 ships a new built-in name in a minor release; 109.3 made registering a built-in's name without
`Override` a startup error. Together, an app that registered `Median()` at 1.0 would fail at startup on the minor
that adds a built-in `Median()`.
**Decision:**
1. An app's function always shadows a built-in of the same name, for the piped types it accepts (096's rule); the
   built-in keeps the rest. No flag: `FunctionOptions.Override` and `[SelectorToken(Override = true)]` go away.
2. Completion and the catalog mark a shadowed built-in, so it isn't a surprise.
3. Adding a built-in can't break an app; 077.8 holds.
   The other startup errors that compare an app's names with built-ins follow: a function in a set (an in-memory
   function, 114) shadows a built-in of the same name instead of failing, and the "differs only by case" error applies
   among the app's own functions only (an app's `median` beside a later built-in `Median` both stay, each called by
   its exact name).
4. The grammar's other future space is already safe: text rejected today can gain a meaning later (032), so no more
   punctuation is reserved beyond `$` and `:`.
**Considered:** keeping `Override` with built-ins added after 1.0 yielding silently (two rules, each built-in
carrying its version); app functions under a prefix such as `app.Median()` (a grammar change; `.` after a name
navigates).
**Consequence:** an accidental clash is no longer an error; the catalog shows it.

### 126: Grammar 1.0 keeps both forms (2026-12-09)
**Status:** accepted (owner, 2026-12-09). Prerelease sprint, theme 9, grammar freeze.
**Context:** since 016 every function with a subject takes the piped form, and some keep a static form
(`Round(Price, 2)` ≡ `Price|Round(2)`). After 1.0 a kept form is kept for good.
**Decision:**
1. Both forms stay. The static form reads naturally for math and symmetric functions and is what spreadsheet users
   expect (`ROUND(x, 2)`); the parser tells them apart, and `PipedFormTests` checks they build the same expression.
2. Grammar 0.8 with the sprint's changes (101 `Round` away from zero, 103 numeric promotion, 120 division by zero,
   125 shadowing) ships as grammar 1.0 with PropertySelectors 1.0; later changes follow 032.
**Considered:** static forms only for symmetric operands (`Max`, `Pow`, `Concat`…): one way per subject, but it
breaks saved selectors and buys no clarity.

### 127: Caches are keyed by what the app defines, never by client text (2026-12-10)
**Status:** accepted (owner, 2026-12-10). Prerelease sprint, theme 10, performance. To build.
**Context:** a cache keyed by client text (a parsed selector, a built expression per `(type, text)`) can be filled by
a client sending endless distinct requests. An inventory of `src/` found no such cache: every key is a type, a
registration, a fixed name (the `UnionRow` slots) or a blend width bounded by `MaxBlendSides`. The one cache a client
reaches is EF Core's query cache, keyed by expression shape and bounded by EF; it stays small only while client
values go in as parameters (`ParameterHolder`, 079) and not as constants.
**Decision:**
1. The libraries cache only by keys the app defines: types, registrations, configuration. Nothing is keyed by client
   text or values, and 1.0 has no cache of parsed requests or plans. Parsing is cheap next to a database round trip;
   the benchmark baseline checks that, and if it doesn't hold, a bounded plan cache comes back as its own decision.
2. A test guards the parameters: the same request with different values gives the same SQL with parameters, not
   literals (or one entry in EF's query cache), so a value leaking in as a constant is caught.
3. Security and Performance document what is cached and why a client can't grow it.
**Considered:** a bounded LRU cache of parsed selectors and plans (eviction policy, memory, invalidation when the
configuration changes; no measured need yet).
**Consequence:** every request is parsed and bound again; EF's cache does the expensive part.
**Settled in the build (2026-12-10, step 5a):**
4. 2 is `ParameterProviderTests` in the kit, run on every provider: a request with two values gives the same SQL once
   the parameter declarations are taken out, and neither value appears in it. It covers grid requests (number,
   decimal, string, `Guid` and `In` filters, dates and times, nested groups, the search, a condition's literals, a
   literal variable), table requests (filters, columns and `having` with literals), table pages and cursors. A request
   the preset refuses (SQLite's `DateTimeOffset` comparisons) passes, since it sends no SQL.
5. Shapes that change with the value, on purpose: page 1 (no offset) and page 2 (offset equal to the size, one
   parameter in EF) are shapes of their own, from page 3 on one shape; literals outside a condition and function
   arguments stay constants (079.7), date literals (`DateTime("…")`) included, even inside a condition (kept by the
   owner, 2026-12-10: EF bounds its cache, and the rule stays one rule).

### 128: No AOT promise for 1.0; the limits are annotated (2026-12-10)
**Status:** accepted (owner, 2026-12-10). Prerelease sprint, theme 10, performance. To build.
**Context:** QueryShaper builds queries at run time from client text; EF Core's AOT path (precompiled queries) needs
queries known at compile time, so QueryShaper can't be AOT-compatible by design. PropertySelectors reflects over the
root type's members and calls `MakeGenericMethod` / `MakeGenericType` on types chosen at run time (`Sum<decimal>` over
a client's path), which native AOT can't do for value types it didn't see at compile time; `Compile()` falls back
to the interpreter under AOT and isn't the blocker.
**Decision:**
1. 1.0 promises no AOT support for either library; the docs say so. Supported: server apps on the JIT.
2. The limits are explicit: PropertySelectors' public entry points carry `[RequiresDynamicCode]` and
   `[RequiresUnreferencedCode]`, reflected type parameters carry `[DynamicallyAccessedMembers]`; QueryShaper's entry
   points carry the same. An app that trims or publishes AOT gets a warning at its call to our API, not a failure at
   run time.
3. AOT-friendly PropertySelectors (a source generator for known root types) stays a long-run item (section 3), not
   1.0.
**Considered:** `IsAotCompatible` with every warning fixed (not reachable without the generator); saying nothing
(apps find out at run time).
**Consequence:** trimming and AOT users see warnings up front; nothing changes for JIT apps.
**Settled in the build (2026-12-11, step 5d):**
4. An entry point is what an app can call before reaching any other annotated one. Class-level (constructors and static
   members): `SelectorExpressions`, `PropertySelectorExtensions`, `MemberExplorer<T>`, `FunctionCatalog`,
   `OperatorCatalog`, `SelectorRegistry`; `AddQueryShaper`'s class, `FilteringExtensions`, `OrderingExtensions`,
   `QueryableExtensions`, `Mapper`. Method-level: both `string` → selector conversions,
   `SelectorPolicy.WithRulesFromAssembly`, `CursorPaginate`, `ForCursor`, `CursorPaginateAsync`. Not annotated: the
   extensions on `IQueryShaper` (a shaper comes from `AddQueryShaper`, which warns) and `Paginate` (plain `Skip` /
   `Take`). `[DynamicallyAccessedMembers(PublicProperties | PublicFields)]` on the `T` of `PropertySelector<T>` and
   `MemberExplorer<T>`: an app's generic code that passes its own type parameter is asked to annotate it too.
5. The libraries keep the trim analyzer off (128's "considered": every internal warning fixed isn't reachable); the
   messages name decision 128. `TrimmingAnnotationTests` in both test suites hold the inventory, and `lab/TrimCheck`,
   an app with the trim and AOT analyzers on, shows IL2026 and IL3050 on each call. It stays out of the lab solution,
   so a solution build has no warnings.
6. The analyzer doesn't report a user-defined conversion, so `PropertySelector<Row> s = "Name"` doesn't warn though
   the operator is annotated. A selector does nothing until it's built, through `SelectorExpressions` or the shaper,
   which warn.

### 129: The shape of the docs for 1.0 (2026-12-10)
**Status:** accepted (owner, 2026-12-10). Prerelease sprint, theme 11, docs as a product. To build.
**Context:** `query-shaper.md` (~1,900 lines) and `property-selectors.md` (~1,200) grew release by release; tutorial,
reference, security and provider quirks are mixed in each.
**Decision:**
1. Package READMEs (NuGet): what the package does, the install, one example of 10–15 lines, links. Nothing more.
2. Per library, `docs/` splits into four kinds of page:
   - Getting started: zero to a first request in an ASP.NET app with EF.
   - Guides / recipes: the report builder (sources, unions, joins, blends), cursor paging, a public endpoint
     checklist, adding a provider, custom functions.
   - Reference: the grammar, the request JSON, options and limits with their defaults, functions per provider.
   - Concepts: the trust model and security (124), the kinds of error (119), what is cached (127).
3. Plain markdown in the repo for 1.0 (GitHub renders it); a docs site (DocFX / MkDocs) may come later and take the
   files unchanged.
**Considered:** keeping one guide per library (one page to search, but no path for a newcomer); a docs site for 1.0
(tooling to maintain before there are readers).
**Consequence:** the two guides are rewritten into the new pages; links into the old anchors break once.

### 130: The function reference is generated from the catalog (2026-12-10)
**Status:** accepted (owner, 2026-12-10). Prerelease sprint, theme 11, docs as a product. To build with 129.
**Context:** the function tables in the guides are written by hand and nothing checks them against the code;
`FunctionCatalog` already knows each function's name, category, piped types, arguments, signatures and null behavior.
**Decision:**
1. The functions reference page is generated: a small tool in `lab/` writes it from `FunctionCatalog.All`, one table
   per category (name, both forms, argument types, result type, null behavior).
2. A test generates the page in memory and fails when it differs from the committed file ("run the generator"), so
   the page is always current and a function change shows in the docs diff.
3. Provider support stays hand-written prose beside the generated table, linking to it: it lives in the presets and
   the provider tests (116) check it.
**Considered:** hand-written tables with a test that only checks every name appears (drift in signatures stays
unseen); generating at doc-site build time (no site for 1.0, 129).
**Consequence:** adding or changing a function means rerunning the generator; the test says so.
**Note (2026-12-11, owner):** amends 1: the generator lives in the PropertySelectors test project beside the staleness
test, not in `lab/`, so it moves with the library at the repository split (039); the page is
`docs/property-selectors/reference/functions.md`.

### 131: Changelogs per package, one "Moving to 1.0" guide, decisions as history (2026-12-10)
**Status:** accepted (owner, 2026-12-10). Prerelease sprint, theme 11, docs as a product. To build with 129.
**Context:** each package's `CHANGELOG.md` carries upgrade notes inline with every break. The sprint (096–130) is one
large break across three packages; a preview user going to 1.0 would piece it together from many entries.
**Decision:**
1. The changelogs stay, one per package, Keep a Changelog format: the release-by-release record.
2. One migration guide for all three packages, `docs/upgrading-to-1.0.md`: old → new tables for every rename and
   removal in the sprint, grouped by area (setup, requests, results, presets, grammar). Each changelog's 1.0 entry
   links to it instead of repeating it. Every later major gets the same kind of guide.
3. `decisions.md` and `ROADMAP.md` stay in the repo as design history, outside the reader's path (129); the Concepts
   pages link a decision only where the why helps (the trust model, division by zero).
**Considered:** upgrade notes only in the changelogs (scattered for a jump of several previews); one changelog for
the family (the packages version apart outside the EF family, 117).
**Consequence:** the sprint's builds collect their old → new rows into the guide as they land.

### 132: A preset can write client values of some types as constants; SQL Server does for decimal (2026-12-11)
**Status:** accepted (owner, 2026-12-11). Prerelease sprint, step 6d (expression trees). Amends 079.7 and 127 for the
types a policy names.
**Context:** a client value is an EF parameter (079.7, 127) and EF gives the parameter the store type of what it's
compared with. On SQL Server a decimal parameter is `decimal(18,2)`, from the column or EF's default for a computed
expression, so `Amount < 10.504` ran as `Amount < 10.50` and missed rows that memory, SQLite and PostgreSQL return.
The same holds for a filter value, a decimal `In` list, a cursor value, a union slot value and a double variable
compared with a decimal (converted in the SQL). The provider kit's new `DecimalLiteralProviderTests` showed it.
**Decision:**
1. `SelectorPolicy.InlineValuesOf(params Type[])` returns a policy that writes the client values of those types into
   the expression as constants, not parameters: literals in a condition, filter and having values, `In` lists, cursor
   values, union slot values and request variables. `InlinedTypes` reads them; `And` and every other policy method keep
   them. A nullable type counts as its underlying type.
2. Only the types in `SelectorPolicy.InlinableTypes` can be named; another is an `ArgumentException` when the policy is
   built. The list is `decimal` alone. A type joins it only with a provider probe in the kit that shows a parameter of
   that type changes the answer, and a line here. This keeps an app from inlining a common type such as `int` and losing
   query caching everywhere.
3. `SqlServerPresets.Default` inlines `decimal`. SQLite and PostgreSQL keep parameters (PostgreSQL's `numeric` has no
   default scale).
4. A numeric literal in a comparison takes the other side's type at parse, as in arithmetic (103.4): `Amount < 10.504`
   compares two decimals. Under the policy, a client double converted to an inlined decimal (`Amount < :d`) is
   converted before the query is built.
5. The trusted Linq APIs, which take no policy, keep parameters.
6. Cost: on SQL Server each distinct decimal value compiles its own query. The provider parameter tests skip the
   decimal cases where the preset inlines decimals.
**Considered:** a bool switch for decimals only (a second method per type later); a set with no allowlist (an app could
inline `int`); a flags enum of the allowed types (compile-time check, but the other policy methods take types);
leaving it to the app (each SQL Server app would hit the rounding first).
**Consequence:** other types whose parameters have a fixed precision (`datetime`/`datetime2(n)` and `real` on SQL
Server) aren't inlined; widening the kit's probe to them is the way to find out whether one should be. A `varchar`
column losing Unicode characters isn't fixed by a constant and stays out of this decision.

### 133: A condition field compared with true or false is the condition itself (2026-12-11)
**Status:** accepted (owner, 2026-12-11). Prerelease sprint, step 6g (database side). An exception to 127.2 for
condition fields.
**Context:** a filter on a condition field (`{ "field": "Fee > 50", "condition": "Equals", "value": true }`) compared
the condition with a bool parameter: `WHERE CASE WHEN [Fee] > @v THEN 1 ELSE 0 END = @p` on SQL Server,
`WHERE (Fee > @v) = @p` on PostgreSQL and SQLite. No database can use an index on `Fee` for that, so each such filter
scanned the table. The rest of the SQL read in 6g was already lean: counts without order or values, paging, cursor
predicates an index can seek, joins as joins, `UNION ALL`.
**Decision:**
1. When a filter's or a having's field is a non-nullable `bool` computed from an expression (a condition, a logical
   operator, a function such as `Text|Contains("x")`), and its condition is `Equals` or `NotEquals`, the predicate
   is the field itself (`Equals true`, `NotEquals false`) or its negation (`Equals false`, `NotEquals true`).
2. The true/false value is then part of the query's shape, not a parameter: a condition field compiles at most two
   queries. The values inside the condition (`50`) stay parameters (079.7).
3. A plain bool member (`Flag`) keeps its parameter: `[Flag] = @p` can already use an index. A nullable condition
   keeps it too: `NotEquals true` keeps the null rows, which `NOT (…)` would drop.
4. The provider kit's `AConditionField_IsThePredicateItself` checks the SQL equals the bare condition's (or its
   negation's) and the rows equal memory's.
**Considered:** keeping the parameter (every condition-field filter scans); a sargable form that keeps it
(`(cond AND @p = 1) OR (NOT cond AND @p = 0)`, which planners don't reliably split).
**Consequence:** found in 6g and left as is: group keys read back through a same-type cast (`CAST(RepId AS int)`, from
`GroupByKeys`' object slots, kept in 6e); a grouped cursor's position in `HAVING`, which the planners move to
`WHERE` (not checked against plans); a case-insensitive search's second `LIKE` on the lowered text, which a preset
could replace (`ILIKE` on PostgreSQL, nothing on a case-insensitive SQL Server collation).

### 134: Selectors the app writes in code are parsed under the preset of the store they read (2026-12-11)
**Status:** accepted (owner, 2026-12-11). Shapely Shop finding N22 against `0.16.0-preview`; closes 097.11's first
open point. Amends 097: a preset's versions of the built-ins reach every selector the shaper builds.
**Context:** 097 moved the provider fixes from EF interceptors, which rewrote every query, into the preset, which
rewrites a built-in when a selector is parsed under its policy. A client's selector is parsed under the request's
policy (the store's preset or the app-wide one, with the caller's rules). Selectors the app writes in code were not:
a map's `ForMember` selector is parsed and built at `AddMap`, before any preset exists, and default orders, fallback
orders and unique keys are parsed with no policy. So the same text built two expressions: the shop's
`ShipmentRow.DaysToShip` (`…|Round(1)`) ran `Math.Round` in .NET after EF read the raw value, while a filter on the
same text ran `round(::numeric)` in PostgreSQL. On 0.15 the interceptor had translated both.
**Decision:**
1. App-written selectors are parsed under the **preset's policy** of the store being read (the store's preset, or
   the app-wide `QueryPreset`; none means `SelectorPolicy.All`): its versions of the built-ins, its hidden members
   and functions, its "can be null" hints. The caller's rules (`o.SelectorPolicy`, `Create(policy)`) don't apply:
   the app's code is trusted, and a map that reads a member hidden from some callers works for all of them.
2. It covers a map's members (`ForMember` and same-name), default orders (`ConfigureDefaultOrder`), and the orders and
   unique keys an app passes per call (`fallbackOrder`, `uniqueKey`), wherever the shaper reads them.
3. (Amended by 150.) Which preset: in a store's shaper (a request on a store's source), the store's; elsewhere, the preset of the store
   whose sources read the type, when exactly one store does, and otherwise the app-wide `QueryPreset`. `IMapper`
   (injected) and `IQueryShaper.Map` follow the same rule, by the map's source type.
4. Maps and default orders are built once per preset and cached; `AddMap` still checks the types at registration.
   They are checked when the root shaper is created, with the other option checks (after the presets' startup steps,
   110.4): under each store's preset when the store has a source of the map's or order's type, and under the app-wide
   preset otherwise. A failure is an `InvalidOperationException` naming the map and member (or the order), the
   reason, and the store. Fallback orders and unique keys are parsed per call, under the same preset.
5. The trusted layer (`Steverzag.QueryShaper.Linq` on the app's own `IQueryable`) has no preset and is unchanged; an
   app that wants the preset's versions there parses with `preset.Policy.Parse<T>(text)`.
**Considered:** parsing under the request's full policy, the caller's rules included (one path for every selector, but
a per-caller policy would break maps for some callers, and nothing could be cached per request); applying only the
preset's rewrites, not its hides (a hidden function would still fail in EF, as a 500 on first use).
**Consequence:** built 2026-12-11: `Mapper` keeps each map's configuration and builds one expression per preset
(`MappingConfiguration.Build(policy)`); `DefaultOrderConfiguration.For<T>(policy)`; `AppOrders` re-parses an order's
text under a policy; `SourceCatalog.PresetOf(type, appPreset)`. Tests: `AppSelectorPresetTests` (core) and the kit's
`MapProviderTests` (a map's `Round` is in the SQL on SQLite, SQL Server and PostgreSQL). Found while testing: the
preset's version of `Round` evaluated in .NET (an in-memory source under a preset) rounds half to even on all three
presets, the cause of Lens finding R21. A map member or default order that reads something the preset hides
now stops startup where it used to run, a `[NotMapped]` property under `MappedOnly` included (EF ran such a map
member in .NET in the final projection); the app writes the computation as a selector or drops `MappedOnly` for that
type. 097.11's second point (aggregate argument types, 096.8) stays open.

### 135: A preset's versions apply only where the database runs them (2026-12-11)
**Status:** accepted (owner, 2026-12-11). Shapely Lens finding R21 against `0.16.0-preview`, and the in-memory case
found while building 134. Applies 099.2 to the app's own in-memory sources. To revisit (owner): how rounding half away
from zero, and built-ins like it, are kept equal across .NET and each database; see the ROADMAP note.
**Context:** each preset's `Round` drops `MidpointRounding.AwayFromZero`, since EF translates `Math.Round(x, d)` to
the database's `ROUND`, which rounds half away from zero on all three, but not the `AwayFromZero` form. The stripped
call still runs in .NET in two cases, where it rounds half to even: (a) a call that reads no row (`Round(2.5)`, a
rounded `let` value), which EF computes in .NET before translating, so `Round(2.5)` was 2 on SQL Server while
`Round(Amount)` of 2.5 was 3; (b) an in-memory source read through a shaper with a database preset
(`shaper.Query(list.AsQueryable(), request)`), where the whole query runs in .NET under the preset.
**Decision:**
1. A preset's rewrite of `Round` (and SQLite's decimal math as `double`) leaves a call alone when none of its
   arguments reads a row: it keeps the built-in, which EF computes in .NET with the built-in's result.
2. An in-memory source the app hands the shaper (`Provider is EnumerableQuery`), directly or as a named source, is
   read under the app's rules without any preset, as 099.2 already does for row sets and blends: no preset's
   versions, hidden members or functions, unsortable types or unsupported conditions. The caller's rules still apply
   to a client's selectors; maps and default orders on it are built with no preset (134's "none").
3. The kit checks per provider that `Round(2.5)`, a rounded `let` value and the filter `Round(2.5) == 3` give the
   built-in's result.
**Considered:** for (a), an away-from-zero form the databases translate (`Sign(x) * Floor(Abs(x) * 10^d + 0.5) /
10^d`), right in .NET too but a different SQL shape and `double` precision issues; for (b), documenting that a
database preset isn't for in-memory lists (it would stay wrong quietly).
**Consequence:** built 2026-12-11: each preset's rewrite checks `RowRead.In(call)` (a parameter anywhere in it);
`DefaultQueryShaper.InMemoryShaper(source)` gives a shaper on `_options.InMemory(_appPolicy)` for an `EnumerableQuery`
source, at each public entry point and for named sources (maps and default orders on it get no preset). Kit
`ColumnFreeRoundProviderTests`: all 18 fail on the three providers without the fix, SQLite included (its `double`
math dropped the argument too). Core tests that showed a preset on an in-memory list now use a database-like source
(`DatabaseLike.AsDatabase()`). An app that relied on a preset's hides or unsupported conditions over an in-memory list
loses them there; its own `SelectorPolicy` still applies.

### 136: `PaginatedList<T>` is renamed `Page<T>` (2026-12-11)
**Status:** accepted (owner, 2026-12-11). Shapely Shop's 1.0 wish against `0.16.0-preview`.
**Context:** since 1.0's results became plain values, `PaginatedList<T>` is no list: it holds `Items` and the counts.
Its neighbors are `CursorPage<T>` (from `CursorPage`) and `TablePage` (from `Table`).
**Decision:** the type is `Page<T>`, returned by `Page` and `PageAsync`; members and JSON are unchanged. No obsolete
alias (the class is sealed); the upgrade guide has the row. Decisions and changelogs before this one keep the old name.
**Considered:** keeping the name to 1.0 and renaming later (two names for a major version).
**Consequence:** built 2026-12-11: `Contracts/Results/Page.cs`; QueryShaper 1994 and provider tests 1592 pass.

### 137: With stores and no app-wide preset, every source needs a store with a preset (2026-12-11)
**Status:** accepted (owner, 2026-12-11). Shapely Lens's 1.0 wish against `0.16.0-preview`. Amends 099.
**Context:** a source registered outside every store, or in a store whose preset is null, falls back to
`QueryShaperOptions.QueryPreset`. An app with a store per database (Lens) sets none, so a source registered one line
too low got no rules: what its database's preset turns into a 400 reached the database, with no signal.
**Decision:** when stores exist and `QueryPreset` is null, the shaper doesn't start (`InvalidOperationException`, when
the root shaper is created) if a store has no preset ("The store 'X' has no preset…") or a source is in no store
("The source 'X' is in no store…"). A source meant to have no database rules goes in a store with `new QueryPreset()`.
An app with no stores, or with `QueryPreset` set, is unaffected: its outer sources use `QueryPreset`.
**Considered:** a compile-time form (a builder that has no `AddSource` once `Store` is called): it only stops chained
calls (the same builder takes separate statements) and would forbid the safe mix of `QueryPreset`'s outer sources with
a store for a second database; the configuration runs the same on every start, so the check fails on the first start,
in tests and CI. An option that requires stores (an API for one check).
**Consequence:** built 2026-12-11 in `CheckStores`; `StoreTests` (3 new; the store tests' helper now states
`QueryPreset = new QueryPreset()`). Lens's registration passes as it is.

### 138: `Round` is C#'s `Math.Round`; the database's `ROUND` is the database's (2026-12-11)
**Status:** accepted (owner, 2026-12-11). C# semantics review, point P1 with R1–R3. Reverses 101. Amends 135.
**Context:** 101 made `Round` round half away from zero in memory, so memory matched the databases' `ROUND`. That put
a database's behavior into PropertySelectors, a C# library with no providers, and made each preset strip
`MidpointRounding.AwayFromZero` again so EF could translate it, which broke where EF computes in .NET (R21).
**Frame (owner):** PropertySelectors' built-ins mean what C# means, except documented safety rules; a provider's
preset adapts them to its database, and the kit records where a database can't match
([csharp-semantics-review.md](csharp-semantics-review.md)).
**Decision:**
1. `Round` builds `Math.Round(x)` / `Math.Round(x, digits)`: half to even, as C#.
2. The presets don't emulate C# in SQL: `Round` on a column is the database's `ROUND`, half away from zero on SQLite,
   SQL Server and PostgreSQL, as with plain EF. Documented in the function notes; the kit asserts it at midpoints.
3. SQL Server's rewrite (`PlainRound`) is removed. PostgreSQL keeps rounding a `double` in `numeric` (it has no
   `round(double, int)`); SQLite keeps its decimal math in `double`.
4. A `Round` that reads no row is computed in .NET (135), so it gives C#'s result: `Round(2.5)` is 2 there.
5. An app that wants half away from zero in memory registers its own `Round`.
**Considered:** each preset rewriting `Round` to a half-to-even SQL expression (memory and SQL equal, at the cost of
bigger SQL and a C# emulation in every provider).
**Consequence:** built 2026-12-11. PropertySelectors 3114, QueryShaper 1996, provider tests 1592 pass. The kit's
midpoint test expects the databases' rule; `ColumnFreeRoundProviderTests` expects C#'s.

### 139: `CountDistinct` stays the grammar's own: distinct non-null values (2026-12-11)
**Status:** accepted (owner, 2026-12-11). C# semantics review, point P2.
**Context:** `CountDistinct` builds `Where(x != null).Distinct().Count()`. Under 138's frame it looked database-shaped,
since C#'s `Distinct().Count()` counts null as a value. A probe on SQLite, SQL Server and PostgreSQL (values [date,
date, null]) showed plain EF translating `Distinct().Count()` as `COUNT(*)` over `SELECT DISTINCT` (3, as C#) for a
whole table or per row over a navigation, but as `COUNT(DISTINCT x)` (2) over a group's rows, the shape of a grouped
report.
**Decision:** C# has no `CountDistinct`, so it's the grammar's own function and keeps its definition: distinct
non-null values, the same in memory and every shape on every database. The function notes say how it differs from
`Distinct().Count()`.
**Considered:** following `Distinct().Count()` (memory 3, SQL 3 or 2 by shape), with presets rewriting the grouped
shape to add the null (a C# emulation in SQL, declined for `Round` in 138).

### 140: `ToInt()` and `ToLong()` are C#'s cast; PostgreSQL's preset truncates first (2026-12-11)
**Status:** accepted (owner, 2026-12-11). C# semantics review, point P5.
**Context:** the casts built `(int)Math.Truncate(x)` for a `double` or `decimal`. C#'s cast already truncates; the
`Truncate` was there for PostgreSQL alone, whose cast rounds (`2.7::int` is 3). SQL Server and SQLite truncate.
**Decision:** PropertySelectors builds the plain checked cast. `PostgreSqlPresets` rewrites `ToInt` and `ToLong` on a
`double`, `float` or `decimal` to truncate first. No result changes in memory, on SQL Server or SQLite, or on
PostgreSQL through its preset; without the preset, PostgreSQL rounds. The kit compares casts through the preset.

### 141: A cast out of range stays an error: a correctness rule (2026-12-11)
**Status:** accepted (owner, 2026-12-11). C# semantics review, point P4.
**Context:** `ToInt()` and `ToLong()` build a checked cast, so a value out of range is an `OverflowException` in memory.
C#'s default explicit cast is unchecked: an integer wraps to a wrong number, a `double` saturates or is unspecified.
SQL Server and PostgreSQL fail with an overflow; SQLite returns the wide value, which EF fails to read.
**Decision:** the cast stays checked, C#'s `checked` form, documented as a grammar correctness rule: a cast never gives
a wrong value; out of range is an error, in memory and on every database. The review lists it apart from the safety
rules, which avoid failing on a row.

### 142: Division by zero gives null for `double` too (2026-12-11)
**Status:** accepted (owner, 2026-12-11). C# semantics review, point P6. Confirms 120.
**Context:** 120 makes a division by zero `null`. For `int` and `decimal` C# throws, so it's a safety rule. For `double`
C# gives `Infinity` or `NaN` without throwing, while SQL Server and PostgreSQL fail the query and SQLite gives `NULL`.
**Decision:** `double` keeps `null`, as a safety rule (one row doesn't fail the query): following C# would leave
memory alone with `Infinity`, need each preset to emulate it in SQL, and give a value System.Text.Json refuses by
default. The grammar reference says it covers `double` on purpose.

### 143: The casts not offered stay out of 1.0, explained in C# terms (2026-12-11)
**Status:** accepted (owner, 2026-12-11). C# semantics review, point P3. Closes the review.
**Context:** text → number, `double` → `decimal`, `double` → text, some date casts, `Guid`, `char` and enums were left
out because the databases disagree: a database reason inside PropertySelectors.
**Decision:** they stay out of 1.0: a function can be added later without a breaking change, one shipped can't be taken
back, and no app has asked. The function notes give the C# reason first (text → number throws on a bad row and reads
the culture; `double` → text depends on the format; a `DateTimeOffset`'s date depends on local or UTC) and keep the
database findings as why a preset would refuse each one if it's added.
**Consequence of the review (138–143):** PropertySelectors' built-ins mean what C# means, with documented exceptions:
safety rules (null propagation, empty aggregates, missing elements, division by zero for every type), a correctness
rule (checked casts) and the grammar's own functions (`CountDistinct`, `Greatest`/`Least`, `DiffMonths`/`DiffYears`).
Each preset adapts to its database; where a database's function means something else (`ROUND`), the function notes
say so and the kit asserts it.

### 144: Stores are required and bound to their context; sources and relations live in them (2026-12-12)
**Status:** accepted (owner, 2026-12-12); built 2026-12-15. Configuration rethink after the 0.17 reports. Amends 090, 099, 137
(and takes up the compile-time form 137 declined).
**Context:** a preset comes from `QueryShaperOptions.QueryPreset` or a store; sources and relations are registered by
name with a factory over the bound context, so a source can read another database than its store's, a relation can
target another store's source (a 400 at request time), and 137's checks run when the shaper is first created.
**Decision:**
1. Every named source is in a store. A store is bound to its context type through a selector from the bound context:
   `Store<TContext, TDb>(ctx => ctx.Sales, preset, s => …)` (shape: 10).
2. The store's name is optional and defaults to `TDb`'s type name (shown as is in descriptions and messages; name the
   store if clients see them). Two stores with the same `TDb` must be named.
3. The app-wide preset stays, as the default store: the one direct `IQueryable` reads use when they pick no store.
4. Direct reads pick a store with `InStore<TDb>()` or `InStore("name")`; the type form throws when more than one store
   uses `TDb`.
5. Source factories and relation lambdas receive only `db` (async factories `(db, ct)`). Request values (tenant,
   region) live on the `DbContext`, such as global query filters. Reading another database's ids before scoping (the
   async example in the docs) is no longer possible; the app sets them on the context or uses a blend. Additive later:
   a typed scope selected from the context, `(scope, db)`, or `(ctx, db, ct)` for async factories with an EF check
   that the returned query's provider is the store context's.
6. `AddSource(name, factory)` keeps chaining; `AddSource(name, factory, out var handle)` also gives a typed handle
   (carrying `TDb`). An async source's handle is another type, which relations don't accept.
7. Relations take a handle (they read through the target source, so its factory's filters apply) or a lambda
   `db => …` (a private target, not a named source; its scoping is the app's): `AddRelationMany` / `AddRelationOne`,
   two overloads each. A lambda target gets a neutral label (its row type) where descriptions name a target.
8. A relation applies to every source of its `TFrom` row type in its store.
9. Relation checks move to the builder: same database, target row type and synchronous target are compile-time; key
   types and names throw at registration, inside `AddQueryShaper` (the configuration class runs there). 137's checks
   and the cross-store relation reason go away.
**Considered:** handles only (every relation target public, more ceremony), lambdas only (no reuse of a source's
scoping), `(ctx, db)` factories (reopen the other databases), relations per source (repeated per source of a type).
**Consequence:** breaking configuration change: another preview before 1.0. Still lazy: `MappedOnly<TDb>()` (reads the
model from DI) and 134's selector checks, left to N24/R24.

**Signature settled (owner, 2026-12-15), before the build:**
10. The shape of 1, with every type argument inferred (checked with a compiled stub):
    ```csharp
    b.Store((ReportContext c) => c.Sales, SqlServerPresets.Default.MappedOnly<SalesDb>(), s => s
        .AddSource("Contacts", db => db.Contacts.Where(c => c.TenantId == db.TenantId), out var contacts)
        .AddSource("WebVisits", db => db.WebVisits, out var visits)
        .AddRelationMany("Visits", visits, (Contact c) => c.Id, v => v.ContactId)
        .AddRelationMany("Notes", db => db.Notes.Where(n => !n.Deleted), (Contact c) => c.Id, n => n.ContactId))
     .Store("Archive", (ReportContext c) => c.Archive, archivePreset, s => s
        .AddSource("OldContacts", db => db.Contacts));
    ```
    The name, when given, comes first. An app bound to its one `DbContext` writes `(AppDb db) => db`. `AddSource` and
    the relation methods leave `QueryShaperConfigurationBuilder` for `StoreBuilder<TDb>`. The handle is
    `SourceHandle<TDb, T>` (name confirmed by the owner).
11. A store's preset is required and not null; `new QueryPreset()` for no database rules. It replaces 137's check.
12. An async source gives no handle (amends 6): nothing would accept one. Additive later.
13. A handle from another store with the same `TDb` (a replica) compiles, so it throws at registration (completes 9).
14. A second store with the same name, given or defaulted, throws, also from another configuration class. An app that
    splits its configuration calls extension methods on `StoreBuilder<TDb>` from one `Store` block. Reopening a store
    would need a rule for presets or selectors that differ; additive later.

**Settled in the build (2026-12-15):**
15. A preset stays required (owner): omitted, it would mean no database rules with no signal (137's problem), and read
    as if it inherited `QueryPreset`.
16. A relation's name is unique per row type within its store, so two stores can repeat it. In another store it's a
    member that wasn't found, not a cross-store error.
17. `WithContext` gives access to every store that reads the bound context. When the context is itself a store's
    database (`Store((AppDb db) => db, …)`), that store is also the current one: the queries an endpoint passes itself
    get its preset and relations with nothing else to call (amends 3: `QueryPreset` applies when no store is picked).
    `InStore` is for when the context doesn't say which store: it holds several databases, two stores read it, or
    nothing is bound (the preset only, since relations need the context). A store picked with `InStore` stays picked
    when the shaper is bound again; one picked by binding is picked anew. `DescribeFields`, `Complete` and `Policy`
    follow the current store. (Owner, 2026-12-15: needing `InStore` after binding the store's own database, as first
    built, didn't feel right.)
18. The check that a relation, join or union reads one context stays at request time: a selector that returns the whole
    composite (`(ReportContext c) => c`) lets one store read two databases. A lambda target is named there by its row
    type ("Review rows").

### 145: The shaper's checks run when the host starts (2026-12-15)
**Status:** accepted (owner, 2026-12-15); built 2026-12-15. Settles N24/R24; completes 134 and 144.
**Context:** what needs the final options or the app's services (limits, startup steps such as `MappedOnly<TDb>()`, 134's
map and default order checks, `ignoreAccents`) was checked when the shaper was first resolved. In ASP.NET the app
started, `/health` was 200, and every shaper request was a 500. Both demos reported it.
**Decision:**
1. `AddQueryShaper` registers the checks with `ValidateOnStart`, so a generic host fails in `StartAsync`, before its
   hosted services (the web server included) start. The app calls nothing; no new package or public API.
2. All of them run there, in one place: the host start creates the `IQueryShaperFactory` singleton, whose constructor
   runs them. It validates an internal options type rather than `QueryShaperOptions`: `ValidateOnStart` reads
   `IOptionsMonitor`, a different instance from the `IOptions` the shaper uses, so presets would start twice.
3. Exceptions and messages don't change: an `InvalidOperationException` that names the culprit.
4. With no host, they run at the first resolve, as before; documented.
5. What throws inside `AddQueryShaper` (names, relation keys, invalid maps) stays there.

**Considered:** running the checks that need no services at the end of `AddQueryShaper` (the roadmap's proposal): it can
be called again and a later configuration of a type wins, so it could refuse a map the next call replaces, and the
options aren't final there. An opt-out: an app that starts with a broken shaper is the complaint.
**Consequence:** a behavior change. The EF model of `MappedOnly<TDb>()` is built at host start: a slower start and a
faster first request.

### 146: `Round`'s digits are C#'s range, everywhere (2026-12-15)
**Status:** accepted (owner, 2026-12-15); built 2026-12-15. Settles N25; follows 138.
**Context:** .NET takes 0 to 28 digits for a `decimal` and 0 to 15 for a `double`, and throws
`ArgumentOutOfRangeException` past them: a 500 from a row set, a blend or a literal. The databases accept other ranges, so
`Subtotal|Round(-1)` worked in SQL and nowhere else.
**Decision:**
1. Digits written as a number must be in C#'s range for the value's type, whatever runs the selector. Out of range is a
   `SelectorParseException` (a 400 in QueryShaper) that names the range and the type.
2. `Round(-1)` is rejected on a database too (owner). `(Price / 10)|Round() * 10` rounds to tens.
3. The generic form checks when it parses. The non-generic form, which doesn't know the value's type then, checks when
   the expression is built, with the same message, like its type errors.
4. The digits stay any selector that gives an integer, a member or a computed value (owner): `Round(Price, Digits)`.
   Their value is known only when they run. Out of range in .NET, they're a data error (119), `DataError.DigitsOutOfRange`
   (name confirmed by the owner): the EF readers give a 400 that lists the request's `Round()` calls, a `let` value one at
   its path, and row sets and blends one at the column. A database applies its own rule.

**Considered:** only written digits (simpler, but rejects a column of digits, valid today); `DataError.Overflow` for 4 (its
message blames casts, the shop's complaint).

### 147: A hidden member is named as hidden to the app, never to a client (2026-12-15)
**Status:** accepted (owner, 2026-12-15); built 2026-12-15. Settles N26.
**Context:** a member the policy hides reads "was not found", with "is not allowed" only in the innermost exception, so a
client can't tell a hidden member from a misspelled one (Lens counts on it). The shop met the same text in the startup
error of its own map (134), where it misleads: the property is there.
**Decision:**
1. A client's error doesn't change: "was not found", the same as for a misspelled name.
2. The selectors the app writes (maps, default orders, fallback orders, unique keys) are parsed under the preset alone,
   and their `InvalidOperationException` gives the reason: "Property 'Price' on 'Product' is not allowed. The preset hides
   it." Only the app's code and logs see it.

### 148: An app's own functions: one C# lambda per type, and a preset's override where a database differs (2026-12-16)
**Status:** accepted in discussion (owner, 2026-12-16); built 2026-12-16. `OverrideFunction` confirmed by the owner.
Parts: the function and the policy that carries it, in PropertySelectors (`SelectorPolicy.WithFunctions`); `AddFunction` in QueryShaper;
`OverrideFunction` on the policy and the preset (was `WithVersion`, which said too little: owner).
Settles Lens's rounding ask. Amends 097 (a rewrite is no longer only for a built-in) and corrects 138.5.
**Context:** an app's function is a signature table in the static `SelectorRegistry`. It has one body for every database,
since presets rewrite built-ins only. 138.5 tells an app that wants half away from zero to register its own `Round`, but
a probe on 2026-12-16 (plain EF; SQLite, SQL Server, PostgreSQL) showed `Math.Round(x, d, AwayFromZero)` failing to
translate in a filter or a group key on all three; as an output column, EF computes it in .NET. Neither demo has a
function that runs in SQL, so no app has tried this path.
**Principle (owner):** a function is declared once and works everywhere in QueryShaper. A preset overrides it only where
its database needs something else, and no app has to write one.

```csharp
public static readonly SelectorFunction RoundAway = SelectorFunction
    .Define("RoundAway", (decimal value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero))
    .Overload((double value, int digits) => Math.Round(value, digits, MidpointRounding.AwayFromZero));

b.AddFunction(RoundAway);
b.Store((AppDb db) => db,
    SqlServerPresets.Default.OverrideFunction(RoundAway, (decimal value, int digits) => Math.Round(value, digits)),
    s => …);
```

**Decision:**
1. **Definition.** A function is a name and one lambda per overload, typed by its parameters; the lambdas are its meaning.
   The type lives in PropertySelectors.
2. **Which overload.** An exact match of the argument types; otherwise the one C#'s implicit conversions reach (`int` to
   `decimal` or `double`, never `double` to `decimal`); `double` when both fit, as for the built-in math. A number written in the selector also fits a `decimal`, as it adapts beside one
   in arithmetic (owner): `Price|Percent(12.5)`. A `double` property doesn't. When none fits,
   a built-in of that name takes the call (125), or it's a parse error that names the accepted types.
3. **Nulls.** Parameters are written as plain types, and a null argument gives null. An overload that handles null itself
   declares a nullable parameter. Only value types can (`decimal?`): a lambda keeps no nullable annotation, so it can't
   tell `string?` from `string`. The first parameter is nullable in every overload or in none.
4. **Registration.** `AddFunction` in QueryShaper's configuration, beside `AddInMemoryFunction`. The function belongs to
   the shaper, not to the static registry, and is available in every store, source and request position, in the app's own
   selectors (maps, default orders, search), and in describe and completion. `SelectorRegistry` stays for apps that use
   PropertySelectors alone. Functions are added before the maps, default orders and searches that call them, which are
   checked when they're registered; `ForMember` takes the selector's text, so it can be parsed with the functions. Maps
   and default orders can call a function `o.SelectorPolicy` hides from clients; a search skips a lookup that does (060).
5. **A preset's override.** `OverrideFunction` replaces one overload, matched by the lambda's parameter types. With no override,
   the overload's own lambda is used. Stores on the same engine may differ, as each carries its preset.
6. **Where an override applies.** Only to a call that reads a row of that store's source. In memory (lists, row sets,
   blends), and in a call that reads no row, which EF computes in .NET (135), it's the function's own lambda.
7. **Setup mistakes.** An override that matches no overload, or returns another type, throws when the preset is built. A
   different function of a name already added, or an in-memory function's name, throws in `AddFunction`; the same one again
   does nothing. An override of a function that wasn't added fails with the startup checks (145).
8. **Exposure.** An added function is open to clients, as built-ins are, unless `o.SelectorPolicy` or a store's preset
   hides it. A preset hides one its database can't run.
9. **Tables stay** for what a lambda can't say: functions over collections, over any type, or with any number of arguments.
10. **Rounding.** `Round` stays C#'s (138). An app that wants half away from zero defines its own `Round`, with an override
    per database. The advice in the function notes, the upgrade guide and the changelog is corrected.

**Limits:**
- A lambda, or an override, can use only what EF translates, `EF.Functions` included. A SQL function EF doesn't know must
  still be mapped in EF.
- A `Round` defined only for `decimal` also takes an `int` (point 2), and its result is then a `decimal`.
- Nothing checks that a database can run a function: one that needs an override and has none fails when a filter uses it.
  Left out of 1.0 (owner): a function doesn't always run on a database.

**Rounding digits (owner, 2026-12-16):** in a row set or a blend, digits out of range in an app's own rounding are a 400 at the
column, as for the built-in (146): the check knows `Math.Round` and `decimal.Round`, with a rounding mode too. Nothing else is
checked: on a database its own rule applies, written digits included. Declaring a parameter's range was considered, and can
be added later.

**Considered:**
- `WithVersion` as the name: it doesn't say what it does (owner).
- Opening `RewriteBuiltIn` to the app's functions: the rewrite must take the built expression apart.
- The function listing its body per database: it must know the databases, and two stores on one engine can't differ.
- EF's `HasDbFunction` as the way to vary by database: ties the function to each `DbContext` (owner).
- A typed object per overload: the compiler would check an override's types, but one function becomes several variables.
- A generic-math lambda: EF can't translate it.
- For rounding alone: presets that strip `AwayFromZero` from a rewritten built-in, or a switch; this covers it and more.

### 149: A query that ran with no preset says so when it fails (2026-12-16)
**Status:** accepted (owner, 2026-12-16); built 2026-12-16. Settles N28; keeps 144.17.
**Context:** with the preset on the store and no `o.QueryPreset`, an endpoint's own query on an unbound shaper has no
database rules and nothing says so. The shop's 96 tests passed, and one selector was a 500.
**Decision:**
1. The preset is the one the app picks: the current store's (`WithContext`, `InStore`), otherwise `o.QueryPreset`. A row type
   picks nothing.
2. When EF Core can't translate an endpoint's query, no preset was in effect and a store has a source of its rows, the async
   readers add a hint to the message that names the store and how to pick it. The exception keeps its type
   (`InvalidOperationException`, `NotSupportedException`), with the original inside. It stays a 500: the client did nothing wrong.
3. `new QueryPreset()` counts as a preset: the app said it wants no rules.
4. The shaper answers through `IQueryShaperPipeline.PresetHint(rowType)`, which returns null by default.

**Considered:** taking the preset of the only store that has a source of the row type. Built, then reverted (owner, 2026-12-16):
rules chosen out of sight, which change when another store adds that type, and which override an `o.QueryPreset` set on
purpose. A startup warning (a new logging dependency, and noise for an app that only names sources). Refusing to start without
`o.QueryPreset` (a line those apps don't need).
**Open, closed by 150:** maps and default orders still took the preset of their type's only store when none was picked (134).

### 150: One rule picks the preset, for the client's selectors and the app's (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Amends 134.3; completes 149.1.
**Context:** in no store, a client's selectors used `o.QueryPreset`, but a map or default order used the preset of the only store with a
source of its type. One query could mix two presets, `o.QueryPreset` was ignored there, and adding a second store changed it silently.
**Decision:**
1. The preset is the current store's (`WithContext`, `InStore`), otherwise `o.QueryPreset`, for every selector of a query: the
   client's, maps, default orders, fallback orders and unique keys. The use of a preset is always explicit (owner).
2. `IMapper` is in no store, so it uses `o.QueryPreset`.
3. Startup checks stay as they were: a type in stores under each of those stores' presets, any other under `o.QueryPreset`. Checking
   the first under `o.QueryPreset` too would stop an app with two databases whose map is only used in its own store; it fails when used.

**Considered:** documenting the old rule; throwing when no store is picked (it rejects apps that only need `o.QueryPreset`).

### 151: In memory, a value one row can't give is what the databases agree on, or a 400 (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Settles R34. Extends 119.
**Context:** on an upload or a blend, `Name|Substring(0, 12)` with one shorter name was a 500 for the whole report. SQLite, SQL Server and
PostgreSQL return the text there is.
**Decision:**
1. Over rows QueryShaper reads in memory (row sets, a blend's top layer), where the three databases agree on a result, it's the result:
   `Substring` past the end, a null argument, `Replace` of an empty text, `Contains` and its kind of `null`.
2. Where they don't, or fail, it's a 400 at the part that has it: a negative start or length, a date or a number out of range. `IndexOf` of
   `null` too, as its type can't hold the `null` a database gives.
3. PropertySelectors on its own keeps C#'s behavior (138), and so does a list an app passes itself.
4. `DataError.InvalidArgument`: a value a function can't take, on a database. SQLSTATE `22011`, `2201E`, `2201F`; SQL Server's 537 and 3623.
**Considered:** a 400 for a short text (closer to C#, but one name still blocks a report that works on a database).

### 152: A date filter value is sent as the kind its field takes (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Settles N35.
**Context:** PostgreSQL has a timestamp with a time zone and one without, and Npgsql refuses a `DateTime` of the other's kind. A client
had to know which form (`Z` or not) each field wants, and the wrong one was a 500. SQL Server and SQLite take both.
**Decision:**
1. `QueryPreset.DateTimeKindOf` says which kind a field is compared with, and the core converts the value. A value with `Z` or an offset
   is converted to UTC; one with neither is read as UTC there. The core names no database.
2. PostgreSQL's preset answers for computed fields (`.Date`, `UtcDateTime`, `Now()`, `Max(…)`), and for columns from the model `MappedOnly`
   reads. A field it doesn't know gets the value as written, as before.
   `MappedOnly` gives the model to a public `IDateTimeKinds`, so another provider package can do the same.
3. The library guesses no time zone. A user's own day is two moments with offsets, which the client sends (documented).
**Limits:** a union's own filters still need the form its columns take (`Z` on a `timestamptz`), and so does a date written in a selector
(`DateTime("2026-01-01T00:00:00Z")`).
**Considered:** a 400 that names the form to send (the client still has to know each field's); the server's time zone (a hidden choice).

### 153: `Max` and `Min` of a `bool` run on every database (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Settles R35.
**Context:** `Max(IsGift)` asks whether any is a gift, `Min(IsGift)` whether all are. SQLite and memory answer; SQL Server and PostgreSQL have no
such aggregate, so it was a 500. PostgreSQL has none for a `Guid` either.
**Decision:**
1. The SQL Server and PostgreSQL presets run it over 1 and 0 and cast the result back. A `null` is skipped and no rows give `null`, as in memory.
2. `Max` and `Min` of a `Guid` are a 400 on PostgreSQL: the highest id means little, and a cast to text would be a hidden cost.
3. The preset refuses it from the rewrite, with a `SelectorParseException`: a function rule sees the rows `Max` works on, not its argument.
**Considered:** a 400 that says to write `Max(If(IsGift, 1, 0)) == 1` (a question SQLite and uploads answer would fail on the other two).

### 154: A whole number that overflows in memory is a 400 (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Extends 151.
**Context:** `Number * 2000000000` fails on SQL Server and PostgreSQL (a 400), but on an upload or a blend C# wraps it around, and the
report shows a wrong number with no sign of it.
**Decision:**
1. Over rows QueryShaper reads in memory, `+`, `-`, `*` and unary `-` on `int`, `long`, `uint` and `ulong` are checked: a 400 at the part that has it.
2. So is a value QueryShaper computes itself before the query: a column, a key or a `let` made only of literals, on any source.
3. PropertySelectors on its own, and a list an app passes itself, keep C#'s behavior (138, 151.3).
**Limit:** literals inside a value a database computes (`Number + 2000000000 * 2`) are computed by EF, in C#, and still wrap.

### 155: A filter reads `.DateTime` of a `DateTimeOffset` as `UtcDateTime` on PostgreSQL (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Settles N37; amends 152.
**Context:** 152 gives each field's value one kind. EF sends `AtOffset.DateTime` as a `timestamp` on its own and as a `timestamptz` inside `Max`,
`If` or `AddDays`, so no kind fits both, and 0.19.1 made those filters a 500.
**Decision:**
1. `QueryPreset.ComparableDateTime` gives the form of a field to compare with a value; the core asks it before `DateTimeKindOf`. Filters,
   `having` and cursors use it. Columns, keys and other orders keep the field as written. Rows in memory have no preset, so nothing changes there.
2. PostgreSQL's preset answers `UtcDateTime`: the same moment there, since a `timestamptz` is read in UTC, and always a `timestamptz`.
3. Next to a `timestamp` (a column, `.Date` of a `DateTimeOffset`, `Now()`) or a date of unknown kind, the field stays as written: Npgsql refuses to mix
   the two, and those filters worked.
4. `IDateTimeKinds.Comparable` does it with the model's columns, and returns the field itself by default.
5. A cursor (N41) sorts by, stores and compares that same form. Changing only the comparison skips rows when the session's time zone isn't UTC,
   since PostgreSQL then casts `.DateTime` through that zone.
**Limits:** an aggregate that mixes the two (`Max(If(Paid, ShippedAt.DateTime, PlainColumn))`) is still a 500.

### 156: A column or key of a `DateTimeOffset`'s date is a UTC `DateTime` on PostgreSQL (2026-12-17)
**Status:** accepted (owner, 2026-12-17); built 2026-12-17. Settles N42; amends 155.1.
**Context:** EF casts `.DateTime` of a nullable `DateTimeOffset`, or one inside `Max` or `First()`, back to `timestamptz` through the session's time
zone, so a column or key showed it off by that zone's offset when the session wasn't in UTC, with no error. `UtcDateTime` alone came back as a
`DateTimeOffset`, in a column typed `DateTime`.
**Decision:**
1. Columns, group keys and union columns use `ComparableDateTime` too. Other orders keep the field as written: the offset moves every row alike.
2. PostgreSQL's preset reads `.DateTime` and `UtcDateTime` of a `DateTimeOffset` as `UtcDateTime` through a `DateTime?`: EF then reads the
   `timestamptz` as a UTC `DateTime`, with no cast through the session's zone.
3. So every such column or key is a UTC `DateTime` (JSON with `Z`), required or nullable. A required `.DateTime` had no `Z`, and `UtcDateTime`
   was a `DateTimeOffset`. Predicting where EF casts, to keep those, is what caused the bug.
**Limits:** next to a `timestamp` (155.3) the field stays as written, so `Max(If(Paid, ShippedAt.DateTime, PlainColumn))` is still off in another
zone. `ShippedAt.DateTime|Coalesce(CreatedAt)`, with `CreatedAt` a `timestamptz` `DateTime`, is right but comes back as a `DateTimeOffset`.

### 157: A real number computed in C# that is `NaN` or infinite is a 400 (2026-12-18)
**Status:** accepted (owner, 2026-12-18); built 2026-12-18. Settles N38; extends 154, keeps 142.
**Context:** `Sqrt` of a negative, `Log` of zero, `Exp(1000)` or `x * 1e308` give `NaN` or infinity in C#, which System.Text.Json refuses: a
500 in the app. On an upload or a blend that's every such value; on any source, a value of literals only (`Sqrt(-1)`), which QueryShaper
computes itself, and which SQL Server also refuses as a parameter. SQL Server and PostgreSQL fail the same functions with an error a read
already turns into a 400.
**Decision:**
1. Where 154 checks whole numbers, a `double` or `float` computed from finite values is checked too: `+`, `-`, `*`, `/`, each `Math` function,
   `Sum` and `Average`. A 400 at the part that has it: `DataError.InvalidArgument` for `NaN`, the logarithm of zero and zero to a negative
   power (as PostgreSQL), `DataError.Overflow` for any other infinity.
2. `NaN` or infinity already in the data (a row set's `"NaN"`) is read as it is: the app writes it, or not.
3. A `let` of literals only is checked as a column is, so its messages are a column's (`Round(2.5, 50 + 49)` names the digits).
4. SQL Server's preset recognizes its divide-by-zero error (8134), which `Pow(0, -1)` raises, as `InvalidArgument`.
**Limits:** SQLite gives infinity for `Exp`, `Pow(0, -1)` and `x * 1e308` it computes, and has no way to fail. Literals inside a value a database
computes (`Real + Sqrt(-1)`) are computed by EF, as in 154: a 500 on SQL Server and SQLite, `NaN` on PostgreSQL, which System.Text.Json's default
options refuse to write (a 500 in the app). Inside an aggregate (`Max(Sqrt(-1))`) it's a 500 on all three (N43, after 1.0). Division by zero stays `null` (142).

### 158: PostgreSQL rounds a `double` in `numeric` through its text, keeping every digit (2026-12-18)
**Status:** accepted (owner, 2026-12-18); built 2026-12-18. Amends 138.3.
**Context:** PostgreSQL has `round(numeric, int)` and no `round(double precision, int)`, so its preset rounds a `double` or `float` that reads a
row in `numeric` (138.3). A probe on PostgreSQL 17 found two differences from C#: the cast `float8::numeric` keeps 15 significant digits, so
`123456789.12345678` rounded to 7 places gave `123456789.123457`; and a `double` stored just below a half (`2.675` is 2.67499999…) becomes the
decimal it's displayed as, so it rounds up (2.68, where C# gives 2.67). Also `1.005` → 1.01 and `0.285` → 0.29.
**Decision:**
1. The preset converts through text: `round(x::text::numeric, d)`. Since PostgreSQL 12 a `double`'s text is the shortest form that reads back
   as the same `double`, so no digit is lost.
2. A value that displays as a half rounds as displayed, half away from zero (`2.675` → 2.68). Kept (owner): it's the database's `ROUND` (138.2),
   and it rounds the number as written. Documented in the function notes.
3. A session that sets `extra_float_digits` to 0 or below makes the text 15 digits again, and the loss with it. Documented.
**Consequence:** `PostgreSqlRoundTests` (provider tests) pins the digits and `Round` over an aggregate. PostgreSQL provider tests 664 pass.

### 159: PropertySelectors targets `net10.0` from 1.0 (2026-12-18)
**Status:** accepted (owner, 2026-12-18); built 2026-12-18. Amends 094.2.
**Context:** 094 moved QueryShaper and the EF family to `net10.0` and kept PropertySelectors on `net9.0`, which needed no release for it.
.NET 9 went out of support on 2026-11-10. A survey of similar libraries before 1.0 found nothing else that should change for 1.0; a 1.0
on an unsupported framework would be the first thing a reader notices.
**Decision:** PropertySelectors targets `net10.0` only, as the rest. `0.14.1-preview` is the last release for `net9.0`. No `net8.0` or
`netstandard` targets for reach: both are out of support or would limit the code to older APIs.
**Consequence:** package validation's PKV006 suppressed against `0.14.1-preview` (`CompatibilitySuppressions.xml`), as in 094.
PropertySelectors 3179 and QueryShaper 2184 tests pass; every project builds.
