using System.Linq.Expressions;
using Microsoft.EntityFrameworkCore.Query;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	internal static class PrimaryKeyOrder
	{
		public static IReadOnlyList<OrderParameters>? For<T>(IQueryable<T> source) => For((IQueryable)source);

		public static IReadOnlyList<OrderParameters>? For(IQueryable source)
		{
			var finder = new RootFinder();
			finder.Visit(source.Expression);

			var entityType = finder.Root?.EntityType is { } root
				? root.ClrType == source.ElementType ? root : IsJoinedSide(source.Expression) ? root.Model.FindEntityType(source.ElementType) : null
				: null;
			var key = entityType?.FindPrimaryKey();
			if (key is null || key.Properties.Any(p => p.PropertyInfo is null))
			{
				return null;
			}

			return [.. key.Properties.Select(p => new OrderParameters(p.Name))];
		}

		private static bool IsJoinedSide(Expression expression)
			=> expression is MethodCallExpression { Method.Name: nameof(Queryable.Select) } call
				&& call.Method.DeclaringType == typeof(Queryable)
				&& call.Method.GetGenericArguments()[0] is { IsGenericType: true } pair
				&& pair.GetGenericTypeDefinition() is var definition && (definition == typeof(Linq.JoinRow<,>) || definition == typeof(Linq.LeftJoinRow<,>))
				&& call.Arguments[1] is UnaryExpression { Operand: LambdaExpression { Body: MemberExpression { Member.Name: nameof(Linq.JoinRow<object, object>.Right) } } };

		private sealed class RootFinder : ExpressionVisitor
		{
			public EntityQueryRootExpression? Root { get; private set; }

			protected override Expression VisitExtension(Expression node)
			{
				if (node is EntityQueryRootExpression root)
				{
					Root ??= root;
					return node;
				}
				return base.VisitExtension(node);
			}
		}
	}
}
