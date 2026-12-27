using System.Collections.Frozen;
using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal sealed class RequestVariables<T>
	{
		private static readonly System.Reflection.MethodInfo AddValueMethod = typeof(SelectorNames).GetMethod(nameof(SelectorNames.AddValue))!;

		private readonly List<(string Name, Expression Value, ParameterExpression Rows)> _filtered = [];
		private readonly HashSet<string> _filteredNames = new(StringComparer.Ordinal);

		private RequestVariables(SelectorNames forFilters, string fingerprint)
		{
			ForFilters = forFilters;
			Fingerprint = fingerprint;
		}

		public SelectorNames ForFilters { get; private set; }

		public string Fingerprint { get; }

		public static RequestVariables<T>? Plan(IQueryable<T> source, IReadOnlyDictionary<string, QueryVariable> let, SelectorPolicy policy, int maxVariables, IReadOnlySet<UnsupportedCondition> unsupported)
		{
			if (let.Count == 0)
			{
				return null;
			}
			if (let.Count > maxVariables)
			{
				throw new QueryRequestException("", $"A request can have at most {maxVariables} variables, not {let.Count}.");
			}

			var fingerprint = string.Join("\n", let.OrderBy(v => v.Key, StringComparer.Ordinal).Select(v => $"{v.Key}={v.Value?.Selector}:{v.Value?.Over}"));
			var variables = new RequestVariables<T>(SelectorNames.Empty, fingerprint);
			foreach (var (name, variable) in let)
			{
				var (value, rows) = Read(name, variable, policy, unsupported);
				if (!Reads(value, rows))
				{
					variables.ForFilters = AddValue(variables.ForFilters, name, value);
				}
				else if (variable.Over == VariableRows.All)
				{
					variables.ForFilters = variables.ForFilters.Add(name, Replace(value, rows, source));
				}
				else
				{
					variables._filtered.Add((name, value, rows));
					variables._filteredNames.Add(name);
				}
			}
			return variables;
		}

		public static SelectorNames AddType(SelectorNames names, string name, QueryVariable? variable, SelectorPolicy policy)
		{
			var (value, rows) = Read(name, variable, policy, FrozenSet<UnsupportedCondition>.Empty);
			return Reads(value, rows) ? names.Add(name, Expression.Default(value.Type)) : AddValue(names, name, value);
		}

		private static (Expression Value, ParameterExpression Rows) Read(string name, QueryVariable? variable, SelectorPolicy policy, IReadOnlySet<UnsupportedCondition> unsupported)
		{
			if (!SelectorNames.IsValidName(name))
			{
				throw new QueryRequestException(name, $"'{name}' isn't a valid variable name: use a letter or '_', then letters, digits or '_'.");
			}
			if (variable?.Selector is not { } text)
			{
				throw new QueryRequestException(name, "A variable needs a selector.");
			}

			var rows = Expression.Parameter(typeof(IEnumerable<T>), "rows");
			Expression value;
			try
			{
				value = ValueEquality.Check(SelectorExpressions.CreateMemberAccess(rows, GroupedRequests.Parse<IEnumerable<T>>(policy, text, null)), text, unsupported);
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException(name, ex.Message, ex);
			}

			if (Reads(value, rows) && value.Type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(value.Type, out var element) && element is not null)
			{
				throw new QueryRequestException(name,
					$"'{text}' is a collection of {TypeDisplay.Name(element)} values. A variable is one value: a literal, or an aggregate over the rows such as Sum(Quantity) or Count().");
			}
			if (WholeRows.Problem(value.Type) is { } problem)
			{
				throw new QueryRequestException(name, $"'{text}' can't be a variable: {problem}");
			}
			return (value, rows);
		}

		public SelectorNames Complete(IQueryable<T> filteredRows)
		{
			var names = ForFilters;
			foreach (var (name, value, rows) in _filtered)
			{
				names = names.Add(name, Replace(value, rows, filteredRows));
			}
			return names;
		}

		public QueryRequestException? Explain(SelectorParseException ex, string path)
			=> ex.Token is { Length: > 1 } token && token[0] == SelectorDefaults.ReservedCharacter && _filteredNames.Contains(token[1..])
				? new QueryRequestException(path,
					$"'{token}' is computed over the filtered rows, so a filter can't use it. Give it \"over\": \"all\" to compute it over every row.", ex) { SelectorCode = SelectorErrorCode.Other }
				: null;

		private static SelectorNames AddValue(SelectorNames names, string name, Expression value)
		{
			object? result;
			try
			{
				var computed = QueryFinder.Reads(value) ? value : CheckedValues.WrapValue(value, name);
				result = Expression.Lambda<Func<object?>>(Expression.Convert(CheckedArithmetic.Instance.Visit(computed)!, typeof(object))).Compile()();
			}
			catch (Exception ex) when (ex is ArgumentException or FormatException or OverflowException or ArithmeticException or InvalidOperationException)
			{
				throw DataErrors.Of(name, ex);
			}
			return (SelectorNames)AddValueMethod.MakeGenericMethod(value.Type).Invoke(names, [name, result])!;
		}

		private static Expression Replace(Expression value, ParameterExpression rows, IQueryable<T> source)
			=> new ParameterSwap(rows, source.Expression).Visit(value);

		private static bool Reads(Expression value, ParameterExpression rows)
		{
			var finder = new ParameterFinder(rows);
			finder.Visit(value);
			return finder.Found;
		}

		private sealed class ParameterFinder(ParameterExpression parameter) : ExpressionVisitor
		{
			public bool Found { get; private set; }

			protected override Expression VisitParameter(ParameterExpression node)
			{
				Found |= node == parameter;
				return node;
			}
		}

		private sealed class QueryFinder : ExpressionVisitor
		{
			private bool _found;

			public static bool Reads(Expression value)
			{
				var finder = new QueryFinder();
				finder.Visit(value);
				return finder._found;
			}

			protected override Expression VisitConstant(ConstantExpression node)
			{
				_found |= node.Value is IQueryable;
				return node;
			}
		}

		private sealed class ParameterSwap(ParameterExpression target, Expression replacement) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node) => node == target ? replacement : node;
		}
	}
}
