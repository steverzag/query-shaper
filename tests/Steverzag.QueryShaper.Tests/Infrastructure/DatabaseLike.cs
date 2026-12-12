using System.Collections;
using System.Linq.Expressions;

namespace Steverzag.QueryShaper.Tests.Infrastructure
{
	// Rows the shaper takes for a database's (its provider isn't EnumerableQuery, so a preset applies, decision 135),
	// still run in memory.
	internal static class DatabaseLike
	{
		public static IQueryable<T> AsDatabase<T>(this IEnumerable<T> rows)
		{
			var inner = rows.AsQueryable();
			return new Query<T>(new Provider(inner.Provider), inner.Expression);
		}

		private sealed class Provider(IQueryProvider inner) : IQueryProvider
		{
			public IQueryable CreateQuery(Expression expression)
			{
				var element = expression.Type.GetInterfaces().Append(expression.Type)
					.First(t => t.IsGenericType && t.GetGenericTypeDefinition() == typeof(IQueryable<>)).GetGenericArguments()[0];
				return (IQueryable)Activator.CreateInstance(typeof(Query<>).MakeGenericType(element), this, expression)!;
			}

			public IQueryable<TElement> CreateQuery<TElement>(Expression expression) => new Query<TElement>(this, expression);

			public object? Execute(Expression expression) => inner.Execute(expression);

			public TResult Execute<TResult>(Expression expression) => inner.Execute<TResult>(expression);

			public IEnumerator<TElement> Enumerate<TElement>(Expression expression) => inner.CreateQuery<TElement>(expression).GetEnumerator();
		}

		private sealed class Query<T>(Provider provider, Expression expression) : IOrderedQueryable<T>
		{
			public Type ElementType => typeof(T);

			public Expression Expression => expression;

			public IQueryProvider Provider => provider;

			public IEnumerator<T> GetEnumerator() => provider.Enumerate<T>(expression);

			IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
		}
	}
}
