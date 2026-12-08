using System.Linq.Expressions;
using Microsoft.Extensions.Options;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper : IQueryShaper, IQueryShaperPipeline
	{
		private readonly IMapper _mapper;
		private readonly IBaseSearchConfiguration _search;
		private readonly DefaultOrderConfiguration _defaultOrders;
		private readonly QueryShaperOptions _options;
		private readonly MemberFilter _memberFilter;
		private readonly MemberFilter _unboundFilter;
		private readonly SourceCatalog _sources;
		private readonly object? _context;
		private readonly IReadOnlyDictionary<NamedSource, IQueryable>? _resolved;

		private DefaultQueryShaper(DefaultQueryShaper basis, MemberFilter unboundFilter, object? context, QueryShaperOptions? options = null, IReadOnlyDictionary<NamedSource, IQueryable>? resolved = null)
		{
			_mapper = basis._mapper;
			_search = basis._search;
			_defaultOrders = basis._defaultOrders;
			_options = options ?? basis._options;
			_sources = basis._sources;
			_resolved = resolved ?? (ReferenceEquals(context, basis._context) ? basis._resolved : null);
			_unboundFilter = unboundFilter;
			_memberFilter = context is null || _sources.Relations.Count == 0
				? unboundFilter
				: unboundFilter.WithMembers(_sources.Members(context, _options.MaxRelationDepth, _resolved));
			_context = context;
		}

		private TResult UseSource<TResult>(NamedSource source, ISourceUser<TResult> user)
			=> _resolved?.GetValueOrDefault(source) is { } query ? source.UseResolved(query, user) : source.Use(_context!, user);

		private async ValueTask<DefaultQueryShaper> ResolveAsync(TableDataSource? dataSource, CancellationToken cancellationToken)
		{
			if (_context is null || dataSource is null || !_sources.HasAsync)
			{
				return this;
			}
			var named = new List<NamedSource>();
			AsyncSourcesOf(dataSource, named);
			if (named.All(s => _resolved?.ContainsKey(s) == true))
			{
				return this;
			}
			var resolved = _resolved is null ? new Dictionary<NamedSource, IQueryable>() : new Dictionary<NamedSource, IQueryable>(_resolved);
			foreach (var source in named.Where(s => !resolved.ContainsKey(s)))
			{
				resolved[source] = await source.CreateAsync(_context, cancellationToken);
			}
			return new DefaultQueryShaper(this, _unboundFilter, _context, resolved: resolved);
		}

		private void AsyncSourcesOf(TableDataSource dataSource, List<NamedSource> into)
		{
			if (dataSource.Source is { } name && _sources.Find(name) is { IsAsync: true } source && !into.Contains(source))
			{
				into.Add(source);
			}
			foreach (var branch in dataSource.Union ?? [])
			{
				if (branch?.DataSource is { } inner)
					AsyncSourcesOf(inner, into);
			}
			foreach (var side in dataSource.Blend ?? [])
			{
				if (side?.DataSource is { } inner)
					AsyncSourcesOf(inner, into);
			}
		}

		public IQueryShaper WithContext<TContext>(TContext context)
		{
			ArgumentNullException.ThrowIfNull(context);
			return new DefaultQueryShaper(this, _unboundFilter, context);
		}

		private Func<Type, string, RelationKind?>? RelationOf => _context is null ? null : _sources.KindOf;

		private bool HasRelations => !ReferenceEquals(_memberFilter, _unboundFilter);

		public QueryLimits Limits => QueryDescriber.Limits(_options);

		public IReadOnlyList<SourceDescription> DescribeSources(int depth = 2)
		{
			QueryDescriber.CheckDepth(depth, from: null, _options);
			return [.. _sources.All.Select(s => new SourceDescription(s.Name, s.Use(new SourceDescriber(this, from: null, depth))))];
		}

		public QueryDescription DescribeSource(string name, string? from = null, int depth = 2)
		{
			ArgumentNullException.ThrowIfNull(name);
			var source = _sources.Find(name) ?? throw UnknownSource(name);
			return source.Use(new SourceDescriber(this, from, depth));
		}

		private sealed class SourceDescriber(DefaultQueryShaper shaper, string? from, int depth) : ISourceTypeUser<QueryDescription>
		{
			public QueryDescription Use<T>() => shaper.DescribeFields<T>(from, depth);
		}

		public TableQuery QueryTable(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder = null)
			=> QueryNamedTable(request, fallbackOrder, stableOrder: true);

		internal void CheckTable(TableRequest request)
			=> QueryNamedTable(request, fallbackOrder: null, stableOrder: false);

		private TableQuery QueryNamedTable(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool stableOrder)
		{
			ArgumentNullException.ThrowIfNull(request);
			var dataSource = request.DataSource
				?? throw new QueryRequestException(DataSourcePath, "The request needs a 'dataSource', with a 'source', a 'union', a 'rowSet' or a 'blend'.");
			if (_context is null)
			{
				throw new QueryRequestException(DataSourcePath, "This endpoint doesn't read from named sources. Send no 'dataSource'.");
			}
			if (dataSource.Blend is not null)
			{
				CheckBlend(dataSource, request);
				throw ReadAsync();
			}
			if (dataSource.RowSet is not null)
			{
				CheckRowSet(dataSource);
				throw ReadAsync();
			}
			if (dataSource.Union is not null)
			{
				CheckUnionKind(dataSource);
				return QueryUnion(request, dataSource.Union, fallbackOrder, stableOrder);
			}
			var source = FindSource(dataSource, DataSourcePath, "The data source needs a 'source', a 'union', a 'rowSet' or a 'blend'.");
			return UseSource(source, new NamedTable(this, source.Name, request, dataSource.Join, fallbackOrder, stableOrder));
		}

		private const string DataSourcePath = "dataSource";

		private NamedSource FindSource(TableDataSource dataSource, string path, string needs)
		{
			if (string.IsNullOrWhiteSpace(dataSource.Source))
			{
				throw new QueryRequestException(path + ".source", needs);
			}
			return _sources.Find(dataSource.Source) ?? throw UnknownSource(dataSource.Source, path + ".source");
		}

		private static QueryRequestException UnknownSource(string name, string path = "source") => new(path, $"There's no source named '{name}'.");

		private static readonly (string Field, string Advice)[] BranchAdvice =
		[
			("groupBy", "A branch's rows are appended one by one, so it has no groupBy. Group the union in the request's own 'groupBy'."),
			("having", "A branch's rows are appended one by one, so it has no having. Filter its rows in the branch's 'filters', or the union's groups in the request's own 'having'."),
			("order", "A branch's rows are appended one by one, so it has no order. Order the union's rows in the request's own 'order'."),
			("page", "A branch's rows are appended one by one, so it has no page. Page the union's rows with the request's own 'page'."),
			("search", "A branch has no search: the request's own 'search' searches every branch."),
			("let", "A branch has no let. Write the value in its columns, or name values on the union's rows in the request's own 'let'."),
		];

		private static readonly (string Field, string Advice)[] SideAdvice =
		[
			("order", "A side is read whole, so it has no order. Order the blend's rows in the request's own 'order'."),
			("page", "A side is read whole, so it has no page. Page the blend's rows with the request's own 'page'."),
			("let", "A side has no let. Write the value in its columns, or name values on the blended rows in the request's own 'let'."),
		];

		private static void RejectOtherFields(Dictionary<string, System.Text.Json.JsonElement>? otherFields, string path, (string Field, string Advice)[] advice, string unknown)
		{
			if (otherFields is null || otherFields.Count == 0)
			{
				return;
			}
			foreach (var (field, text) in advice)
			{
				if (otherFields.Keys.Any(k => k.Equals(field, StringComparison.OrdinalIgnoreCase)))
				{
					throw new QueryRequestException($"{path}.{field}", text);
				}
			}
			var key = otherFields.Keys.First();
			throw new QueryRequestException($"{path}.{key}", string.Format(System.Globalization.CultureInfo.InvariantCulture, unknown, key));
		}

		private sealed class NamedTable(DefaultQueryShaper shaper, string sourceName, TableRequest request, IReadOnlyList<TableJoin> joins,
			Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool stableOrder)
			: ISourceUser<TableQuery>
		{
			public TableQuery Use<T>(IQueryable<T> source)
			{
				if (joins.Count > 0)
				{
					return shaper.QueryJoined(source, sourceName, request, joins, fallbackOrder, stableOrder);
				}
				var fallback = request.GroupBy.Count == 0 ? fallbackOrder?.Invoke(source) : null;
				return shaper.QueryTable(source, request, fallback, stableOrder);
			}
		}

		private static void RejectSource(TableRequest request)
		{
			if (request.DataSource is not null)
			{
				throw new QueryRequestException(DataSourcePath, "This endpoint chooses its own source. Send no 'dataSource'.");
			}
		}

		public QueryDescription DescribeFields<T>(string? from = null, int depth = 2) =>
			QueryDescriber.DescribeFields<T>(_memberFilter, _options, IsSearchable<T>(), from, depth, RelationOf, IsJoinable);

		public ColumnsDescription DescribeColumns<TIn, TOut>() =>
			QueryDescriber.DescribeColumns<TIn>(_memberFilter, _options, IsSearchable<TIn>(), _mapper.Describe<TIn, TOut>());

		public SelectorContinuations Complete<T>(string prefix)
		{
			ArgumentNullException.ThrowIfNull(prefix);
			return AtPrefix(() => _memberFilter.Complete<T>(prefix));
		}

		public SelectorContinuations Complete(Type root, string prefix)
		{
			ArgumentNullException.ThrowIfNull(root);
			ArgumentNullException.ThrowIfNull(prefix);
			return AtPrefix(() => _memberFilter.Complete(root, prefix));
		}

		public SelectorContinuations CompleteWithInMemory<T>(string prefix)
		{
			ArgumentNullException.ThrowIfNull(prefix);
			return AtPrefix(() => _memberFilter.CompleteWith<T>(prefix, InMemoryFunctions.Set));
		}

		public SelectorContinuations CompleteWithInMemory(Type root, string prefix)
		{
			ArgumentNullException.ThrowIfNull(root);
			ArgumentNullException.ThrowIfNull(prefix);
			return AtPrefix(() => _memberFilter.CompleteWith(root, prefix, InMemoryFunctions.Set));
		}

		private static SelectorContinuations AtPrefix(Func<SelectorContinuations> next)
		{
			try
			{
				return next();
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException("prefix", ex.Message, ex);
			}
		}

		private bool IsSearchable<T>() => _search is BaseSearchConfiguration configured ? configured.IsSearchable<T>(_memberFilter) : _search.HasConfiguration<T>();

		internal DefaultQueryShaper WithMemberFilter(MemberFilter memberFilter)
		{
			ArgumentNullException.ThrowIfNull(memberFilter);
			if (memberFilter.IsAll)
			{
				return this;
			}
			var combined = _unboundFilter.IsAll ? memberFilter : _unboundFilter.Only(context => memberFilter.Allows(context));
			return new DefaultQueryShaper(this, combined, _context);
		}

		public DefaultQueryShaper(IMapper mapper, IBaseSearchConfiguration search, DefaultOrderConfiguration defaultOrders, SourceCatalog sources, IOptions<QueryShaperOptions> options)
		{
			ArgumentNullException.ThrowIfNull(mapper);
			ArgumentNullException.ThrowIfNull(search);
			ArgumentNullException.ThrowIfNull(defaultOrders);
			ArgumentNullException.ThrowIfNull(sources);
			ArgumentNullException.ThrowIfNull(options);

			_mapper = mapper;
			_search = search;
			_defaultOrders = defaultOrders;
			_sources = sources;
			_options = options.Value;

			if (_options.DefaultPageSize < 1 || _options.MaxPageSize < 1)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.DefaultPageSize)} and {nameof(QueryShaperOptions.MaxPageSize)} must be at least 1.");
			}
			if (_options.DefaultPageSize > _options.MaxPageSize)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.DefaultPageSize)} ({_options.DefaultPageSize}) can't be more than {nameof(QueryShaperOptions.MaxPageSize)} ({_options.MaxPageSize}).");
			}
			if (_options.MaxGroupPageSize < 1 || _options.DefaultGroupPageSize < 1)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.DefaultGroupPageSize)} and {nameof(QueryShaperOptions.MaxGroupPageSize)} must be at least 1 when set.");
			}
			if (_options.EffectiveDefaultGroupPageSize > _options.EffectiveMaxGroupPageSize)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.DefaultGroupPageSize)} ({_options.EffectiveDefaultGroupPageSize}) can't be more than {nameof(QueryShaperOptions.MaxGroupPageSize)} ({_options.EffectiveMaxGroupPageSize}).");
			}
			RequireAtLeastOne(_options.MaxFilters, nameof(QueryShaperOptions.MaxFilters));
			RequireAtLeastOne(_options.MaxListValues, nameof(QueryShaperOptions.MaxListValues));
			RequireAtLeastOne(_options.MaxOrders, nameof(QueryShaperOptions.MaxOrders));
			RequireAtLeastOne(_options.MaxSearchLength, nameof(QueryShaperOptions.MaxSearchLength));
			RequireAtLeastOne(_options.MaxGroupKeys, nameof(QueryShaperOptions.MaxGroupKeys));
			RequireAtLeastOne(_options.MaxAggregates, nameof(QueryShaperOptions.MaxAggregates));
			RequireAtLeastOne(_options.MaxNeighborOffset, nameof(QueryShaperOptions.MaxNeighborOffset));
			RequireAtLeastOne(_options.MaxUnionColumns, nameof(QueryShaperOptions.MaxUnionColumns));
			RequireAtLeastOne(_options.MaxUnionBranches, nameof(QueryShaperOptions.MaxUnionBranches));
			if (_options.MaxUnionColumns > UnionRow.SlotsPerType)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.MaxUnionColumns)} can't be more than {UnionRow.SlotsPerType}, not {_options.MaxUnionColumns}.");
			}
			RequireAtLeastOne(_options.MaxRowSetColumns, nameof(QueryShaperOptions.MaxRowSetColumns));
			RequireAtLeastOne(_options.MaxRowSetRows, nameof(QueryShaperOptions.MaxRowSetRows));
			RequireAtLeastOne(_options.MaxBlendSideRows, nameof(QueryShaperOptions.MaxBlendSideRows));
			RequireAtLeastOne(_options.MaxBlendRows, nameof(QueryShaperOptions.MaxBlendRows));
			RequireAtLeastOne(_options.MaxDescribeDepth, nameof(QueryShaperOptions.MaxDescribeDepth));
			if (_options.MaxBlendSides < 0)
			{
				throw new InvalidOperationException($"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.MaxBlendSides)} can't be negative; 0 turns blends off.");
			}
			if (_options.MaxRowSetColumns > TextRow.SlotsPerType)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.MaxRowSetColumns)} can't be more than {TextRow.SlotsPerType}, not {_options.MaxRowSetColumns}.");
			}
			if (_options.MaxGroupKeys > GroupByKeys.MaxKeys)
			{
				throw new InvalidOperationException(
					$"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.MaxGroupKeys)} can't be more than {GroupByKeys.MaxKeys}, not {_options.MaxGroupKeys}.");
			}
			if (_options.MemberFilter is null)
			{
				throw new InvalidOperationException($"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.MemberFilter)} can't be null.");
			}
			if (_options.UnsortableTypes is null)
			{
				throw new InvalidOperationException($"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.UnsortableTypes)} can't be null.");
			}
			if (_options.UnsupportedConditions is null)
			{
				throw new InvalidOperationException($"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.UnsupportedConditions)} can't be null.");
			}
			RequireAtLeastOne(_options.MaxRelationDepth, nameof(QueryShaperOptions.MaxRelationDepth));
			if (_options.MaxJoins < 0)
			{
				throw new InvalidOperationException($"{nameof(QueryShaperOptions)}: {nameof(QueryShaperOptions.MaxJoins)} can't be negative; 0 turns joins off.");
			}
			_sources.CheckRelations();
			_memberFilter = _options.MemberFilter;
			_unboundFilter = _memberFilter;
		}

		public IQueryable<T> Search<T>(IQueryable<T> source, string? search)
		{
			ArgumentNullException.ThrowIfNull(source);
			if (search is not null && search.Length > _options.MaxSearchLength)
			{
				throw new QueryRequestException("", $"The search can be at most {_options.MaxSearchLength} characters long, not {search.Length}.");
			}
			if (string.IsNullOrWhiteSpace(search))
			{
				return source;
			}
			if (_search is not BaseSearchConfiguration configured || !configured.HasConfiguration<T>())
			{
				return source.WhereSearch(search, _search);
			}
			var predicate = configured.GetSearchPredicate<T>(search, _memberFilter)
				?? throw new QueryRequestException("", $"Searching {TypeDisplay.Name(typeof(T))} isn't allowed.");
			return source.Where(predicate);
		}

		public IQueryable<T> Filter<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters)
			=> Filter(source, filters, variables: null);

		private IQueryable<T> Filter<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters, RequestVariables<T>? variables)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(filters);
			if (filters.Count == 0)
			{
				return source;
			}

			EnsureWithinFilterLimit(filters, _options.MaxFilters);
			var nodes = ValidateNodes<T>(filters, "", _memberFilter, _options.MaxListValues, variables?.ForFilters, variables is null ? null : variables.Explain);
			return source.Where(FilteringExtensions.CreateFilterLambda<T>(nodes, path: ""));
		}

		[Obsolete("Use QueryTable with a TableRequest.")]
		public GroupedQuery ApplyGrouped<T>(IQueryable<T> source, GroupRequest request)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);

			var rows = Within("search", () => Search(source, request.Search));
			rows = Within("filters", () => Filter(rows, request.Filters));
			var order = request.Order.Select(o => o is null ? ((int, OrderDirection)?)null : (o.Column, o.Direction)).ToList();
			var plan = GroupedRequests.Plan<T>(request.GroupBy, request.Aggregates, order, _memberFilter, _options, GroupedRequests.Wording.Grouped);
			var groups = Having(rows.GroupBy(plan.Keys), request.Having, plan, names: null);
			var columns = plan.Columns.Select(c => new GroupColumn(c.Selector, c.Kind == TableColumnKind.Key ? GroupColumnKind.Key : GroupColumnKind.Aggregate, c.Type)).ToList();
			return new GroupedQuery(columns, plan.Project(plan.Order(groups)));
		}

		public TableQuery QueryTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null)
		{
			ArgumentNullException.ThrowIfNull(request);
			RejectSource(request);
			return QueryTable(source, request, fallbackOrder, stableOrder: true);
		}

		internal void CheckTable<T>(IQueryable<T> source, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(request);
			RejectSource(request);
			QueryTable(source, request, fallbackOrder: null, stableOrder: false);
		}

		private TableQuery QueryTable<T>(IQueryable<T> source, TableRequest request, IReadOnlyList<OrderParameters>? fallbackOrder, bool stableOrder)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);

			var variables = Variables(source, request.Let);
			var rows = Within("search", () => Search(source, request.Search));
			rows = Within("filters", () => Filter(rows, request.Filters, variables));
			var names = variables?.Complete(rows);

			if (request.GroupBy.Count == 0)
			{
				var rowPlan = TableRequests.PlanRows<T>(request, _memberFilter, _options, names);
				var tieBreaker = _defaultOrders.For<T>() ?? (fallbackOrder is { Count: > 0 } ? fallbackOrder : null);
				if (!rowPlan.ReadsRow)
				{
					if (tieBreaker is not { Count: > 0 })
					{
						throw new QueryRequestException("columns",
							$"No column reads the rows, and {TypeDisplay.Name(typeof(T))} has no key or default order, so the database can't read one value per row. Add a column that reads the rows.");
					}
					var field = tieBreaker[0];
					PropertySelector<T> keySelector = field is OrderParameters<T> typed ? typed.Field : field.Field;
					rowPlan.Key = SelectorExpressions.CreateMemberAccess(rowPlan.Row, keySelector);
				}
				return new TableQuery(rowPlan.Columns, rowPlan.Project(OrderTableRows(rows, rowPlan.Order, tieBreaker, stableOrder)), rowPlan.InMemory);
			}

			var order = request.Order.Select(o => o is null ? ((int, OrderDirection)?)null : (o.Column, o.Direction)).ToList();
			var plan = GroupedRequests.Plan<T>(request.GroupBy, request.Columns, order, _memberFilter, _options, GroupedRequests.Wording.Table, names, inMemory: true);
			var groups = Having(rows.GroupBy(plan.Keys), request.Having, plan, names);
			return new TableQuery(plan.Columns, plan.Project(plan.Order(groups)), plan.InMemory);
		}

		private IQueryable<IGrouping<GroupByKeys, T>> Having<T>(IQueryable<IGrouping<GroupByKeys, T>> groups, IReadOnlyList<FilterNode> having, GroupedRequests.GroupPlan<T> plan, SelectorNames? names)
		{
			if (having.Count == 0)
			{
				return groups;
			}
			return Within("having", () =>
			{
				EnsureWithinFilterLimit(having, _options.MaxFilters);
				GroupedRequests.RejectKeysInHaving<T>(having, "", plan.GroupFilter, _memberFilter, names);
				var nodes = ValidateNodes<IGrouping<GroupByKeys, T>>(having, "", plan.GroupFilter, _options.MaxListValues, names);
				return groups.Where(FilteringExtensions.CreateFilterLambda<IGrouping<GroupByKeys, T>>(nodes, path: ""));
			});
		}

		private IQueryable<T> OrderTableRows<T>(IQueryable<T> rows, List<OrderParameters<T>> order, IReadOnlyList<OrderParameters>? tieBreaker, bool stableOrder)
		{
			IQueryable<T> query;
			if (order.Count == 0)
			{
				query = tieBreaker is null || IsOrdered(rows.Expression) ? rows : rows.OrderBy(tieBreaker, _options.OrderNulls);
			}
			else
			{
				var requested = order.Select(o => o.Field.ToString()).ToHashSet(StringComparer.Ordinal);
				var extra = tieBreaker?.Where(t => !requested.Contains(SelectorText<T>(t))) ?? [];
				query = rows.OrderBy([.. order, .. extra], _options.OrderNulls);
			}
			if (stableOrder && !IsOrdered(query.Expression))
			{
				throw NoStableOrder<T>();
			}
			return query;
		}

		private static InvalidOperationException NoStableOrder<T>()
		{
			var name = TypeDisplay.Name(typeof(T));
			return new InvalidOperationException(
				$"{name} can't be paged in a stable order: the request has no 'order', the source isn't ordered, and no default "
				+ $"order is configured. Configure one with ConfigureDefaultOrder<{name}>(…), or order the source.");
		}

		public IQueryable<T> Order<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(order);
			return Order(source, order, _defaultOrders.For<T>());
		}

		private IQueryable<T> Order<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order, IReadOnlyList<OrderParameters>? tieBreaker, SelectorNames? names = null)
		{
			ArgumentNullException.ThrowIfNull(order);
			if (order.Count == 0)
			{
				return tieBreaker is null || IsOrdered(source.Expression) ? source : source.OrderBy(tieBreaker, _options.OrderNulls);
			}

			var checkedOrder = CheckOrder<T>(order, names);
			var requested = checkedOrder.Select(o => o.Field.ToString()).ToHashSet(StringComparer.Ordinal);
			IReadOnlyList<OrderParameters> applied = names is null ? order : checkedOrder;

			if (tieBreaker is null)
			{
				return source.OrderBy(applied, _options.OrderNulls);
			}

			var extra = tieBreaker.Where(t => !requested.Contains(SelectorText<T>(t)));
			return source.OrderBy([.. applied, .. extra], _options.OrderNulls);
		}

		private List<OrderParameters<T>> CheckOrder<T>(IReadOnlyList<OrderParameters> order, SelectorNames? names = null)
		{
			if (order.Count > _options.MaxOrders)
			{
				throw new QueryRequestException("", $"A request can have at most {_options.MaxOrders} orders, not {order.Count}.");
			}

			var checkedOrder = new List<OrderParameters<T>>(order.Count);
			var parameter = Expression.Parameter(typeof(T), "p");
			for (var i = 0; i < order.Count; i++)
			{
				var item = order[i] ?? throw new QueryRequestException($"[{i}]", "An order can't be null.");
				try
				{
					var filter = _memberFilter;
					PropertySelector<T> selector = item is OrderParameters<T> typed ? typed.Field
						: names is null ? filter.Parse<T>(item.Field) : filter.Parse<T>(item.Field, names);
					if (item is OrderParameters<T> && !filter.IsAll)
					{
						filter.Parse<T>(selector.ToString());
					}
					var type = SelectorExpressions.CreateMemberAccess(parameter, selector).Type;
					if (Sortability.Problem(type, _options.UnsortableTypes, item.Field) is { } problem)
					{
						throw new QueryRequestException($"[{i}].field", $"'{item.Field}' can't be ordered: {problem}");
					}
					checkedOrder.Add(new OrderParameters<T>(selector, item.Direction));
				}
				catch (SelectorParseException ex)
				{
					throw new QueryRequestException($"[{i}].field", ex.Message, ex);
				}
			}
			return checkedOrder;
		}

		public CursorQuery<T> ForCursor<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null)
			=> ForCursor<T, T>(source, request, uniqueKey, map: null);

		public CursorQuery<TOut> ForCursor<TIn, TOut>(IQueryable<TIn> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			return ForCursor<TIn, TOut>(source, request, uniqueKey, MapLambda<TIn, TOut>());
		}

		private CursorQuery<TOut> ForCursor<TIn, TOut>(IQueryable<TIn> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey, LambdaExpression? map)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);

			var (size, after) = Within("page", () => ResolveCursorPage(request.Page));
			var variables = Variables(source, request.Let);
			var rows = Within("search", () => Search(source, request.Search));
			rows = Within("filters", () => Filter(rows, request.Filters, variables));
			var names = variables?.Complete(rows);
			var requested = Within("order", () => CheckCursorOrder<TIn>(request.Order, names));

			var defaults = _defaultOrders.For<TIn>();
			if (defaults is null && uniqueKey is not { Count: > 0 })
			{
				var name = TypeDisplay.Name(typeof(TIn));
				throw new InvalidOperationException(
					$"{name} can't be paged by cursor: the order must end in a unique field, and no default order is configured. "
					+ $"Configure one that ends in a unique field with ConfigureDefaultOrder<{name}>(…).");
			}
			var order = Extend(Extend(requested, defaults), uniqueKey);
			var keyset = new Keyset<TIn>(order, _options.OrderNulls ?? NullsPosition.Last, variables?.Fingerprint);

			if (after is not null)
			{
				var values = Within("page.after", () => keyset.Read(after));
				rows = rows.Where(keyset.After(values));
			}

			var parameter = Expression.Parameter(typeof(TIn), "p");
			var item = map is null ? parameter : new ParameterSwap(map.Parameters[0], parameter).Visit(map.Body);
			var keys = Expression.NewArrayInit(typeof(object), keyset.Keys(parameter).Select(k => Expression.Convert(k.Key, typeof(object))));
			var row = Expression.MemberInit(
				Expression.New(typeof(CursorRow<TOut>)),
				Expression.Bind(typeof(CursorRow<TOut>).GetProperty(nameof(CursorRow<TOut>.Item))!, item),
				Expression.Bind(typeof(CursorRow<TOut>).GetProperty(nameof(CursorRow<TOut>.Keys))!, keys));
			var select = Expression.Lambda<Func<TIn, CursorRow<TOut>>>(row, parameter);

			var page = rows.OrderBy(order, keyset.Nulls).Take(size + 1).Select(select);
			return new CursorQuery<TOut>(page, size, keyset.Write);
		}

		private List<OrderParameters<T>> CheckCursorOrder<T>(IReadOnlyList<OrderParameters> order, SelectorNames? names)
		{
			ArgumentNullException.ThrowIfNull(order);
			var checkedOrder = CheckOrder<T>(order, names);
			var parameter = Expression.Parameter(typeof(T), "p");
			for (var i = 0; i < checkedOrder.Count; i++)
			{
				var type = SelectorExpressions.CreateMemberAccess(parameter, checkedOrder[i].Field).Type;
				if (Keyset<T>.Problem(type) is { } problem)
				{
					throw new QueryRequestException($"[{i}].field", $"'{order[i].Field}' can't be used to page by cursor: {problem}");
				}
			}
			return checkedOrder;
		}

		private static List<OrderParameters<T>> Extend<T>(List<OrderParameters<T>> order, IReadOnlyList<OrderParameters>? extra)
		{
			if (extra is null)
			{
				return order;
			}

			var present = order.Select(o => o.Field.ToString()).ToHashSet(StringComparer.Ordinal);
			var extended = new List<OrderParameters<T>>(order);
			var parameter = Expression.Parameter(typeof(T), "p");
			foreach (var item in extra)
			{
				PropertySelector<T> selector;
				try
				{
					selector = item is OrderParameters<T> typed ? typed.Field : item.Field;
				}
				catch (SelectorParseException ex)
				{
					throw new InvalidOperationException($"The order key '{item.Field}' isn't valid for {TypeDisplay.Name(typeof(T))}: {ex.Message}", ex);
				}
				if (Keyset<T>.Problem(SelectorExpressions.CreateMemberAccess(parameter, selector).Type) is { } problem)
				{
					throw new InvalidOperationException($"{TypeDisplay.Name(typeof(T))} can't be paged by cursor over '{item.Field}': {problem}");
				}
				if (present.Add(selector.ToString()))
				{
					extended.Add(new OrderParameters<T>(selector, item.Direction));
				}
			}
			return extended;
		}

		private LambdaExpression MapLambda<TIn, TOut>()
		{
			var probe = Map<TIn, TOut>(Array.Empty<TIn>().AsQueryable());
			if (probe.Expression is MethodCallExpression { Method.Name: nameof(Queryable.Select) } call
				&& call.Method.DeclaringType == typeof(Queryable)
				&& call.Arguments is [ConstantExpression, UnaryExpression { Operand: LambdaExpression { Parameters.Count: 1 } lambda }])
			{
				return lambda;
			}
			throw new NotSupportedException(
				$"Paging by cursor needs the map from {TypeDisplay.Name(typeof(TIn))} to {TypeDisplay.Name(typeof(TOut))} as one Select, "
				+ $"and the registered {nameof(IMapper)} doesn't build it that way.");
		}

		private sealed class ParameterSwap(ParameterExpression target, Expression replacement) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node)
				=> node == target ? replacement : base.VisitParameter(node);
		}

		private static string SelectorText<T>(OrderParameters order)
			=> order is OrderParameters<T> typed ? typed.Field.ToString() : ((PropertySelector<T>)order.Field).ToString();

		private static bool IsOrdered(Expression expression)
		{
			while (expression is MethodCallExpression call && call.Arguments.Count > 0 && typeof(IQueryable).IsAssignableFrom(call.Arguments[0].Type))
			{
				if (call.Method.DeclaringType == typeof(Queryable) && call.Method.Name == nameof(Queryable.SelectMany))
				{
					return false;
				}
				if (call.Method.DeclaringType == typeof(Queryable)
					&& call.Method.Name is nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending))
				{
					return true;
				}
				expression = call.Arguments[0];
			}
			return false;
		}

		public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source)
		{
			ArgumentNullException.ThrowIfNull(source);
			return source.Map<TIn, TOut>(_mapper);
		}

		public PageRequest ResolvePage(PageRequest? page) => ResolvePage(page, _options.DefaultPageSize, _options.MaxPageSize);

		public PageRequest ResolveGroupPage(PageRequest? page)
			=> ResolvePage(page, _options.EffectiveDefaultGroupPageSize, _options.EffectiveMaxGroupPageSize);

		private static PageRequest ResolvePage(PageRequest? page, int defaultSize, int maxSize)
		{
			if (page is null)
			{
				return new PageRequest(1, defaultSize);
			}
			if (!string.IsNullOrEmpty(page.After))
			{
				throw new QueryRequestException("after", "This endpoint pages by number, not by cursor. Send 'index' instead of 'after'.");
			}
			if (page.Index < 1)
			{
				throw new QueryRequestException("index", $"The page index must be at least 1, not {page.Index}.");
			}
			if (page.Size is { } size && size < 1)
			{
				throw new QueryRequestException("size", $"The page size must be at least 1, not {size}.");
			}
			if (page.Size > maxSize)
			{
				throw new QueryRequestException("size", $"The page size can't be more than {maxSize}, not {page.Size}.");
			}

			return page with { Size = page.Size ?? defaultSize };
		}

		private (int Size, string? After) ResolveCursorPage(PageRequest? page)
		{
			if (page is null)
			{
				return (_options.DefaultPageSize, null);
			}
			if (page.Index != 1)
			{
				throw new QueryRequestException("index", "A page read by cursor has no index. Send the previous page's 'nextCursor' as 'after'.");
			}
			var resolved = ResolvePage(page with { After = null }, _options.DefaultPageSize, _options.MaxPageSize);
			return (resolved.Size!.Value, string.IsNullOrEmpty(page.After) ? null : page.After);
		}

		public IQueryable<T> Query<T>(IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);

			return SearchFilterAndOrder(source, request, _defaultOrders.For<T>());
		}

		public IQueryable<T> ForPaging<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null)
		{
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);

			var tieBreaker = _defaultOrders.For<T>() ?? (fallbackOrder is { Count: > 0 } ? fallbackOrder : null);
			var query = SearchFilterAndOrder(source, request, tieBreaker);
			if (!IsOrdered(query.Expression))
			{
				throw NoStableOrder<T>();
			}
			return query;
		}

		private IQueryable<T> SearchFilterAndOrder<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? tieBreaker)
		{
			var variables = Variables(source, request.Let);
			var query = Within("search", () => Search(source, request.Search));
			query = Within("filters", () => Filter(query, request.Filters, variables));
			var names = variables?.Complete(query);
			return Within("order", () => Order(query, request.Order, tieBreaker, names));
		}

		private RequestVariables<T>? Variables<T>(IQueryable<T> source, IReadOnlyDictionary<string, QueryVariable>? let)
			=> Within("let", () => RequestVariables<T>.Plan(source, let ?? new Dictionary<string, QueryVariable>(), _memberFilter, _options.MaxVariables));

		public IQueryable<TOut> Query<TIn, TOut>(IQueryable<TIn> source, QueryRequest request)
			=> Map<TIn, TOut>(Query(source, request));

