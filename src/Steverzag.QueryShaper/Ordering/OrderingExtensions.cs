using System.Diagnostics.CodeAnalysis;
﻿using Steverzag.PropertySelectors;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>Orders a query by selectors.</summary>
	/// <remarks>
	/// For trusted input built in code: these methods have no options and no guard rails. Pass client requests
	/// through <see cref="IQueryShaper"/>, which validates them first.
	/// </remarks>
	[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
	public static class OrderingExtensions
	{
		/// <summary>Orders a query by one selector, replacing any earlier order.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="selector">The selector to order by, such as <c>"Customer.Name"</c>, or <see langword="null"/> to leave the query unchanged.</param>
		/// <param name="direction">The direction.</param>
		/// <returns>The ordered query.</returns>
		public static IQueryable<T> OrderBy<T>(this IQueryable<T> query, PropertySelector<T> selector, OrderDirection direction)
		{
			if (selector is null)
				return query;

			var paramExp = Expression.Parameter(typeof(T), name: "p");
			var key = Expression.Lambda(SelectorExpressions.CreateMemberAccess(paramExp, selector), paramExp);
			return Order(query, key, direction == OrderDirection.Ascending ? nameof(Queryable.OrderBy) : nameof(Queryable.OrderByDescending));
		}

		private static readonly Dictionary<string, System.Reflection.MethodInfo> OrderMethods = typeof(Queryable).GetMethods()
			.Where(m => m.Name is nameof(Queryable.OrderBy) or nameof(Queryable.OrderByDescending) or nameof(Queryable.ThenBy) or nameof(Queryable.ThenByDescending)
				&& m.GetParameters().Length == 2)
			.ToDictionary(m => m.Name);

		private static IQueryable<T> Order<T>(IQueryable<T> query, LambdaExpression key, string method)
			=> query.Provider.CreateQuery<T>(Expression.Call(OrderMethods[method].MakeGenericMethod(typeof(T), key.ReturnType), query.Expression, Expression.Quote(key)));

		/// <summary>Orders a query by several selectors: the first as the primary sort, each next one as a tie-breaker.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="orderParameters">The orders. <see langword="null"/> or an empty list leaves the query unchanged.</param>
		/// <returns>The ordered query.</returns>
		/// <exception cref="PropertySelectors.SelectorParseException">A field isn't a valid selector for <typeparamref name="T"/>.</exception>
		public static IQueryable<T> OrderBy<T>(this IQueryable<T> query, IEnumerable<OrderParameters> orderParameters)
			=> query.OrderBy(orderParameters, nulls: null);

		internal static IQueryable<T> OrderBy<T>(this IQueryable<T> query, IEnumerable<OrderParameters> orderParameters, NullsPosition? nulls, IReadOnlyList<string>? paths = null)
		{
			if (orderParameters is null || !orderParameters.Any())
				return query;

			var isFirstIteration = true;
			var index = 0;

			foreach (var orderParam in orderParameters)
			{
				PropertySelector<T> selector = orderParam is OrderParameters<T> typed
					? typed.Field
					: orderParam.Field;

				var paramExp = Expression.Parameter(typeof(T), name: "p");
				var value = ParameterHolder.WithDateKinds(SelectorExpressions.CreateMemberAccess(paramExp, selector));

				var path = index < paths?.Count ? paths[index] : null;
				index++;
				foreach (var (key, descending) in OrderKeys.For(value, orderParam.Direction, nulls))
				{
					var method = (isFirstIteration ? nameof(Queryable.OrderBy) : nameof(Queryable.ThenBy)) + (descending ? "Descending" : "");
					query = Order(query, Expression.Lambda(RequestPart.Mark(key, path), paramExp), method);
					isFirstIteration = false;
				}
			}

			return query;
		}
	}
}
