using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.MetaData;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Ordering;

namespace Steverzag.QueryShaper.Aggregating
{
	internal static class GroupedRequests
	{
		internal sealed class GroupPlan<T>
		{
			private readonly ParameterExpression _group = Expression.Parameter(typeof(IGrouping<GroupByKeys, T>), "g");
			private readonly List<Expression> _aggregates = [];
			private readonly List<(Expression Value, bool Descending)> _order = [];

			public required List<PropertySelector<T>> Keys { get; init; }
			public required List<Type> KeyTypes { get; init; }
			public required MemberFilter GroupFilter { get; init; }
			public List<GroupColumn> Columns { get; } = [];
			internal ParameterExpression Group => _group;

			internal Expression KeyValue(int index)
				=> Expression.Property(Expression.Property(_group, nameof(IGrouping<GroupByKeys, T>.Key)), "GroupKey" + index);

			internal Expression Column(int index)
				=> index < Keys.Count ? Expression.Convert(KeyValue(index), KeyTypes[index]) : _aggregates[index - Keys.Count];

			internal void AddAggregate(Expression value) => _aggregates.Add(value);

			internal void AddOrder(int column, OrderDirection direction, NullsPosition? nulls)
				=> _order.AddRange(OrderKeys.For(Column(column), direction, nulls));

			public IQueryable<IGrouping<GroupByKeys, T>> Order(IQueryable<IGrouping<GroupByKeys, T>> groups)
			{
				var query = groups;
				for (var i = 0; i < _order.Count; i++)
				{
					var (value, descending) = _order[i];
					var method = (i == 0 ? "OrderBy" : "ThenBy") + (descending ? "Descending" : "");
					var call = Expression.Call(typeof(Queryable), method, [_group.Type, value.Type], query.Expression,
						Expression.Quote(Expression.Lambda(value, _group)));
					query = (IQueryable<IGrouping<GroupByKeys, T>>)query.Provider.CreateQuery(call);
				}
				return query;
			}

			public IQueryable<object?[]> Project(IQueryable<IGrouping<GroupByKeys, T>> groups)
			{
				var values = Enumerable.Range(0, Keys.Count).Select(KeyValue)
					.Concat(_aggregates.Select(a => (Expression)Expression.Convert(a, typeof(object))));
				var row = Expression.NewArrayInit(typeof(object), values);
				return groups.Select(Expression.Lambda<Func<IGrouping<GroupByKeys, T>, object?[]>>(row, _group));
			}
		}

		public static GroupPlan<T> Plan<T>(GroupRequest request, MemberFilter memberFilter, QueryShaperOptions options)
		{
			if (request.GroupBy.Count == 0 || request.GroupBy.Count > options.MaxGroupKeys)
			{
				throw new QueryRequestException("groupBy", $"A grouped request needs between 1 and {options.MaxGroupKeys} keys, not {request.GroupBy.Count}.");
			}
			if (request.Aggregates.Count > options.MaxAggregates)
			{
				throw new QueryRequestException("aggregates", $"A grouped request can have at most {options.MaxAggregates} aggregates, not {request.Aggregates.Count}.");
			}

			var row = Expression.Parameter(typeof(T), "x");
			var keys = new List<PropertySelector<T>>();
			var keyTypes = new List<Type>();
			for (var i = 0; i < request.GroupBy.Count; i++)
			{
				var text = request.GroupBy[i] ?? throw new QueryRequestException($"groupBy[{i}]", "A key can't be null.");
				var key = ParseAt(() => memberFilter.Parse<T>(text), $"groupBy[{i}]");
				var type = SelectorExpressions.CreateMemberAccess(row, key).Type;
				if (KeyProblem(type) is { } problem)
				{
					throw new QueryRequestException($"groupBy[{i}]", $"'{text}' can't be a key: {problem}");
				}
				keys.Add(key);
				keyTypes.Add(type);
			}

			var plan = new GroupPlan<T> { Keys = keys, KeyTypes = keyTypes, GroupFilter = HideKey<T>(memberFilter) };
			for (var i = 0; i < keys.Count; i++)
			{
				plan.Columns.Add(new GroupColumn(request.GroupBy[i], GroupColumnKind.Key, keyTypes[i]));
			}

			for (var i = 0; i < request.Aggregates.Count; i++)
			{
				var path = $"aggregates[{i}]";
				var text = request.Aggregates[i] ?? throw new QueryRequestException(path, "An aggregate can't be null.");
				var aggregate = ParseOnGroup<T>(text, path, plan.GroupFilter, memberFilter,
					"Aggregates are read on the group's rows, and the keys are already columns.");
				var value = SelectorExpressions.CreateMemberAccess(plan.Group, aggregate);
				if (value.Type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(value.Type, out var element) && element is not null)
				{
					throw new QueryRequestException(path, QueryableExtensions.NotOneValuePerGroupMessage(text, value.Type, element));
				}
				plan.AddAggregate(value);
				plan.Columns.Add(new GroupColumn(text, GroupColumnKind.Aggregate, value.Type));
			}

			AddOrders(plan, request.Order, options);
			return plan;
		}