#pragma warning disable CS0618
		IQueryable<T> IQueryShaper.ApplySearch<T>(IQueryable<T> source, string? search) => Search(source, search);
		IQueryable<T> IQueryShaper.ApplyFilters<T>(IQueryable<T> source, IReadOnlyList<FilterNode> filters) => Filter(source, filters);
		IQueryable<T> IQueryShaper.ApplyOrder<T>(IQueryable<T> source, IReadOnlyList<OrderParameters> order) => Order(source, order);
		IQueryable<T> IQueryShaper.Apply<T>(IQueryable<T> source, QueryRequest request) => Query(source, request);
		IQueryable<TOut> IQueryShaper.Apply<TIn, TOut>(IQueryable<TIn> source, QueryRequest request) => Query<TIn, TOut>(source, request);
		IQueryable<T> IQueryShaper.ApplyForPaging<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? fallbackOrder) => ForPaging(source, request, fallbackOrder);
		CursorQuery<T> IQueryShaper.ApplyForCursor<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey) => ForCursor(source, request, uniqueKey);
		CursorQuery<TOut> IQueryShaper.ApplyForCursor<TIn, TOut>(IQueryable<TIn> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey) => ForCursor<TIn, TOut>(source, request, uniqueKey);
		SelectorContinuations IQueryShaper.Next<T>(string prefix) => Complete<T>(prefix);
		SelectorContinuations IQueryShaper.Next(Type root, string prefix) => Complete(root, prefix);
