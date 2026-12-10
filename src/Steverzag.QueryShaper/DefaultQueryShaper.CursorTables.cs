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
			return CursorTable(source, request, uniqueKey);
		}

		public async ValueTask<CursorTableQuery> QueryCursorTableAsync(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey = null, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(request);
			var resolved = request.DataSource is { Union: null, Blend: null } ? await ResolveAsync(request.DataSource, cancellationToken) : this;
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
			var kind = dataSource.Union is not null ? "union" : dataSource.RowSet is not null ? "rowSet" : dataSource.Blend is not null ? "blend" : null;
			if (kind is not null)
			{
				throw new QueryRequestException($"{DataSourcePath}.{kind}", $"Only a table read from one source can be paged by cursor, not a {kind}. {ByNumber}");
			}
			if (dataSource.Join.Count > 0)
			{
				throw new QueryRequestException(DataSourcePath + ".join", $"Only a table read from one source can be paged by cursor, not one with joins. {ByNumber}");
			}
			var source = FindSource(dataSource, DataSourcePath, "The data source needs a 'source'.");
			return In(source) is var shaper && shaper != this
				? shaper.QueryNamedCursorTable(request, uniqueKey)
				: UseSource(source, new NamedCursorTable(this, request, uniqueKey));
		}

		private sealed class NamedCursorTable(DefaultQueryShaper shaper, TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? uniqueKey)
			: ISourceUser<CursorTableQuery>
		{
			public CursorTableQuery Use<T>(IQueryable<T> source) => shaper.CursorTable(source, request, uniqueKey?.Invoke(source));
		}

		private CursorTableQuery CursorTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? uniqueKey)
		{
			if (request.GroupBy.Count > 0)
			{
				throw new QueryRequestException("groupBy", $"A table with 'groupBy' can't be paged by cursor. {ByNumber}");
			}
			var (size, after) = Within("page", () => ResolveCursorPage(request.Page));
			var variables = Variables(source, request.Let);
			var rows = Within("search", () => Search(source, request.Search));
			rows = Within("filters", () => Filter(rows, request.Filters, variables));
			var names = variables?.Complete(rows);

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
					throw new QueryRequestException($"order[{i}].column", $"'{plan.Columns[request.Order[i]!.Column].Selector}' can't be used to page by cursor: {problem}");
				}
			}

			var defaults = _defaultOrders.For<T>();
			if (defaults is null && uniqueKey is not { Count: > 0 })
			{
				var name = TypeDisplay.Name(typeof(T));
				throw new InvalidOperationException(
					$"{name} can't be paged by cursor: the order must end in a unique field, and no default order is configured. "
					+ $"Configure one that ends in a unique field with ConfigureDefaultOrder<{name}>(…).");
			}
			var order = Extend(Extend(plan.Order, defaults), uniqueKey);
			var keyset = new Keyset<T>(order, _options.OrderNulls ?? NullsPosition.Last, variables?.Fingerprint);
			if (after is not null)
			{
				var values = Within("page.after", () => keyset.Read(after));
				rows = rows.Where(keyset.After(values));
			}

			var read = (plan.Hidden ?? plan.Values).Concat(keyset.Keys(plan.Row).Select(k => k.Key)).Select(v => (Expression)Expression.Convert(v, typeof(object)));
			var select = Expression.Lambda<Func<T, object?[]>>(Expression.NewArrayInit(typeof(object), read), plan.Row);
			var page = rows.OrderBy(order, keyset.Nulls).Take(size + 1).Select(select);
			return new CursorTableQuery(plan.Columns, page, size, (plan.Hidden ?? plan.Values).Count, keyset.Write, plan.InMemory);
		}
	}
}
