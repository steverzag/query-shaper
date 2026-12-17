using System.Linq.Expressions;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	internal sealed class CheckedCasts : ExpressionVisitor
	{
		private static readonly System.Reflection.ConstructorInfo RequestException = typeof(QueryRequestException).GetConstructor([typeof(string), typeof(string), typeof(Exception)])!;

		private string _path = "columns";

		internal static Expression WrapValue(Expression value, string path) => new CheckedCasts { _path = path }.Visit(value);

		internal static Expression Wrap(Expression rows, IReadOnlyList<TableColumn> columns, bool exactColumns)
		{
			var visitor = new CheckedCasts();
			if (rows is not MethodCallExpression { Method.Name: nameof(Queryable.Select) } select || select.Method.DeclaringType != typeof(Queryable)
				|| select.Arguments[1] is not UnaryExpression { Operand: LambdaExpression { Body: NewArrayExpression row } lambda })
			{
				return visitor.Visit(rows);
			}
			var source = visitor.Visit(select.Arguments[0]);
			var keys = columns.Count(c => c.Kind == TableColumnKind.Key);
			var values = row.Expressions.Select((value, i) =>
			{
				visitor._path = !exactColumns || row.Expressions.Count != columns.Count ? "columns"
					: i < keys ? $"groupBy[{i}]" : $"columns[{i - keys}]";
				return visitor.Visit(value);
			}).ToList();
			var rebuilt = Expression.Lambda(lambda.Type, row.Update(values), lambda.Parameters);
			return select.Update(null, [source, Expression.Quote(rebuilt)]);
		}

		protected override Expression VisitMethodCall(MethodCallExpression node)
		{
			if (CheckedRounds.TryGetValue(node.Method, out var round))
			{
				var mode = node.Arguments.Count == 3 ? Visit(node.Arguments[2]) : Expression.Constant(MidpointRounding.ToEven);
				return Expression.Call(round, Visit(node.Arguments[0]), Visit(node.Arguments[1]), mode, Expression.Constant(_path));
			}
			if (node.Method.DeclaringType != typeof(Queryable) || node.Arguments.Count < 2)
			{
				return base.VisitMethodCall(node);
			}
			var source = Visit(node.Arguments[0]);
			var saved = _path;
			_path = node.Method.Name switch
			{
				nameof(Queryable.Where) => IsGroups(node.Arguments[0].Type) ? "having" : "filters",
				nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending) => "order",
				nameof(Queryable.GroupBy) => "groupBy",
				_ => _path,
			};
			var rest = node.Arguments.Skip(1).Select(Visit).ToList();
			_path = saved;
			return node.Update(node.Object, [source!, .. rest!]);
		}

		protected override Expression VisitUnary(UnaryExpression node)
		{
			var visited = base.VisitUnary(node);
			if (visited is not UnaryExpression { NodeType: ExpressionType.ConvertChecked } convert
				|| (convert.Type != typeof(int) && convert.Type != typeof(long)))
			{
				return visited;
			}
			var name = convert.Type == typeof(int) ? SelectorDefaults.ToInt : SelectorDefaults.ToLong;
			var error = Expression.Parameter(typeof(OverflowException), "overflow");
			var detail = $"A value is out of the range of {name}(): it doesn't fit in {(convert.Type == typeof(int) ? "an int" : "a long")}.";
			return Expression.TryCatch(convert, Expression.Catch(error,
				Expression.Throw(Expression.New(RequestException, Expression.Constant(_path), Expression.Constant(detail), error), convert.Type)));
		}

		private static System.Reflection.MethodInfo DecimalRound => ((Func<decimal, int, MidpointRounding, string, decimal>)Round).Method;

		private static System.Reflection.MethodInfo DoubleRound => ((Func<double, int, MidpointRounding, string, double>)Round).Method;

		private static readonly Dictionary<System.Reflection.MethodInfo, System.Reflection.MethodInfo> CheckedRounds = new()
		{
			[((Func<decimal, int, decimal>)Math.Round).Method] = DecimalRound,
			[((Func<decimal, int, MidpointRounding, decimal>)Math.Round).Method] = DecimalRound,
			[((Func<decimal, int, decimal>)decimal.Round).Method] = DecimalRound,
			[((Func<decimal, int, MidpointRounding, decimal>)decimal.Round).Method] = DecimalRound,
			[((Func<double, int, double>)Math.Round).Method] = DoubleRound,
			[((Func<double, int, MidpointRounding, double>)Math.Round).Method] = DoubleRound,
		};

		private static decimal Round(decimal value, int digits, MidpointRounding mode, string path)
			=> digits is >= 0 and <= 28 ? Math.Round(value, digits, mode) : throw DigitsOutOfRange(path, digits, "28 for a decimal");

		private static double Round(double value, int digits, MidpointRounding mode, string path)
			=> digits is >= 0 and <= 15 ? Math.Round(value, digits, mode) : throw DigitsOutOfRange(path, digits, "15 for a double");

		private static QueryRequestException DigitsOutOfRange(string path, int digits, string range)
			=> new(path, $"The digits to round to must be from 0 to {range}, not {digits.ToString(System.Globalization.CultureInfo.InvariantCulture)}.");

		private static bool IsGroups(Type type)
			=> type.IsGenericType && type.GetGenericArguments()[0] is { IsGenericType: true } element
				&& element.GetGenericTypeDefinition() == typeof(IGrouping<,>);
	}
}
