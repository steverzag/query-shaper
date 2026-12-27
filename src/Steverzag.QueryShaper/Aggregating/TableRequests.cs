using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal static class TableRequests
	{
		internal sealed class RowPlan<T>
		{
			public required ParameterExpression Row { get; init; }
			public List<PropertySelector<T>> Selectors { get; } = [];
			public List<Expression> Values { get; } = [];
			public List<TableColumn> Columns { get; } = [];
			public List<OrderParameters<T>> Order { get; } = [];
			public List<(string Text, string Path)> OrderNames { get; } = [];
			public List<bool> Computed { get; } = [];
			public IReadOnlyList<Expression>? Hidden { get; set; }
			public InMemoryTable? InMemory { get; set; }

			public Expression? Key { get; set; }

			public bool ReadsRow => (Hidden ?? Values).Any(v => RowFinder.Reads(v, Row));

			public IQueryable<object?[]> Project(IQueryable<T> rows)
			{
				var projected = (Hidden ?? Values).Select(v => (Expression)Expression.Convert(EnumNumbers.Read(ParameterHolder.Comparable(v)), typeof(object))).ToList();
				if (Key is not null)
				{
					var key = Expression.Convert(Key, typeof(object));
					if (projected.Count == 0)
						projected.Add(Expression.Call(KeepRowMethod, key, Expression.Constant(null)));
					else
						projected[0] = Expression.Call(KeepRowMethod, key, projected[0]);
				}
				var values = Expression.NewArrayInit(typeof(object), projected);
				return rows.Select(Expression.Lambda<Func<T, object?[]>>(values, Row));
			}
		}

		private static readonly System.Reflection.MethodInfo KeepRowMethod = typeof(TableRequests).GetMethod(nameof(KeepRow), System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!;

		private static object? KeepRow(object? key, object? value) => value;

		private sealed class RowFinder(ParameterExpression row) : ExpressionVisitor
		{
			private bool _found;

			public static bool Reads(Expression value, ParameterExpression row)
			{
				var finder = new RowFinder(row);
				finder.Visit(value);
				return finder._found;
			}

			protected override Expression VisitParameter(ParameterExpression node)
			{
				_found |= node == row;
				return node;
			}
		}

		public static RowPlan<T> PlanRows<T>(TableRequest request, SelectorPolicy policy, QueryShaperOptions options, SelectorNames? names)
		{
			if (request.Having.Count > 0)
			{
				throw new QueryRequestException("having", "'having' filters groups, and this table has no 'groupBy'. Filter the rows in 'filters'.");
			}
			if (request.Columns.Count == 0 || request.Columns.Count > options.MaxColumns)
			{
				throw new QueryRequestException("columns", $"A table without 'groupBy' needs between 1 and {options.MaxColumns} columns, not {request.Columns.Count}.");
			}

			var plan = new RowPlan<T> { Row = Expression.Parameter(typeof(T), "x") };
			for (var i = 0; i < request.Columns.Count; i++)
			{
				var path = $"columns[{i}]";
				var text = request.Columns[i] ?? throw new QueryRequestException(path, "A column can't be null.");
				PropertySelector<T> selector;
				try
				{
					selector = GroupedRequests.ParseColumn<T>(policy, text, names);
				}
				catch (SelectorParseException ex)
				{
					if (IsOneValueOverTheRows<T>(text, policy, names))
					{
						throw new QueryRequestException(path,
							$"'{text}' is read over all the rows, and a table without 'groupBy' has one value per row. Name it in 'let' and use it as ':name', or group the rows.", ex) { SelectorCode = SelectorErrorCode.Other };
					}
					throw new QueryRequestException(path, ex.Message, ex);
				}

				var value = GroupedRequests.BuildColumn(plan.Row, selector, text, path, options);
				if (ColumnProblem(value.Type, text) is { } problem)
				{
					throw new QueryRequestException(path, $"'{text}' can't be a column: {problem}");
				}
				plan.Selectors.Add(selector);
				plan.Values.Add(ConstantValues.Settle(value, path));
				plan.Computed.Add(InMemoryFunctions.HasMarker(value));
				plan.Columns.Add(new TableColumn(text, TableColumnKind.Value, value.Type));
			}

			if (plan.Computed.Contains(true) || plan.Values.Any(GroupedRequests.FilledAfterReading))
			{
				var split = GroupedRequests.Split(plan.Row, plan.Values, plan.Columns, i => $"columns[{i}]", options);
				plan.Hidden = split.Hidden;
				plan.InMemory = split.Build();
			}

			var ordered = GroupedRequests.CheckOrder(request.Order, plan.Columns, options, last => $"The column must be one of the columns, from 0 to {last}");
			for (var i = 0; i < ordered.Count; i++)
			{
				var (column, field, direction) = ordered[i];
				if (field is null)
				{
					GroupedRequests.RejectComputedOrder(plan.Computed[column], plan.Columns[column], i);
					if (ConstantValues.IsConstant(plan.Values[column]))
						continue;
					plan.Order.Add(new OrderParameters<T>(plan.Selectors[column], direction));
					plan.OrderNames.Add((plan.Columns[column].Selector, $"order[{i}].column"));
					continue;
				}
				var path = $"order[{i}].field";
				PropertySelector<T> selector;
				try
				{
					selector = GroupedRequests.ParseColumn<T>(policy, field, names);
				}
				catch (SelectorParseException ex)
				{
					throw new QueryRequestException(path, ex.Message, ex);
				}
				var value = GroupedRequests.OrderValue(plan.Row, selector, field, path, options);
				if (ConstantValues.IsConstant(ConstantValues.Settle(value, path)))
					continue;
				plan.Order.Add(new OrderParameters<T>(selector, direction));
				plan.OrderNames.Add((field, path));
			}
			return plan;
		}

		private static bool IsOneValueOverTheRows<T>(string text, SelectorPolicy policy, SelectorNames? names)
		{
			try
			{
				var rows = Expression.Parameter(typeof(IEnumerable<T>), "rows");
				var type = SelectorExpressions.CreateMemberAccess(rows, GroupedRequests.Parse<IEnumerable<T>>(policy, text, names)).Type;
				return type == typeof(byte[]) || !SelectorExpressions.TryGetEnumerableElementType(type, out var element) || element is null;
			}
			catch (SelectorParseException)
			{
				return false;
			}
		}

		private static string? ColumnProblem(Type type, string text)
		{
			if (type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(type, out var element) && element is not null)
				return $"it's a collection of {TypeDisplay.Name(element)} values. A column is one value per row: aggregate it, for example '{text}|Count()'.";
			if (WholeRows.Problem(type) is { } problem)
				return problem;

			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			return !underlying.IsValueType && underlying != typeof(string) && underlying != typeof(byte[])
				? $"it's an object ({TypeDisplay.Name(underlying)}). Pick one of its members."
				: null;
		}
	}
}
