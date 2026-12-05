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

			var key = finder.Root?.EntityType is { } entityType && entityType.ClrType == source.ElementType
				? entityType.FindPrimaryKey()
				: null;
			if (key is null || key.Properties.Any(p => p.PropertyInfo is null))
			{
				return null;
			}

			return [.. key.Properties.Select(p => new OrderParameters(p.Name))];
		}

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
