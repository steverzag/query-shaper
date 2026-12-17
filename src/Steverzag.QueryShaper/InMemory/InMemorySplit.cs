using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal sealed class InMemoryTable(Func<object?[][], int, object?[]> compute, int before, int after)
	{
		public Func<object?[][], int, object?[]> Compute { get; } = compute;
		public int Before { get; } = before;
		public int After { get; } = after;
		public IReadOnlyList<int> NeighborColumns { get; init; } = [];
		public IReadOnlyList<string> HiddenPaths { get; init; } = [];
	}

	internal sealed class InMemorySplit(ParameterExpression row)
	{
		private readonly ParameterExpression _rows = Expression.Parameter(typeof(object?[][]), "rows");
		private readonly ParameterExpression _index = Expression.Parameter(typeof(int), "i");
		private readonly List<Expression> _hidden = [];
		private readonly Dictionary<string, int> _hiddenByText = new(StringComparer.Ordinal);
		private readonly List<string> _hiddenPaths = [];
		private readonly List<(Expression Value, string Path)> _columns = [];
		private readonly List<int> _neighbors = [];
		private int _before;
		private int _after;
		private string _path = "columns";

		public IReadOnlyList<Expression> Hidden => _hidden;

		public (Type Type, int Before, int After) Add(Expression column, string path)
		{
			_path = path;
			if (MarkerInLambda.Finds(column))
			{
				throw new InMemoryColumnException(InsideArgument);
			}
			var rewriter = new Rewriter(this);
			Expression computed;
			try
			{
				computed = rewriter.Rewrite(column, _index, 0, 0);
			}
			catch (Exception e) when (e is ArgumentException or InvalidOperationException)
			{
				throw new InMemoryColumnException("its parts don't fit together once they're read. Compute it in a simpler way.");
			}
			if (rewriter.Before > 0 || rewriter.After > 0)
			{
				_neighbors.Add(_columns.Count);
			}
			_columns.Add((computed, path));
			_before = Math.Max(_before, rewriter.Before);
			_after = Math.Max(_after, rewriter.After);
			return (computed.Type, rewriter.Before, rewriter.After);
		}

		public InMemoryTable Build()
		{
			var values = Expression.NewArrayInit(typeof(object), _columns.Select(c => Expression.Convert(CheckedValues.WrapValue(c.Value, c.Path), typeof(object))));
			var compute = Expression.Lambda<Func<object?[][], int, object?[]>>(values, _rows, _index).Compile();
			return new InMemoryTable(compute, _before, _after) { NeighborColumns = _neighbors, HiddenPaths = _hiddenPaths };
		}

		private Expression Hide(Expression expression, Expression index)
		{
			if (InMemoryFunctions.IsLiteral(expression))
			{
				return expression;
			}
			if (expression is MemberExpression { Member: PropertyInfo { Name: "Value" } } member
				&& member.Expression is { } nullable && Nullable.GetUnderlyingType(nullable.Type) is not null)
			{
				return Expression.Property(Hide(nullable, index), "Value");
			}
			if (expression is UnaryExpression { NodeType: ExpressionType.Convert } convert && convert.Operand.Type == typeof(object))
			{
				return Expression.Convert(Hide(convert.Operand, index), convert.Type);
			}
			if (FreeParameters.Of(expression).Any(parameter => parameter != row))
			{
				throw new InMemoryColumnException(InsideArgument);
			}
			if (expression.Type != typeof(string) && expression.Type != typeof(byte[])
				&& SelectorExpressions.TryGetEnumerableElementType(expression.Type, out var element) && element is not null)
			{
				throw new InMemoryColumnException($"it reads a collection of {TypeDisplay.Name(element)} values after reading. Aggregate it first, for example with '|Count()'.");
			}

			var text = expression.ToString();
			var shareable = !text.Contains("value(", StringComparison.Ordinal);
			if (!shareable || !_hiddenByText.TryGetValue(text, out var slot))
			{
				slot = _hidden.Count;
				_hidden.Add(expression);
				_hiddenPaths.Add(_path);
				if (shareable)
				{
					_hiddenByText[text] = slot;
				}
			}
			return Expression.Convert(
				Expression.ArrayIndex(Expression.ArrayIndex(_rows, index), Expression.Constant(slot)), expression.Type);
		}

		private sealed class Rewriter(InMemorySplit split) : ExpressionVisitor
		{
			private Expression _index = null!;
			private int _back;
			private int _forward;

			public int Before { get; private set; }
			public int After { get; private set; }

			public Expression Rewrite(Expression expression, Expression index, int back, int forward)
			{
				var (previousIndex, previousBack, previousForward) = (_index, _back, _forward);
				(_index, _back, _forward) = (index, back, forward);
				Before = Math.Max(Before, back);
				After = Math.Max(After, forward);
				try
				{
					return Visit(expression)!;
				}
				finally
				{
					(_index, _back, _forward) = (previousIndex, previousBack, previousForward);
				}
			}

			public override Expression? Visit(Expression? node)
			{
				if (node is null)
				{
					return null;
				}
				if (InMemoryFunctions.TryGetMarker(node, out var step, out var parts))
				{
					return Step(step, parts);
				}
				if (!InMemoryFunctions.HasMarker(node))
				{
					return split.Hide(node, _index);
				}
				return base.Visit(node);
			}

			private Expression Step(InMemoryStep step, IReadOnlyList<Expression> parts)
			{
				switch (step)
				{
					case RowStep row:
						var values = new Dictionary<ParameterExpression, Expression>();
						var rewritten = parts.Select(part => Rewrite(part, _index, _back, _forward)).ToList();
						var isNull = Unwrap(rewritten, row.StandIns.Select(s => s.Type).ToList(), out var unwrapped);
						for (var i = 0; i < parts.Count; i++)
						{
							values[row.StandIns[i]] = unwrapped[i];
						}
						var body = new Replacer(values).Visit(row.Body)!;
						return isNull is null ? body : Guarded(isNull, body);

					case NeighborStep neighbor:
						var offset = Expression.Constant(neighbor.Offset);
						var index = neighbor.Next ? Expression.Add(_index, offset) : Expression.Subtract(_index, offset);
						var read = Rewrite(parts[0], index,
							_back + (neighbor.Next ? 0 : neighbor.Offset), _forward + (neighbor.Next ? neighbor.Offset : 0));
						var inRange = Expression.AndAlso(
							Expression.GreaterThanOrEqual(index, Expression.Constant(0)),
							Expression.LessThan(index, Expression.ArrayLength(split._rows)));
						var lifted = InMemoryFunctions.Lift(read.Type)!;
						return Expression.Condition(inRange,
							read.Type == lifted ? read : Expression.Convert(read, lifted),
							Expression.Constant(null, lifted));

					default:
						throw new InvalidOperationException($"Unknown in-memory step {step.GetType().Name}.");
				}
			}

			protected override Expression VisitLambda<T>(Expression<T> node)
				=> throw new InMemoryColumnException(InsideArgument);

			protected override Expression VisitBinary(BinaryExpression node)
			{
				var left = Visit(node.Left)!;
				var right = Visit(node.Right)!;

				if (node.NodeType == ExpressionType.Divide)
				{
					return SafeDivide(left, right);
				}
				if (left.Type == node.Left.Type && right.Type == node.Right.Type)
				{
					return node.Update(left, node.Conversion, right);
				}
				if (node.NodeType == ExpressionType.Coalesce)
				{
					return Expression.Coalesce(left, right.Type == InMemoryFunctions.Lift(left.Type) ? right : Expression.Convert(right, Nullable.GetUnderlyingType(left.Type) ?? left.Type));
				}
				var (liftedLeft, liftedRight) = (ToNullable(left), ToNullable(right));
				return Expression.MakeBinary(node.NodeType, liftedLeft, liftedRight, liftToNull: false, node.Method);
			}

			protected override Expression VisitUnary(UnaryExpression node)
			{
				var operand = Visit(node.Operand)!;
				if (operand.Type == node.Operand.Type)
				{
					return node.Update(operand);
				}
				var type = InMemoryFunctions.Lift(node.Type)!;
				return node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked
					? Expression.Convert(operand, node.Type.IsValueType ? type : node.Type)
					: Expression.MakeUnary(node.NodeType, operand, type);
			}

			protected override Expression VisitConditional(ConditionalExpression node)
			{
				var test = Visit(node.Test)!;
				var ifTrue = Visit(node.IfTrue)!;
				var ifFalse = Visit(node.IfFalse)!;
				if (test.Type != typeof(bool))
				{
					test = Expression.Equal(test, Expression.Constant(true, test.Type));
				}
				var type = ifTrue.Type == node.Type && ifFalse.Type == node.Type ? node.Type : InMemoryFunctions.Lift(node.Type)!;
				return Expression.Condition(test,
					ifTrue.Type == type ? ifTrue : Expression.Convert(ifTrue, type),
					ifFalse.Type == type ? ifFalse : Expression.Convert(ifFalse, type), type);
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				var target = Visit(node.Expression);
				if (target is null || target.Type == node.Expression!.Type)
				{
					return node.Update(target);
				}
				return Unwrap([target], [node.Expression.Type], out var values) is { } isNull
					? Guarded(isNull, node.Update(values[0]))
					: node.Update(values[0]);
			}

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				var target = Visit(node.Object);
				var arguments = node.Arguments.Select(a => Visit(a)!).ToList();
				var changed = (target is not null && target.Type != node.Object!.Type)
					|| arguments.Where((a, i) => a.Type != node.Arguments[i].Type).Any();
				if (!changed)
				{
					return node.Update(target, arguments);
				}

				var inputs = new List<Expression>(arguments);
				if (target is not null)
				{
					inputs.Insert(0, target);
				}
				var expected = new List<Type>(node.Arguments.Select(a => a.Type));
				if (node.Object is not null)
				{
					expected.Insert(0, node.Object.Type);
				}

				var isNull = Unwrap(inputs, expected, out var values);
				var call = node.Object is null ? node.Update(null, values) : node.Update(values[0], values.Skip(1));
				return isNull is null ? call : Guarded(isNull, call);
			}

			private static Expression? Unwrap(IReadOnlyList<Expression> inputs, IReadOnlyList<Type> expected, out IReadOnlyList<Expression> values)
			{
				var tests = new List<Expression>();
				var unwrapped = new List<Expression>();
				for (var i = 0; i < inputs.Count; i++)
				{
					var (input, type) = (inputs[i], expected[i]);
					if (input.Type != type && Nullable.GetUnderlyingType(input.Type) == type)
					{
						tests.Add(Expression.Equal(input, Expression.Constant(null, input.Type)));
						unwrapped.Add(Expression.Property(input, "Value"));
					}
					else
					{
						unwrapped.Add(input.Type == type ? input : Expression.Convert(input, type));
					}
				}
				values = unwrapped;
				return tests.Count == 0 ? null : tests.Aggregate(Expression.OrElse);
			}

			private static Expression Guarded(Expression isNull, Expression value)
			{
				var type = InMemoryFunctions.Lift(value.Type)!;
				return Expression.Condition(isNull, Expression.Constant(null, type), value.Type == type ? value : Expression.Convert(value, type));
			}

			private static Expression ToNullable(Expression expression)
			{
				var type = InMemoryFunctions.Lift(expression.Type)!;
				return expression.Type == type ? expression : Expression.Convert(expression, type);
			}

			private static Expression SafeDivide(Expression left, Expression right)
			{
				if (left.Type != right.Type)
				{
					(left, right) = (ToNullable(left), ToNullable(right));
				}
				var divisor = Expression.Variable(right.Type, "divisor");
				var quotient = Expression.Divide(left, divisor);
				var type = InMemoryFunctions.Lift(quotient.Type)!;
				var underlying = Nullable.GetUnderlyingType(right.Type) ?? right.Type;
				var zero = Expression.Convert(Expression.Default(underlying), right.Type);
				return Expression.Block(type, [divisor],
					Expression.Assign(divisor, right),
					Expression.Condition(Expression.Equal(divisor, zero),
						Expression.Constant(null, type),
						quotient.Type == type ? quotient : Expression.Convert(quotient, type)));
			}
		}

		private const string InsideArgument = "a function that runs after reading can't be used inside the argument of one that runs in the database.";

		private sealed class MarkerInLambda : ExpressionVisitor
		{
			private bool _found;

			public static bool Finds(Expression expression)
			{
				var finder = new MarkerInLambda();
				finder.Visit(expression);
				return finder._found;
			}

			protected override Expression VisitLambda<T>(Expression<T> node)
			{
				_found |= InMemoryFunctions.HasMarker(node.Body);
				return node;
			}
		}

		internal sealed class Replacer(IReadOnlyDictionary<ParameterExpression, Expression> values) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node)
				=> values.TryGetValue(node, out var value) ? value : node;
		}
	}
}
