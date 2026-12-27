using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Runtime.CompilerServices;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper
{
	internal abstract class InMemoryStep(string name)
	{
		public string Name { get; } = name;
	}

	internal sealed class RowStep(string name, Expression body, IReadOnlyList<ParameterExpression> standIns) : InMemoryStep(name)
	{
		public Expression Body { get; } = body;
		public IReadOnlyList<ParameterExpression> StandIns { get; } = standIns;
	}

	internal sealed class NeighborStep(string name, int offset, bool next) : InMemoryStep(name)
	{
		public int Offset { get; } = offset;
		public bool Next { get; } = next;
	}

	internal sealed class InMemoryColumnException(string message) : Exception(message);

	internal static class InMemoryFunctions
	{
		internal const string Previous = "Previous";
		internal const string Next = "Next";

		private static readonly ConditionalWeakTable<FunctionSignature, FunctionSignature> Wrapped = new();

		private static readonly MethodInfo MarkerMethod =
			typeof(InMemoryFunctions).GetMethod(nameof(Marker), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static readonly Lazy<FunctionSet> LazySet = new(() =>
		{
			var set = SelectorRegistry.Set<IInMemoryFunctionSelector>();
			set.Hint = "It's computed after the rows are read, so it can only be used in a table's columns.";
			var options = new FunctionOptions { HandlesNull = true };
			set.Register(Previous, NeighborTable(Previous, next: false), options);
			set.Register(Next, NeighborTable(Next, next: true), options);
			foreach (var (name, signatures) in ParseFunctions.Tables())
			{
				RegisterRowFunction(set, name, signatures, new FunctionOptions { Category = FunctionCategory.Conversion });
			}
			return set;
		}, LazyThreadSafetyMode.ExecutionAndPublication);

		private static readonly Lazy<FunctionSet> LazyRowFunctions = new(() => SelectorRegistry.Set<IRowFunctionSelector>(), LazyThreadSafetyMode.ExecutionAndPublication);

		// PropertySelectors' Format (1.2.0) has the name of QueryShaper's, and no database runs it. Hidden, a request's Format is always
		// QueryShaper's: computed after the rows are read, and refused with the set's hint everywhere else.
		// Join over a collection (1.2.0) is hidden everywhere (decision 165): what a database runs of it depends on the shape, and its rows multiply.
		internal static SelectorPolicy WithoutBuiltIns(SelectorPolicy policy) => policy.ExceptFunctions(f => f.IsBuiltIn
			&& (f.Name == ParseFunctions.Format || (f.Name == SelectorDefaults.StringJoin && f.PipedType is { } piped && piped != typeof(string) && typeof(IEnumerable).IsAssignableFrom(piped))));

		internal static FunctionSet Set => LazySet.Value;

		internal static FunctionSet RowFunctions
		{
			get
			{
				_ = LazySet.Value;
				return LazyRowFunctions.Value;
			}
		}

		[ThreadStatic]
		private static int _allInMemory;

		internal static bool AllInMemory => _allInMemory > 0;

		internal static InMemoryScope EverythingInMemory()
		{
			_allInMemory++;
			return new InMemoryScope();
		}

		internal readonly struct InMemoryScope : IDisposable
		{
			public void Dispose() => _allInMemory--;
		}

		private static void RegisterRowFunction(FunctionSet set, string name, IReadOnlyList<FunctionSignature> signatures, FunctionOptions? options)
		{
			IReadOnlyList<FunctionSignature> wrapped = [.. signatures.Select(signature => signature is null ? null! : Wrap(name, signature))];
			set.Register(name, wrapped, options);
			LazyRowFunctions.Value.Register(name, wrapped, options);
		}

		private interface IRowFunctionSelector;

		internal static bool IsOwn(string name) => name is Previous or Next || ParseFunctions.Names.Contains(name);

		internal static void Register(string name, IReadOnlyList<FunctionSignature> signatures, FunctionOptions? options)
		{
			ArgumentNullException.ThrowIfNull(name);
			ArgumentNullException.ThrowIfNull(signatures);
			if (IsOwn(name))
			{
				throw new InvalidOperationException($"'{name}' is QueryShaper's own in-memory function. Rename yours.");
			}
			RegisterRowFunction(Set, name, signatures, options);
		}

		internal static void RegisterAssembly(Assembly assembly, Action<string> checkName)
		{
			ArgumentNullException.ThrowIfNull(assembly);
			foreach (var type in assembly.GetTypes())
			{
				var attribute = type.GetCustomAttribute<SelectorTokenAttribute>();
				if (attribute is null || !type.GetInterfaces().Contains(typeof(IInMemoryFunctionSelector)))
				{
					continue;
				}

				var closed = type.IsGenericTypeDefinition ? type.MakeGenericType(typeof(object)) : type;
				var signatures = closed.GetProperty(nameof(IFunctionSignatures.Signatures), BindingFlags.Public | BindingFlags.Static)?.GetValue(null) as IReadOnlyList<FunctionSignature>
					?? throw new ArgumentException($"The type {type.FullName} declares no signatures. A function selector must implement {nameof(IFunctionSignatures)}.", nameof(assembly));

				checkName(attribute.Token);
				Register(attribute.Token, signatures, new FunctionOptions
				{
					Piped = attribute.Piped,
					PipedHint = attribute.PipedHint,
					Arguments = attribute.Arguments,
					Category = attribute.Category,
					HandlesNull = attribute.HandlesNull,
				});
			}
		}

		internal static bool TryGetMarker(Expression expression, out InMemoryStep step, out IReadOnlyList<Expression> parts)
		{
			if (expression is MethodCallExpression { Method.IsGenericMethod: true } call
				&& call.Method.GetGenericMethodDefinition() == MarkerMethod)
			{
				step = (InMemoryStep)((ConstantExpression)call.Arguments[0]).Value!;
				parts = [.. ((NewArrayExpression)call.Arguments[1]).Expressions.Select(part => ((UnaryExpression)part).Operand)];
				return true;
			}

			step = null!;
			parts = [];
			return false;
		}

		internal static bool HasMarker(Expression expression) => FirstStep(expression) is not null;

		internal static InMemoryStep? FirstStep(Expression expression) => new MarkerFinder().Find(expression);

		private static T Marker<T>(InMemoryStep step, object?[] parts)
			=> throw new NotSupportedException($"'{step.Name}' runs after the rows are read. Read the table with Table or TableAsync.");

		private static Expression MarkerCall(InMemoryStep step, Type type, IEnumerable<Expression> parts)
			=> Expression.Call(MarkerMethod.MakeGenericMethod(type), Expression.Constant(step, typeof(InMemoryStep)),
				Expression.NewArrayInit(typeof(object), parts.Select(part => Expression.Convert(part, typeof(object)))));

		private static FunctionSignature Wrap(string name, FunctionSignature signature)
			=> Wrapped.GetValue(signature, original => original with
			{
				Bind = arguments =>
				{
					_ = original.Bind(arguments);
					return target => RowMarker(name, original, arguments, target);
				},
			});

		private static Expression RowMarker(string name, FunctionSignature signature, IReadOnlyList<PropertySelector> arguments, Expression? target)
		{
			var parts = new List<Expression>();
			var standIns = new List<ParameterExpression>();
			var bodyArguments = new List<PropertySelector>(arguments.Count);
			foreach (var argument in arguments)
			{
				var resolved = SelectorExpressions.ResolveArgument(target, argument);
				if (ReferenceEquals(resolved, target) || IsLiteral(resolved))
				{
					bodyArguments.Add(argument);
					continue;
				}
				var standIn = Expression.Parameter(resolved.Type, "a" + standIns.Count);
				parts.Add(resolved);
				standIns.Add(standIn);
				bodyArguments.Add(SelectorNames.Empty.Add("v", standIn).Parse<object>(":v"));
			}

			var bodyTarget = target;
			if (target is not null and not ParameterExpression)
			{
				var standIn = Expression.Parameter(target.Type, "piped");
				parts.Add(target);
				standIns.Add(standIn);
				bodyTarget = standIn;
			}

			var body = signature.Bind(bodyArguments)(bodyTarget);
			if (FreeParameters.Of(body).Except(standIns).Any())
			{
				throw new InMemoryColumnException($"'{name}' runs after the rows are read, so it can only read its arguments and the value piped into it.");
			}
			if (AllInMemory)
			{
				return new InMemorySplit.Replacer(standIns.Zip(parts).ToDictionary(p => p.First, p => p.Second)).Visit(body)!;
			}
			return MarkerCall(new RowStep(name, body, standIns), body.Type, parts);
		}

		private static IReadOnlyList<FunctionSignature> NeighborTable(string name, bool next) =>
		[
			new([], (target, _) => Lift(target), _ => target => NeighborMarker(name, 1, next, target!)),
			new([ArgumentConstraint.IntegerLiteral], (target, _) => Lift(target), arguments =>
			{
				var offset = int.Parse(arguments[0].ToString(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);
				if (offset < 1)
				{
					throw new ArgumentException($"{name} counts rows from 1: '{name}({offset})' isn't one.");
				}
				return target => NeighborMarker(name, offset, next, target!);
			}),
		];

		private static Expression NeighborMarker(string name, int offset, bool next, Expression target)
			=> MarkerCall(new NeighborStep(name, offset, next), Lift(target.Type)!, [target]);

		internal static Type? Lift(Type? type)
			=> type is { IsValueType: true } && Nullable.GetUnderlyingType(type) is null ? typeof(Nullable<>).MakeGenericType(type) : type;

		internal static bool IsLiteral(Expression expression)
			=> expression is ConstantExpression || expression is MemberExpression { Expression: ConstantExpression };

		private sealed class MarkerFinder : ExpressionVisitor
		{
			private InMemoryStep? _found;

			public InMemoryStep? Find(Expression expression)
			{
				Visit(expression);
				return _found;
			}

			public override Expression? Visit(Expression? node)
			{
				if (_found is not null || node is null)
				{
					return node;
				}
				if (TryGetMarker(node, out var step, out _))
				{
					_found = step;
					return node;
				}
				return base.Visit(node);
			}
		}
	}

	internal sealed class FreeParameters : ExpressionVisitor
	{
		private readonly HashSet<ParameterExpression> _bound = [];
		private readonly HashSet<ParameterExpression> _free = [];

		public static IReadOnlyCollection<ParameterExpression> Of(Expression expression)
		{
			var finder = new FreeParameters();
			finder.Visit(expression);
			return finder._free;
		}

		protected override Expression VisitLambda<T>(Expression<T> node)
		{
			_bound.UnionWith(node.Parameters);
			return base.VisitLambda(node);
		}

		protected override Expression VisitBlock(BlockExpression node)
		{
			_bound.UnionWith(node.Variables);
			return base.VisitBlock(node);
		}

		protected override Expression VisitParameter(ParameterExpression node)
		{
			if (!_bound.Contains(node))
			{
				_free.Add(node);
			}
			return node;
		}
	}
}
