using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private const string ByNumber = "Page it by number: read it with Table or TableAsync.";

		public CursorTableQuery QueryCursorTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			RejectSource(request);
			return (InMemoryShaper(source) ?? this).CursorTable(source, request, uniqueKey);
		}

		public async ValueTask<CursorTableQuery> QueryCursorTableAsync(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey = null, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(request);
			var resolved = request.DataSource is { Union: null, Blend: null } ? await ResolveAsync(request.DataSource, cancellationToken).ConfigureAwait(false) : this;
			return resolved.QueryNamedCursorTable(request, uniqueKey);
		}

		private CursorTableQuery QueryNamedCursorTable(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey)
		{
			ArgumentNullException.ThrowIfNull(request);
			var dataSource = request.DataSource
				?? throw new QueryRequestException(DataSourcePath, "The request needs a 'dataSource' with a 'source'.");
			if (_context is null)
			{
				throw new QueryRequestException(DataSourcePath, "This endpoint doesn't read from named sources. Send no 'dataSource'.");
			}
			if (dataSource.Union is not null)
			{
				throw new QueryRequestException(DataSourcePath + ".union", $"A union can't be paged by cursor yet. {ByNumber}");
			}
			var whole = dataSource.RowSet is not null ? "rowSet" : dataSource.Blend is not null ? "blend" : null;
			if (whole is not null)
			{
				throw new QueryRequestException($"{DataSourcePath}.{whole}",
					$"A {(whole == "rowSet" ? "row set" : "blend")} is read whole in memory and doesn't change between pages, so paging it by number is already stable. {ByNumber}");
			}
			var source = FindSource(dataSource, DataSourcePath, "The data source needs a 'source'.");
			return In(source) is var shaper && shaper != this
				? shaper.QueryNamedCursorTable(request, uniqueKey)
				: UseSource(source, new NamedCursorTable(this, source.Name, request, dataSource.Join, uniqueKey));
		}

		private sealed class NamedCursorTable(DefaultQueryShaper shaper, string sourceName, TableRequest request, IReadOnlyList<TableJoin> joins,
			Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey)
			: ISourceUser<CursorTableQuery>
		{
			public CursorTableQuery Use<T>(IQueryable<T> source)
			{
				var reader = shaper.InMemoryShaper(source) ?? shaper;
				return joins.Count > 0
					? reader.CursorJoined(source, sourceName, request, joins, uniqueKey)
					: reader.CursorTable(source, request, uniqueKey?.Invoke(source));
			}
		}

		private CursorTableQuery CursorJoined<T>(IQueryable<T> source, string sourceName, TableRequest request, IReadOnlyList<TableJoin> joins,
			Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey)
		{
			var rows = Within("search", () => Search(source, request.Search));
			var joined = JoinRows(rows, sourceName, joins, DataSourcePath + ".join", DataSourcePath + ".source", uniqueKey);
			IReadOnlyList<OrderParameters>? keys = null;
			if (request.GroupBy.Count == 0)
			{
				if (joined.Sides.FirstOrDefault(s => s.Key is null) is { } keyless)
				{
					throw new InvalidOperationException(NoUniqueKey(keyless.Type));
				}
				keys = joined.Keys(required: true);
			}
			var rewritten = joined.Aliases.Rewrite(request);

			CursorTableQuery table;
			try
			{
				table = RowDispatch.Use(joined.Rows, new JoinedCursorTable(this, rewritten, keys));
			}
			catch (QueryRequestException ex)
			{
				throw joined.Aliases.Unalias(ex);
			}

			string[] names = [.. request.GroupBy, .. request.Columns];
			return names.Length == table.Columns.Count
				? table.WithColumns([.. table.Columns.Select((c, i) => c with { Selector = names[i] })])
				: table;
		}

		private sealed class JoinedCursorTable(DefaultQueryShaper shaper, TableRequest request, IReadOnlyList<OrderParameters>? keys) : ISourceUser<CursorTableQuery>
		{
			public CursorTableQuery Use<T>(IQueryable<T> source) => shaper.CursorTable(source, request, keys);
		}

		private static string NoUniqueKey(Type type)
		{
			var name = TypeDisplay.Name(type);
			return $"{name} can't be paged by cursor: the order must end in a unique field, and no default order is configured. "
				+ $"Configure one that ends in a unique field with ConfigureDefaultOrder<{name}>(…).";
		}

		private CursorTableQuery CursorTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? uniqueKey)
		{
			var (size, after) = Within("page", () => ResolveCursorPage(request.Page));
			var variables = Variables(source, request.Let);
			var rows = Within("search", () => Search(source, request.Search));
			rows = Within("filters", () => Filter(rows, request.Filters, variables));
			var names = variables?.Complete(rows);
			if (request.GroupBy.Count > 0)
			{
				return CursorGroups(rows, request, size, after, variables, names);
			}

			var plan = TableRequests.PlanRows<T>(request, _policy, _options, names);
			if (plan.InMemory is { Before: > 0 } or { After: > 0 })
			{
				throw new QueryRequestException("columns", $"A column reads neighbor rows (Previous or Next), which a page read by cursor doesn't have. {ByNumber}");
			}
			for (var i = 0; i < plan.Order.Count; i++)
			{
				var type = SelectorExpressions.CreateMemberAccess(plan.Row, plan.Order[i].Field).Type;
				if (Keyset<T>.Problem(type) is { } problem)
				{
					throw new QueryRequestException(plan.OrderNames[i].Path, $"'{plan.OrderNames[i].Text}' can't be used to page by cursor: {problem}");
				}
			}

			var defaults = DefaultOrder<T>();
			uniqueKey = AppOrder<T>(uniqueKey, "The unique key");
			if (defaults is null && uniqueKey is not { Count: > 0 })
			{
				throw new InvalidOperationException(NoUniqueKey(typeof(T)));
			}
			var order = Extend(Extend(plan.Order, defaults), uniqueKey);
			var keyset = WithValues(() => new Keyset<T>(order, _options.OrderNulls ?? NullsPosition.Last, variables?.Fingerprint));
			if (after is not null)
			{
				var values = Within("page.after", () => keyset.Read(after));
				rows = rows.Where(WithValues(() => keyset.After(values)));
			}

			var read = WithValues(() => (plan.Hidden ?? plan.Values).Select(v => EnumNumbers.Read(ParameterHolder.Comparable(v))).Concat(keyset.Keys(plan.Row).Select(k => k.Key)).Select(v => (Expression)Expression.Convert(v, typeof(object))).ToList());
			var select = Expression.Lambda<Func<T, object?[]>>(Expression.NewArrayInit(typeof(object), read), plan.Row);
			var page = keyset.Sort(rows).Take(size + 1).Select(select);
			return new CursorTableQuery(plan.Columns, page, size, (plan.Hidden ?? plan.Values).Count, keyset.Write, plan.InMemory);
		}

		private CursorTableQuery CursorGroups<T>(IQueryable<T> rows, TableRequest request, int size, string? after, RequestVariables<T>? variables, SelectorNames? names)
		{
			var plan = GroupedRequests.Plan<T>(request.GroupBy, request.Columns, request.Order, _policy, _options, names, inMemory: true);
			if (plan.InMemory is { Before: > 0 } or { After: > 0 })
			{
				throw new QueryRequestException("columns", $"A column reads neighbor rows (Previous or Next), which a page read by cursor doesn't have. {ByNumber}");
			}
			for (var key = 0; key < plan.Keys.Count; key++)
			{
				if (!plan.FilledKeys.ContainsKey(key) && Sortability.Problem(plan.KeyTypes[key], _options.UnsortableTypes, request.GroupBy[key]) is { } unsortable)
				{
					throw new QueryRequestException($"groupBy[{key}]", $"'{request.GroupBy[key]}' can't be used to page by cursor: the keys together find where the next page starts, and {unsortable}");
				}
			}
			foreach (var (value, _, name) in plan.Orders)
			{
				if (Keyset<T>.Problem(value.Type) is { } problem)
				{
					throw new QueryRequestException("order", $"'{name[(name.IndexOf(':') + 1)..]}' can't be used to page by cursor: {problem}");
				}
			}

			var keyset = WithValues(() => new Keyset<IGrouping<GroupByKeys, T>>(plan.Group, plan.Orders, _options.OrderNulls ?? NullsPosition.Last, variables?.Fingerprint));
			var groups = Having(WithValues(() => rows.GroupBy(plan.Keys)), request.Having, plan, names);
			if (after is not null)
			{
				var values = Within("page.after", () => keyset.Read(after));
				groups = groups.Where(WithValues(() => keyset.After(values)));
			}

			var read = WithValues(() => plan.Values.Select(plan.Read).Concat(keyset.Keys(plan.Group).Select(k => k.Key)).Select(v => (Expression)Expression.Convert(v, typeof(object))).ToList());
			var select = Expression.Lambda<Func<IGrouping<GroupByKeys, T>, object?[]>>(Expression.NewArrayInit(typeof(object), read), plan.Group);
			var page = keyset.Sort(groups).Take(size + 1).Select(select);
			return new CursorTableQuery(plan.Columns, page, size, plan.Values.Count, keyset.Write, plan.InMemory);
		}
	}
}
