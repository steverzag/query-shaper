using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed class CheckedValues : ExpressionVisitor
	{
		private static readonly System.Reflection.ConstructorInfo RequestException = typeof(QueryRequestException).GetConstructor([typeof(string), typeof(string), typeof(DataError), typeof(Exception)])!;

		private string _path = "columns";

		internal static Expression WrapValue(Expression value, string path) => Guarded(new CheckedValues { _path = path }.Visit(value), path);

		internal static Expression Wrap(Expression rows, IReadOnlyList<TableColumn> columns, IReadOnlyList<string>? hidden)
		{
			var visitor = new CheckedValues();
			if (rows is not MethodCallExpression { Method.Name: nameof(Queryable.Select) } select || select.Method.DeclaringType != typeof(Queryable)
				|| select.Arguments[1] is not UnaryExpression { Operand: LambdaExpression { Body: NewArrayExpression row } lambda })
			{
				return visitor.Visit(rows);
			}
			var source = visitor.Visit(select.Arguments[0]);
			var keys = columns.Count(c => c.Kind == TableColumnKind.Key);
			var values = row.Expressions.Select((value, i) =>
			{
				visitor._path = hidden is not null ? (i < hidden.Count ? hidden[i] : "columns")
					: row.Expressions.Count != columns.Count ? "columns"
					: i < keys ? $"groupBy[{i}]" : $"columns[{i - keys}]";
				return Guarded(visitor.Visit(value), visitor._path);
			}).ToList();
			var rebuilt = Expression.Lambda(lambda.Type, row.Update(values), lambda.Parameters);
			return select.Update(null, [source, Expression.Quote(rebuilt)]);
		}

		protected override Expression VisitMethodCall(MethodCallExpression node)
			=> VisitCall(node) is var visited && visited is MethodCallExpression call && call.Method == node.Method ? FiniteNumbers.Of(call, _path) : visited;

		private Expression VisitCall(MethodCallExpression node)
		{
			if (RequestPart.TryRead(node, out var part, out var partPath))
				return At(partPath, part);

			if (CheckedRounds.TryGetValue(node.Method, out var round))
			{
				var mode = node.Arguments.Count == 3 ? Visit(node.Arguments[2]) : Expression.Constant(MidpointRounding.ToEven);
				return Expression.Call(round, Visit(node.Arguments[0]), Visit(node.Arguments[1]), mode, Expression.Constant(_path));
			}
			if (node.Method.DeclaringType == typeof(string) && node.Object is not null && Text(node) is { } text)
			{
				return text;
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
			var rest = node.Arguments.Skip(1).Select(argument => Guarded(Visit(argument)!)).ToList();
			_path = saved;
			return node.Update(node.Object, [source!, .. rest!]);
		}

		protected override MemberAssignment VisitMemberAssignment(MemberAssignment node)
			=> node.Member.DeclaringType == typeof(GroupByKeys) && node.Member.Name.StartsWith(KeyPrefix, StringComparison.Ordinal)
				? node.Update(At($"groupBy[{node.Member.Name[KeyPrefix.Length..]}]", node.Expression))
				: base.VisitMemberAssignment(node);

		private const string KeyPrefix = "GroupKey";

		private Expression At(string path, Expression value)
		{
			var saved = _path;
			_path = path;
			var visited = Guarded(Visit(value)!, path);
			_path = saved;
			return visited;
		}

		protected override Expression VisitBinary(BinaryExpression node)
			=> base.VisitBinary(node) is BinaryExpression visited ? FiniteNumbers.IsReal(visited.Type) ? FiniteNumbers.Of(visited, _path) : CheckedArithmetic.Of(visited) : node;

		protected override Expression VisitUnary(UnaryExpression node)
		{
			var visited = base.VisitUnary(node);
			if (visited is UnaryExpression { NodeType: ExpressionType.Negate } negate)
			{
				return CheckedArithmetic.Of(negate);
			}
			if (visited is not UnaryExpression { NodeType: ExpressionType.ConvertChecked } convert
				|| (convert.Type != typeof(int) && convert.Type != typeof(long)))
			{
				return visited;
			}
			var name = convert.Type == typeof(int) ? SelectorDefaults.ToInt : SelectorDefaults.ToLong;
			var error = Expression.Parameter(typeof(OverflowException), "overflow");
			var detail = $"A value is out of the range of {name}(): it doesn't fit in {(convert.Type == typeof(int) ? "an int" : "a long")}.";
			return Expression.TryCatch(convert, Expression.Catch(error,
				Expression.Throw(Expression.New(RequestException, Expression.Constant(_path), Expression.Constant(detail), Expression.Constant(DataError.Overflow), error), convert.Type)));
		}

		// What a value computed from a row can throw becomes a request error at its path.
		private static Expression Guarded(Expression value, string path)
			=> value is ParameterExpression or ConstantExpression or MemberExpression ? value
				: Expression.TryCatch(value, Expression.Catch(Error, Expression.Call(FailMethod.MakeGenericMethod(value.Type), Error, Expression.Constant(path))));

		private Expression Guarded(Expression argument)
			=> argument is UnaryExpression { NodeType: ExpressionType.Quote, Operand: LambdaExpression lambda }
				? Expression.Quote(Expression.Lambda(lambda.Type, Guarded(lambda.Body, _path), lambda.Parameters))
				: argument;

		private static readonly ParameterExpression Error = Expression.Parameter(typeof(Exception), "error");
		private static readonly System.Reflection.MethodInfo FailMethod = ((Func<Exception, string, object>)Fail<object>).Method.GetGenericMethodDefinition();

		private static T Fail<T>(Exception error, string path)
		{
			if (DataErrors.Recognize(error, []) is { } recognized)
				throw new QueryRequestException(path, DataErrors.Detail(recognized), recognized, error);
			System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(error);
			return default!;
		}

		private Expression? Text(MethodCallExpression node)
		{
			switch (node.Method.Name)
			{
				case nameof(string.Substring):
					return Expression.Call(((Func<string?, int?, int?, bool, string, string?>)Substring).Method, Visit(node.Object)!, Index(node.Arguments[0]),
						node.Arguments.Count == 2 ? Index(node.Arguments[1]) : Expression.Constant(null, typeof(int?)),
						Expression.Constant(node.Arguments.Count == 2), Expression.Constant(_path));
				case nameof(string.Replace) when node.Arguments.Count == 2 && node.Arguments[0].Type == typeof(string):
					return Expression.Call(((Func<string?, string?, string?, string?>)Replace).Method, Visit(node.Object)!, Visit(node.Arguments[0])!, Visit(node.Arguments[1])!);
				case nameof(string.IndexOf) when node.Arguments[0] is { NodeType: not ExpressionType.Constant } argument && argument.Type == typeof(string):
					var given = Expression.Call(((Func<string?, string, string>)Given).Method, Visit(argument)!, Expression.Constant(_path));
					return node.Update(Visit(node.Object), [given, .. node.Arguments.Skip(1)]);
				case nameof(string.Contains) or nameof(string.StartsWith) or nameof(string.EndsWith)
					when node.Arguments[0] is { NodeType: not ExpressionType.Constant } sought && sought.Type == typeof(string):
					var value = Expression.Variable(typeof(string), "sought");
					return Expression.Block([value], Expression.Assign(value, Visit(sought)!),
						Expression.AndAlso(Expression.NotEqual(value, Expression.Constant(null, typeof(string))),
							node.Update(Visit(node.Object), [value, .. node.Arguments.Skip(1)])));
				default:
					return null;
			}
		}

		private Expression Index(Expression argument)
			=> argument is UnaryExpression { NodeType: ExpressionType.Convert, Operand: var operand } && Nullable.GetUnderlyingType(operand.Type) is not null
				? Expression.Convert(Visit(operand)!, typeof(int?))
				: Expression.Convert(Visit(argument)!, typeof(int?));

		// Past the end of the text there is nothing more to read, as in a database.
		private static string? Substring(string? text, int? start, int? length, bool hasLength, string path)
		{
			if (text is null || start is null || (hasLength && length is null))
				return null;
			if (start < 0 || length < 0)
				throw new QueryRequestException(path, $"Substring()'s {(start < 0 ? "start" : "length")} can't be negative, and a row gives {(start < 0 ? start : length)?.ToString(System.Globalization.CultureInfo.InvariantCulture)}.", DataError.InvalidArgument);
			var from = Math.Min(start.Value, text.Length);
			return text.Substring(from, Math.Min(length ?? int.MaxValue, text.Length - from));
		}

		private static string? Replace(string? text, string? old, string? replacement)
			=> text is null || old is null || replacement is null ? null : old.Length == 0 ? text : text.Replace(old, replacement);

		private static string Given(string? argument, string path)
			=> argument ?? throw new QueryRequestException(path, "IndexOf() needs a text to look for, and a row gives null.", DataError.InvalidArgument);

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
			=> new(path, $"The digits to round to must be from 0 to {range}, not {digits.ToString(System.Globalization.CultureInfo.InvariantCulture)}.", DataError.DigitsOutOfRange);

		private static bool IsGroups(Type type)
			=> type.IsGenericType && type.GetGenericArguments()[0] is { IsGenericType: true } element
				&& element.GetGenericTypeDefinition() == typeof(IGrouping<,>);
	}
}