		public static void RejectKeysInHaving<T>(IReadOnlyList<FilterNode> nodes, string path, MemberFilter groupFilter, MemberFilter memberFilter)
		{
			for (var i = 0; i < nodes.Count; i++)
			{
				var nodePath = $"{path}[{i}]";
				switch (nodes[i])
				{
					case GroupNode node:
						RejectKeysInHaving<T>(node.Filters, nodePath + ".filters", groupFilter, memberFilter);
						break;
					case ConditionNode condition when ReadsKey<T>(condition.FieldText, groupFilter, memberFilter):
						throw new QueryRequestException(nodePath + ".field",
							$"'{condition.FieldText}' reads the group's key. Filter the keys in 'filters', before grouping.");
				}
			}
		}

		private static void AddOrders<T>(GroupPlan<T> plan, IReadOnlyList<GroupOrder> order, QueryShaperOptions options)
		{
			if (order.Count > options.MaxOrders)
			{
				throw new QueryRequestException("order", $"A request can have at most {options.MaxOrders} orders, not {order.Count}.");
			}

			var ordered = new Dictionary<int, int>();
			for (var i = 0; i < order.Count; i++)
			{
				var item = order[i] ?? throw new QueryRequestException($"order[{i}]", "An order can't be null.");
				if (item.Column < 0 || item.Column >= plan.Columns.Count)
				{
					throw new QueryRequestException($"order[{i}].column",
						$"The column must be one of the keys or aggregates, from 0 to {plan.Columns.Count - 1}, not {item.Column}.");
				}
				if (!ordered.TryAdd(item.Column, i))
				{
					throw new QueryRequestException($"order[{i}].column", $"Column {item.Column} is already ordered by order[{ordered[item.Column]}].");
				}
				var column = plan.Columns[item.Column];
				if (Sortability.Problem(column.Type, options.UnsortableTypes, column.Selector) is { } problem)
				{
					throw new QueryRequestException($"order[{i}].column", $"'{column.Selector}' can't be ordered: {problem}");
				}
				plan.AddOrder(item.Column, item.Direction, options.OrderNulls);
			}

			for (var key = 0; key < plan.Keys.Count; key++)
			{
				if (!ordered.ContainsKey(key) && Sortability.IsSortable(plan.KeyTypes[key], options.UnsortableTypes))
				{
					plan.AddOrder(key, OrderDirection.Ascending, options.OrderNulls);
				}
			}
		}

		internal static bool IsGroupable(Type type) => KeyProblem(type) is null;

		private static string? KeyProblem(Type type)
		{
			if (type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(type, out var element) && element is not null)
				return $"it's a collection of {TypeDisplay.Name(element)} values. Group by one value per row.";

			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			return !underlying.IsValueType && underlying != typeof(string) && underlying != typeof(byte[])
				? $"it's an object ({TypeDisplay.Name(underlying)}). Group by one of its members."
				: null;
		}

		private static MemberFilter HideKey<T>(MemberFilter memberFilter)
			=> memberFilter.Except((type, property) => type == typeof(IGrouping<GroupByKeys, T>) && property.Name == nameof(IGrouping<GroupByKeys, T>.Key));

		private static PropertySelector<IGrouping<GroupByKeys, T>> ParseOnGroup<T>(string text, string path, MemberFilter groupFilter, MemberFilter memberFilter, string keyHint)
		{
			try
			{
				return groupFilter.Parse<IGrouping<GroupByKeys, T>>(text);
			}
			catch (SelectorParseException ex)
			{
				if (ReadsKey<T>(text, groupFilter, memberFilter))
				{
					throw new QueryRequestException(path, $"'{text}' reads the group's key. {keyHint}", ex);
				}
				throw new QueryRequestException(path, ex.Message, ex);
			}
		}

		private static bool ReadsKey<T>(string text, MemberFilter groupFilter, MemberFilter memberFilter)
		{
			try
			{
				groupFilter.Parse<IGrouping<GroupByKeys, T>>(text);
				return false;
			}
			catch (SelectorParseException)
			{
			}
			try
			{
				memberFilter.Parse<IGrouping<GroupByKeys, T>>(text);
				return true;
			}
			catch (SelectorParseException)
			{
				return false;
			}
		}

		private static PropertySelector<T> ParseAt<T>(Func<PropertySelector<T>> parse, string path)
		{
			try
			{
				return parse();
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException(path, ex.Message, ex);
			}
		}
	}
}