#pragma warning restore CS0618

		internal static TResult Within<TResult>(string parent, Func<TResult> action)
		{
			try
			{
				return action();
			}
			catch (QueryRequestException ex)
			{
				throw ex.Within(parent);
			}
		}

		private static void EnsureWithinFilterLimit(IReadOnlyList<FilterNode> filters, int max)
		{
			var count = 0;
			var pending = new Stack<IReadOnlyList<FilterNode>>();
			pending.Push(filters);
			while (pending.TryPop(out var nodes))
			{
				foreach (var node in nodes)
				{
					if (++count > max)
					{
						throw new QueryRequestException("", $"A request can have at most {max} filters, groups included.");
					}
					if (node is GroupNode group)
					{
						pending.Push(group.Filters);
					}
				}
			}
		}

		private static void RequireAtLeastOne(int value, string name)
		{
			if (value < 1)
			{
				throw new InvalidOperationException($"{nameof(QueryShaperOptions)}: {name} must be at least 1.");
			}
		}

		private IReadOnlyList<FilterNode> ValidateNodes<T>(IReadOnlyList<FilterNode> nodes, string path, MemberFilter filter, int maxListValues,
			SelectorNames? names = null, Func<SelectorParseException, string, QueryRequestException?>? explain = null)
		{
			var resolved = names is null && !HasRelations && !InMemoryFunctions.AllInMemory ? null : new List<FilterNode>(nodes.Count);
			for (var i = 0; i < nodes.Count; i++)
			{
				var nodePath = $"{path}[{i}]";
				switch (nodes[i])
				{
					case null:
						throw new QueryRequestException(nodePath, "A filter can't be null.");
					case GroupNode group:
						var filters = ValidateNodes<T>(group.Filters, nodePath + ".filters", filter, maxListValues, names, explain);
						resolved?.Add(group with { Filters = filters });
						break;
					case ConditionNode condition:
						PropertySelector<T> field;
						try
						{
							field = GroupedRequests.Parse<T>(filter, condition.FieldText, names);
						}
						catch (SelectorParseException ex)
						{
							throw explain?.Invoke(ex, nodePath + ".field") ?? new QueryRequestException(nodePath + ".field", ex.Message, ex);
						}
						resolved?.Add(condition with { Field = field });
						if (_options.UnsupportedConditions.Count > 0)
						{
							var type = field.Type ?? SelectorExpressions.CreateMemberAccess(Expression.Parameter(typeof(T), "x"), field).Type;
							if (UnsupportedCondition.Problem(type, condition.Condition, _options.UnsupportedConditions, condition.FieldText) is { } problem)
							{
								throw new QueryRequestException(nodePath + ".condition", problem);
							}
						}
						if (condition.Value is { } value && value.GetKind() is FilterValueKind.Enumerable && ((List<object>)value).Count is var count && count > maxListValues)
						{
							throw new QueryRequestException(nodePath + ".value", $"A list can have at most {maxListValues} values, not {count}.");
						}
						break;
				}
			}
			return resolved ?? nodes;
		}
	}
}
