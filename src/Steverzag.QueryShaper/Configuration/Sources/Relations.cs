using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>What a relation the server declared gives a row, as <see cref="FieldDescription.Relation"/> reports it.</summary>
	public enum RelationKind
	{
		/// <summary>A collection of the related rows, declared with <c>AddRelationMany</c>: offer aggregates after it.</summary>
		Many,

		/// <summary>A single related row or <see langword="null"/>, declared with <c>AddRelationOne</c>: offer its members.</summary>
		One,
	}
}

namespace Steverzag.QueryShaper.Configuration
{
	internal abstract class Relation(string name, RelationKind kind, string target)
	{
		public string Name { get; } = name;

		public RelationKind Kind { get; } = kind;

		public string Target { get; } = target;

		public abstract Type FromType { get; }

		public abstract Type ToType { get; }

		public abstract SelectorMembers AddTo(SelectorMembers members, Func<IQueryable> createTarget);

		public abstract LambdaExpression Matches(Func<IQueryable> createTarget);

		public abstract SelectorMembers AddUnavailableTo(SelectorMembers members, string reason);
	}

	internal sealed class Relation<TFrom, TTo, TFromKey, TToKey> : Relation
	{
		private static readonly MethodInfo WhereMethod = new Func<IQueryable<TTo>, Expression<Func<TTo, bool>>, IQueryable<TTo>>(Queryable.Where).Method;
		private static readonly MethodInfo FirstOrDefaultMethod = new Func<IQueryable<TTo>, TTo?>(Queryable.FirstOrDefault).Method;

		private readonly Expression<Func<TFrom, TFromKey>> _fromKey;
		private readonly Expression<Func<TTo, TToKey>> _toKey;

		public Relation(string name, RelationKind kind, string target, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
			: base(name, kind, target)
		{
			_fromKey = fromKey;
			_toKey = toKey;
		}

		public override Type FromType => typeof(TFrom);

		public override Type ToType => typeof(TTo);

		public override SelectorMembers AddTo(SelectorMembers members, Func<IQueryable> createTarget)
		{
			var matches = (Expression<Func<TFrom, IQueryable<TTo>>>)Matches(createTarget);
			return Kind == RelationKind.Many
				? members.Add(Name, matches)
				: members.Add(Name, Expression.Lambda<Func<TFrom, TTo>>(Expression.Call(FirstOrDefaultMethod, matches.Body), matches.Parameters));
		}

		public override SelectorMembers AddUnavailableTo(SelectorMembers members, string reason)
			=> Kind == RelationKind.Many
				? members.AddUnavailable<TFrom, IQueryable<TTo>>(Name, reason)
				: members.AddUnavailable<TFrom, TTo>(Name, reason);

		public override LambdaExpression Matches(Func<IQueryable> createTarget)
		{
			var holder = new RelationTarget<TTo>(() => (IQueryable<TTo>)createTarget());
			var row = Expression.Parameter(typeof(TFrom), "row");
			var item = Expression.Parameter(typeof(TTo), "item");

			Expression from = new ParameterReplacer(_fromKey.Parameters[0], row).Visit(_fromKey.Body);
			Expression to = new ParameterReplacer(_toKey.Parameters[0], item).Visit(_toKey.Body);
			if (from.Type != to.Type)
			{
				var lifted = typeof(Nullable<>).MakeGenericType(Nullable.GetUnderlyingType(from.Type) ?? from.Type);
				from = from.Type == lifted ? from : Expression.Convert(from, lifted);
				to = to.Type == lifted ? to : Expression.Convert(to, lifted);
			}

			Expression match = Expression.Equal(to, from);
			if (CanBeNull(typeof(TFromKey)) && CanBeNull(typeof(TToKey)))
				match = Expression.AndAlso(Expression.NotEqual(to, Expression.Constant(null, to.Type)), match);

			var source = Expression.Property(Expression.Constant(holder), nameof(RelationTarget<TTo>.Value));
			var where = Expression.Call(WhereMethod, source, Expression.Quote(Expression.Lambda<Func<TTo, bool>>(match, item)));

			return Expression.Lambda<Func<TFrom, IQueryable<TTo>>>(where, row);
		}

		private static bool CanBeNull(Type type) => !type.IsValueType || Nullable.GetUnderlyingType(type) is not null;

		private sealed class ParameterReplacer(ParameterExpression parameter, Expression replacement) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node) => node == parameter ? replacement : node;
		}
	}

	internal sealed class RelationTarget<T>(Func<IQueryable<T>> create)
	{
		private IQueryable<T>? _value;

		public IQueryable<T> Value => _value ??= create();
	}
}
