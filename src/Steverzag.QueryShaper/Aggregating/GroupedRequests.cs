using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal static class GroupedRequests
	{
		internal sealed class GroupPlan<T>
		{
			private readonly ParameterExpression _group = Expression.Parameter(typeof(IGrouping<GroupByKeys, T>), "g");
			private readonly List<Expression> _aggregates = [];
			private readonly List<(Expression Value, bool Descending, string? Path)> _order = [];

			public required List<PropertySelector<T>> Keys { get; init; }
			public required List<Type> KeyTypes { get; init; }
			public Dictionary<int, Expression> FilledKeys { get; } = [];
			public HashSet<int> EnumNumberKeys { get; } = [];
			public required SelectorPolicy GroupPolicy { get; init; }
			public List<TableColumn> Columns { get; } = [];
			public IReadOnlyList<Expression>? Hidden { get; set; }
			public InMemoryTable? InMemory { get; set; }
			internal ParameterExpression Group => _group;
			internal bool HasOrder => _order.Count > 0;

			internal Expression KeyValue(int index)
				=> Expression.Property(Expression.Property(_group, nameof(IGrouping<GroupByKeys, T>.Key)), "GroupKey" + index);

			internal Expression Column(int index)
				=> index >= Keys.Count ? _aggregates[index - Keys.Count]
					: FilledKeys.TryGetValue(index, out var literal) ? literal
					: Expression.Convert(KeyValue(index), KeyTypes[index]);

			internal void AddAggregate(Expression value) => _aggregates.Add(value);

			internal List<(Expression Value, OrderDirection Direction, string Name)> Orders { get; } = [];

			internal void AddOrder(Expression value, OrderDirection direction, NullsPosition? nulls, string name, string path)
			{
				_order.AddRange(OrderKeys.For(value, direction, nulls).Select(o => (o.Key, o.Descending, (string?)path)));
				Orders.Add((value, direction, name));
			}

			internal void AddOrder(int column, OrderDirection direction, NullsPosition? nulls, string? path = null)
			{
				if (!FilledKeys.ContainsKey(column))
				{
					_order.AddRange(OrderKeys.For(Column(column), direction, nulls).Select(o => (o.Key, o.Descending, path)));
					Orders.Add((Column(column), direction, $"{Columns[column].Kind}:{Columns[column].Selector}"));
				}
			}

			public IQueryable<IGrouping<GroupByKeys, T>> Order(IQueryable<IGrouping<GroupByKeys, T>> groups)
			{
				var query = groups;
				var inMemory = groups.Provider is EnumerableQuery;
				for (var i = 0; i < _order.Count; i++)
				{
					var (value, descending, path) = _order[i];
					value = ParameterHolder.WithDateKinds(value);
					var method = (i == 0 ? "OrderBy" : "ThenBy") + (descending ? "Descending" : "");
					var call = Expression.Call(typeof(Queryable), method, [_group.Type, value.Type], query.Expression,
						Expression.Quote(Expression.Lambda(RequestPart.Mark(value, inMemory ? path : null), _group)));
					query = (IQueryable<IGrouping<GroupByKeys, T>>)query.Provider.CreateQuery(call);
				}
				return query;
			}

			internal IReadOnlyList<Expression> Values => Hidden
				?? [.. Enumerable.Range(0, Keys.Count).Select(ReadKey), .. _aggregates];

			private Expression ReadKey(int index) => EnumNumberKeys.Contains(index) ? Column(index) : KeyValue(index);

			internal Expression Read(Expression value) => EnumNumbers.Read(ParameterHolder.Comparable(value), EnumNumberKeys);

			public IQueryable<object?[]> Project(IQueryable<IGrouping<GroupByKeys, T>> groups)
			{
				var values = Values.Select(v => v.Type == typeof(object) ? v : Expression.Convert(Read(v), typeof(object)));
				var row = Expression.NewArrayInit(typeof(object), values);
				return groups.Select(Expression.Lambda<Func<IGrouping<GroupByKeys, T>, object?[]>>(row, _group));
			}
		}

		public static GroupPlan<T> Plan<T>(IReadOnlyList<string> groupBy, IReadOnlyList<string> aggregates, IReadOnlyList<TableOrder?> order,
			SelectorPolicy policy, QueryShaperOptions options, SelectorNames? names = null, bool inMemory = false)
		{
			if (groupBy.Count == 0 || groupBy.Count > options.MaxGroupKeys)
			{
				throw new QueryRequestException("groupBy", $"A table can group by at most {options.MaxGroupKeys} keys, not {groupBy.Count}.");
			}
			if (aggregates.Count > options.MaxColumns)
			{
				throw new QueryRequestException("columns", $"A table can have at most {options.MaxColumns} columns, not {aggregates.Count}.");
			}

			var row = Expression.Parameter(typeof(T), "x");
			var keys = new List<PropertySelector<T>>();
			var keyTypes = new List<Type>();
			var filledKeys = new Dictionary<int, Expression>();
			var enumNumberKeys = new List<int>();
			for (var i = 0; i < groupBy.Count; i++)
			{
				var text = groupBy[i] ?? throw new QueryRequestException($"groupBy[{i}]", "A key can't be null.");
				var key = ParseAt(() => Parse<T>(policy, text, names), $"groupBy[{i}]");
				var value = ParseAt(() => ValueEquality.Check(SelectorExpressions.CreateMemberAccess(row, key), text, options.UnsupportedConditions), $"groupBy[{i}]");
				if (KeyProblem(value.Type) is { } problem)
				{
					throw new QueryRequestException($"groupBy[{i}]", $"'{text}' can't be a key: {problem}");
				}
				var settled = inMemory ? ConstantValues.Settle(value, $"groupBy[{i}]") : value;
				if (inMemory && ConstantValues.IsConstant(settled) && (settled is not ConstantExpression { Value: not null } || settled != value || FilledAfterReading(value)))
				{
					filledKeys[i] = settled;
					key = (PropertySelector<T>)"0";
				}
				else if (EnumNumbers.IsFromEnum(value))
				{
					enumNumberKeys.Add(i);
				}
				keys.Add(key);
				keyTypes.Add(value.Type);
			}

			var plan = new GroupPlan<T> { Keys = keys, KeyTypes = keyTypes, GroupPolicy = HideKey<T>(policy) };
			plan.EnumNumberKeys.UnionWith(enumNumberKeys);
			foreach (var (index, value) in filledKeys)
			{
				plan.FilledKeys[index] = value;
			}
			for (var i = 0; i < keys.Count; i++)
			{
				plan.Columns.Add(new TableColumn(groupBy[i], TableColumnKind.Key, keyTypes[i]));
			}

			for (var i = 0; i < aggregates.Count; i++)
			{
				var path = $"columns[{i}]";
				var text = aggregates[i] ?? throw new QueryRequestException(path, "A column can't be null.");
				var aggregate = ParseOnGroup<T>(text, path, plan.GroupPolicy, policy, "With 'groupBy', columns are read on the group's rows, and the keys are already columns.", names, inMemory);
				var value = BuildColumn(plan.Group, aggregate, text, path, options);
				if (value.Type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(value.Type, out var element) && element is not null)
				{
					throw new QueryRequestException(path, QueryableExtensions.NotOneValuePerGroupMessage(text, value.Type, element));
				}
				if (WholeRows.Problem(value.Type) is { } problem)
				{
					throw new QueryRequestException(path, $"'{text}' can't be a column: {problem}");
				}
				plan.AddAggregate(inMemory ? ConstantValues.Settle(value, path) : value);
				plan.Columns.Add(new TableColumn(text, TableColumnKind.Aggregate, value.Type));
			}

			var computed = Enumerable.Range(0, plan.Columns.Count).Select(i => InMemoryFunctions.HasMarker(plan.Column(i))).ToList();
			if (computed.Contains(true) || filledKeys.Count > 0 || (inMemory && Enumerable.Range(0, plan.Columns.Count).Select(plan.Column).Any(FilledAfterReading)))
			{
				var values = Enumerable.Range(0, plan.Columns.Count).Select(plan.Column).ToList();
				var split = Split(plan.Group, values, plan.Columns,
					i => i < keys.Count ? $"groupBy[{i}]" : $"columns[{i - keys.Count}]", options);
				plan.Hidden = split.Hidden;
				plan.InMemory = split.Build();
			}

			AddOrders(plan, order, options, computed, policy, names);
			if (plan.InMemory is { Before: > 0 } or { After: > 0 } && !plan.HasOrder)
			{
				throw new QueryRequestException("order",
					"A column reads neighbor rows, so the table needs an order: order by a column, or group by a key that can be ordered.");
			}
			return plan;
		}

		internal static bool FilledAfterReading(Expression value)
		{
			if (!InMemoryFunctions.IsLiteral(value) || value is ConstantExpression { Value: null })
				return false;

			var type = Nullable.GetUnderlyingType(value.Type) ?? value.Type;
			if (type.IsEnum)
				return true;

			return Type.GetTypeCode(type) is not (TypeCode.Boolean or TypeCode.String or TypeCode.Decimal or TypeCode.Double or TypeCode.Single
				or TypeCode.Byte or TypeCode.SByte or TypeCode.Int16 or TypeCode.UInt16 or TypeCode.Int32 or TypeCode.UInt32
				or TypeCode.Int64 or TypeCode.UInt64);
		}

		internal static Expression BuildColumn<TRoot>(ParameterExpression root, PropertySelector<TRoot> selector, string text, string path, QueryShaperOptions options)
		{
			try
			{
				return ParseAt(() => ValueEquality.Check(SelectorExpressions.CreateMemberAccess(root, selector), text, options.UnsupportedConditions), path);
			}
			catch (InMemoryColumnException ex)
			{
				throw new QueryRequestException(path, $"'{text}' can't be a column: {ex.Message}", ex);
			}
		}

		internal static InMemorySplit Split(ParameterExpression row, IReadOnlyList<Expression> values, List<TableColumn> columns, Func<int, string> path, QueryShaperOptions options)
		{
			var split = new InMemorySplit(row);
			for (var i = 0; i < values.Count; i++)
			{
				int reach;
				try
				{
					var (type, before, after) = split.Add(values[i], path(i));
					columns[i] = columns[i] with { Type = type };
					reach = Math.Max(before, after);
				}
				catch (InMemoryColumnException ex)
				{
					throw new QueryRequestException(path(i), $"'{columns[i].Selector}' can't be a column: {ex.Message}", ex);
				}
				if (reach > options.MaxNeighborOffset)
				{
					throw new QueryRequestException(path(i),
						$"'{columns[i].Selector}' reads a row {reach} rows away, and a column can read at most {options.MaxNeighborOffset} rows away.");
				}
			}
			return split;
		}

		internal static void RejectComputedOrder(bool computed, TableColumn column, int orderIndex)
		{
			if (computed)
			{
				throw new QueryRequestException($"order[{orderIndex}].column",
					$"'{column.Selector}' is computed after the rows are read, so it can't be ordered. Order by a column it's computed from.");
			}
		}

		public static void RejectKeysInHaving<T>(IReadOnlyList<FilterNode> nodes, string path, SelectorPolicy groupPolicy, SelectorPolicy policy, SelectorNames? names = null)
		{
			for (var i = 0; i < nodes.Count; i++)
			{
				var nodePath = $"{path}[{i}]";
				switch (nodes[i])
				{
					case GroupNode node:
						RejectKeysInHaving<T>(node.Filters, nodePath + ".filters", groupPolicy, policy, names);
						break;
					case ConditionNode condition when ReadsKey<T>(condition.Field, groupPolicy, policy, names):
						throw new QueryRequestException(nodePath + ".field",
							$"'{condition.Field}' reads the group's key. Filter the keys in 'filters', before grouping.");
				}
			}
		}

		private static void AddOrders<T>(GroupPlan<T> plan, IReadOnlyList<TableOrder?> order, QueryShaperOptions options, IReadOnlyList<bool> computed,
			SelectorPolicy policy, SelectorNames? names)
		{
			var ordered = CheckOrder(order, plan.Columns, options, last => $"The column must be one of the keys or columns, from 0 to {last}",
				field => plan.Columns.Take(plan.Keys.Count).ToList().FindIndex(c => c.Selector == field) is var key and >= 0 ? key : null);
			for (var i = 0; i < ordered.Count; i++)
			{
				var (column, field, direction) = ordered[i];
				if (field is null)
				{
					RejectComputedOrder(computed[column], plan.Columns[column], i);
					if (column >= plan.Keys.Count && ConstantValues.IsConstant(plan.Column(column)))
						continue;
					plan.AddOrder(column, direction, options.OrderNulls, $"order[{i}].{(order[i]!.Column is null ? "field" : "column")}");
					continue;
				}
				var path = $"order[{i}].field";
				var selector = ParseOnGroup<T>(field, path, plan.GroupPolicy, policy,
					"Order by the key as 'groupBy' writes it, or by a value read on the group's rows, such as 'Count()'.", names, inMemory: true);
				var value = OrderValue(plan.Group, selector, field, path, options, perGroup: true);
				if (!ConstantValues.IsConstant(ConstantValues.Settle(value, path)))
					plan.AddOrder(value, direction, options.OrderNulls, "Field:" + field, path);
			}

			for (var key = 0; key < plan.Keys.Count; key++)
			{
				if (!ordered.Any(o => o.Column == key) && Sortability.IsSortable(plan.KeyTypes[key], options.UnsortableTypes))
				{
					plan.AddOrder(key, OrderDirection.Ascending, options.OrderNulls);
				}
			}
		}

		internal static Expression OrderValue<TRoot>(ParameterExpression root, PropertySelector<TRoot> selector, string field, string path, QueryShaperOptions options, bool perGroup = false)
		{
			Expression value;
			try
			{
				value = ParseAt(() => ValueEquality.Check(SelectorExpressions.CreateMemberAccess(root, selector), field, options.UnsupportedConditions), path);
			}
			catch (InMemoryColumnException ex)
			{
				throw new QueryRequestException(path, $"'{field}' can't be ordered: {ex.Message}", ex);
			}
			if (InMemoryFunctions.HasMarker(value))
			{
				throw new QueryRequestException(path, $"'{field}' is computed after the rows are read, so it can't be ordered. Order by a value it's computed from.");
			}
			if (perGroup && value.Type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(value.Type, out var element) && element is not null)
			{
				throw new QueryRequestException(path, QueryableExtensions.NotOneValuePerGroupMessage(field, value.Type, element));
			}
			if (Sortability.Problem(value.Type, options.UnsortableTypes, field) is { } problem)
			{
				throw new QueryRequestException(path, $"'{field}' can't be ordered: {problem}");
			}
			return value;
		}

		internal static List<(int Column, string? Field, OrderDirection Direction)> CheckOrder(IReadOnlyList<TableOrder?> order,
			IReadOnlyList<TableColumn> columns, QueryShaperOptions options, Func<int, string> range, Func<string, int?>? columnOf = null)
		{
			if (order.Count > options.MaxOrders)
			{
				throw new QueryRequestException("order", $"A request can have at most {options.MaxOrders} orders, not {order.Count}.");
			}

			var ordered = new Dictionary<int, int>();
			var result = new List<(int Column, string? Field, OrderDirection Direction)>(order.Count);
			for (var i = 0; i < order.Count; i++)
			{
				var item = order[i] ?? throw new QueryRequestException($"order[{i}]", "An order can't be null.");
				if (item.Column is not null && item.Field is not null)
				{
					throw new QueryRequestException($"order[{i}]", "An order takes a 'column' or a 'field', not both.");
				}
				if (item.Field is { } field && columnOf?.Invoke(field) is null)
				{
					if (string.IsNullOrWhiteSpace(field))
					{
						throw new QueryRequestException($"order[{i}].field", "The field can't be empty.");
					}
					result.Add((-1, field, item.Direction));
					continue;
				}
				var index = item.Column ?? columnOf?.Invoke(item.Field!)
					?? throw new QueryRequestException($"order[{i}]", "An order needs a 'column' (its index) or a 'field' (a selector).");
				var at = item.Column is null ? $"order[{i}].field" : $"order[{i}].column";
				if (index < 0 || index >= columns.Count)
				{
					throw new QueryRequestException(at, $"{range(columns.Count - 1)}, not {index}.");
				}
				if (!ordered.TryAdd(index, i))
				{
					throw new QueryRequestException(at, $"Column {index} is already ordered by order[{ordered[index]}].");
				}
				var column = columns[index];
				if (Sortability.Problem(column.Type, options.UnsortableTypes, column.Selector) is { } problem)
				{
					throw new QueryRequestException(at, $"'{column.Selector}' can't be ordered: {problem}");
				}
				result.Add((index, null, item.Direction));
			}
			return result;
		}

		internal static bool IsGroupable(Type type) => KeyProblem(type) is null;

		private static string? KeyProblem(Type type)
		{
			if (type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(type, out var element) && element is not null)
				return $"it's a collection of {TypeDisplay.Name(element)} values. Group by one value per row.";
			if (WholeRows.Problem(type) is { } problem)
				return problem;

			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			return !underlying.IsValueType && underlying != typeof(string) && underlying != typeof(byte[])
				? $"it's an object ({TypeDisplay.Name(underlying)}). Group by one of its members."
				: null;
		}

		internal static PropertySelector<TRoot> Parse<TRoot>(SelectorPolicy policy, string text, SelectorNames? names)
			=> InMemoryFunctions.AllInMemory ? policy.Parse<TRoot>(text, names ?? SelectorNames.Empty, InMemoryFunctions.RowFunctions)
				: names is null ? policy.Parse<TRoot>(text) : policy.Parse<TRoot>(text, names);

		internal static PropertySelector<TRoot> ParseColumn<TRoot>(SelectorPolicy policy, string text, SelectorNames? names)
			=> policy.Parse<TRoot>(text, names ?? SelectorNames.Empty, InMemoryFunctions.Set);

		private static SelectorPolicy HideKey<T>(SelectorPolicy policy)
			=> policy.Except((type, property) => type == typeof(IGrouping<GroupByKeys, T>) && property.Name == nameof(IGrouping<GroupByKeys, T>.Key));

		private static PropertySelector<IGrouping<GroupByKeys, T>> ParseOnGroup<T>(string text, string path, SelectorPolicy groupPolicy, SelectorPolicy policy, string keyHint, SelectorNames? names, bool inMemory)
		{
			try
			{
				return inMemory
					? ParseColumn<IGrouping<GroupByKeys, T>>(groupPolicy, text, names)
					: Parse<IGrouping<GroupByKeys, T>>(groupPolicy, text, names);
			}
			catch (SelectorParseException ex)
			{
				if (ReadsKey<T>(text, groupPolicy, policy, names))
				{
					throw new QueryRequestException(path, $"'{text}' reads the group's key. {keyHint}", ex) { SelectorCode = SelectorErrorCode.PropertyNotAvailable };
				}
				throw new QueryRequestException(path, ex.Message, ex);
			}
		}

		private static bool ReadsKey<T>(string text, SelectorPolicy groupPolicy, SelectorPolicy policy, SelectorNames? names)
		{
			try
			{
				Parse<IGrouping<GroupByKeys, T>>(groupPolicy, text, names);
				return false;
			}
			catch (SelectorParseException)
			{
			}
			try
			{
				Parse<IGrouping<GroupByKeys, T>>(policy, text, names);
				return true;
			}
			catch (SelectorParseException)
			{
				return false;
			}
		}

		private static TResult ParseAt<TResult>(Func<TResult> parse, string path)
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
