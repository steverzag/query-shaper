using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>Groups, aggregates and projects a query.</summary>
	/// <remarks>
	/// For trusted input built in code: these methods have no options and no guard rails. Pass client requests
	/// through <see cref="IQueryShaper"/>, which validates them first.
	/// </remarks>
	public static class QueryableExtensions
	{
		private const string GroupByKeyPrefix = "GroupKey";

		/// <summary>Groups a query by up to 21 selectors. Follow it with <see cref="SelectValues{T}(IQueryable{IGrouping{GroupByKeys, T}}, List{string})"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="groupByParameters">The grouping selectors, in order: the first is <c>Key.GroupKey0</c>, the next <c>Key.GroupKey1</c>, and so on.</param>
		/// <returns>The grouped query.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="groupByParameters"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException">There are no selectors, more than <see cref="GroupByKeys.MaxKeys"/>, or a <see langword="null"/> one.</exception>
		/// <example>
		/// <code>
		/// db.Products
		///     .GroupBy(["Category.Name"])
		///     .SelectValues(["Key.GroupKey0", "Count", "Quantity|Sum()"]);
		/// </code>
		/// </example>
		public static IQueryable<IGrouping<GroupByKeys, T>> GroupBy<T>(this IQueryable<T> query, List<PropertySelector<T>> groupByParameters)
		{
			ArgumentNullException.ThrowIfNull(groupByParameters);

			if (groupByParameters.Count == 0)
			{
				throw new ArgumentException("Grouping needs at least one key.", nameof(groupByParameters));
			}

			if (groupByParameters.Count > GroupByKeys.MaxKeys)
			{
				throw new ArgumentException(
					$"Grouping supports at most {GroupByKeys.MaxKeys} keys, but {groupByParameters.Count} were given.",
					nameof(groupByParameters));
			}

			if (groupByParameters.Any(key => key is null))
			{
				throw new ArgumentException("Grouping keys can't contain null.", nameof(groupByParameters));
			}

			ParameterExpression param = Expression.Parameter(typeof(T), "x");

			var newGroupByKeysExp = Expression.New(typeof(GroupByKeys));
			var groupKeysBindings = new List<MemberBinding>();

			for (int i = 0; i < groupByParameters.Count; i++)
			{
				var groupBySelector = groupByParameters[i];
				var groupByExp = SelectorExpressions.CreateMemberAccess(param, groupBySelector);

				var bindExpression = Expression.Bind(typeof(GroupByKeys).GetProperty(GroupByKeyPrefix + i)!, Expression.Convert(groupByExp, typeof(object)));
				groupKeysBindings.Add(bindExpression);
			}

			var groupByKeyInitExp = Expression.MemberInit(newGroupByKeysExp, groupKeysBindings);

			var groupByMethod = typeof(Enumerable).GetMethods()
				.Where(m => m.Name == "GroupBy" && m.GetParameters().Length == 2)
				.First()
				.MakeGenericMethod(typeof(T), typeof(GroupByKeys));

			var groupByLambda = Expression.Lambda<Func<T, GroupByKeys>>(
				groupByKeyInitExp,
				param);

			var groupedQuery = query
				.GroupBy(groupByLambda);

			return groupedQuery;
		}

		/// <summary>
		/// Keeps the groups that pass the filters, which are read on each group's rows, such as <c>Count()</c> or
		/// <c>Quantity|Sum()</c>. It runs in the database as SQL <c>HAVING</c>, and combines strictly left to right
		/// like <c>Where</c>.
		/// </summary>
		/// <remarks>Filter a key before grouping instead, with <c>Where</c> on the rows: a key's slot is an <see cref="object"/>, which has no conditions.</remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="groupedQuery">The query from <see cref="GroupBy"/>.</param>
		/// <param name="having">The filters. An empty list leaves the query unchanged.</param>
		/// <returns>The filtered groups.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="having"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException">The list contains a <see langword="null"/> node.</exception>
		/// <exception cref="PropertySelectors.SelectorParseException">A field isn't a valid selector on the group.</exception>
		/// <exception cref="FilterConditionAndValueNotSupportedException">A value can't be used with its field and condition.</exception>
		/// <exception cref="FilterNotSupportedException">A field's type doesn't support its condition, such as a row property that isn't aggregated.</exception>
		/// <example>
		/// <code>
		/// db.OrderLines
		///     .GroupBy(["Product.Category.Name"])
		///     .Having([new ConditionNode { Field = "Count", Condition = FilterCondition.GreaterThan, Value = 5 }])
		///     .SelectValues(["Key.GroupKey0", "Sum(Quantity * UnitPrice)"]);
		/// </code>
		/// </example>
		public static IQueryable<IGrouping<GroupByKeys, T>> Having<T>(this IQueryable<IGrouping<GroupByKeys, T>> groupedQuery, IEnumerable<FilterNode> having)
		{
			ArgumentNullException.ThrowIfNull(having);
			return Linq.FilteringExtensions.Where(groupedQuery, having);
		}

		/// <summary>
		/// Returns one <see cref="SelectResult"/> per group. The selectors resolve against the group: <c>Key.GroupKey0</c>
		/// for a key, <c>Count()</c> for the number of rows, <c>Quantity|Sum()</c> for an aggregate over the
		/// group's rows.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="groupedQuery">The query from <see cref="GroupBy"/>.</param>
		/// <param name="aggregateSelectors">The selectors, one value each, in order.</param>
		/// <returns>The projected query.</returns>
		/// <exception cref="PropertySelectors.SelectorParseException">A selector isn't valid against the group.</exception>
		/// <exception cref="ArgumentException">A selector gives a collection (one value per row of the group), not one value per group.</exception>
		public static IQueryable<SelectResult> SelectValues<T>(this IQueryable<IGrouping<GroupByKeys, T>> groupedQuery, List<string> aggregateSelectors)
		{
			var paramExp = Expression.Parameter(typeof(IGrouping<GroupByKeys, T>), "x");
			var constructorInfo = typeof(SelectResult).GetConstructor(BindingFlags.Instance | BindingFlags.Public, [typeof(List<SelectValue>)]);
			var selectValueListExpression = Expression.New(typeof(List<SelectValue>));
			Expression<Func<IGrouping<GroupByKeys, T>, SelectResult>> selectLambda = null!;

			if (aggregateSelectors.Count == 0)
			{
				var resultNewExp = Expression.New(constructorInfo!,
					selectValueListExpression);

				selectLambda = Expression.Lambda<Func<IGrouping<GroupByKeys, T>, SelectResult>>(
					resultNewExp,
					paramExp);
				return groupedQuery.Select(selectLambda);
			}

			var aggregateValueInits = new List<ElementInit>();
			var aggregateValueAddMethod = typeof(List<SelectValue>).GetMethod("Add")!;
			var selectValueConstructor = typeof(SelectValue).GetConstructor(BindingFlags.Instance | BindingFlags.Public, [typeof(string), typeof(object)])!;

			foreach (var selectorText in aggregateSelectors)
			{
				PropertySelector<IGrouping<GroupByKeys, T>> propertySelector = selectorText;
				var aggregateExp = SelectorExpressions.CreateMemberAccess(paramExp, propertySelector);
				if (SelectorExpressions.TryGetEnumerableElementType(aggregateExp.Type, out var elementType))
					throw NotOneValuePerGroup(selectorText, aggregateExp.Type, elementType!);

				var newAggregateValueExp = Expression.New(selectValueConstructor,
					Expression.Constant(selectorText),
					Expression.Convert(
						aggregateExp,
						typeof(object)));


				var elementInitExpression = Expression.ElementInit(aggregateValueAddMethod, newAggregateValueExp);
				aggregateValueInits.Add(elementInitExpression);
			}

			var aggregateValueListInitExpression = Expression.ListInit(selectValueListExpression, aggregateValueInits);
			var newAggregateResultExp = Expression.New(constructorInfo!,
				aggregateValueListInitExpression);

			selectLambda = Expression.Lambda<Func<IGrouping<GroupByKeys, T>, SelectResult>>(
				newAggregateResultExp,
				paramExp);

			return groupedQuery.Select(selectLambda);
		}

		private static ArgumentException NotOneValuePerGroup(string selectorText, Type type, Type elementType)
			=> new(NotOneValuePerGroupMessage(selectorText, type, elementType), "aggregateSelectors");

		internal static string NotOneValuePerGroupMessage(string selectorText, Type type, Type elementType)
		{
			var element = Nullable.GetUnderlyingType(elementType) ?? elementType;
			var isNumber = element.IsPrimitive && element != typeof(bool) && element != typeof(char) || element == typeof(decimal);
			var example = selectorText + "|" + (isNumber ? SelectorDefaults.SumAggregateFunction : SelectorDefaults.CountAggregateFunction) + "()";
			return $"'{selectorText}' gives one value per row ({TypeDisplay.Name(type)}), not one per group. " +
				$"Aggregate it, for example '{example}'.";
		}

		/// <summary>Returns one <see cref="SelectResult"/> per row, with one value per selector.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="selectors">The selectors, one value each, in order.</param>
		/// <returns>The projected query.</returns>
		/// <exception cref="PropertySelectors.SelectorParseException">A selector isn't valid for <typeparamref name="T"/>.</exception>
		public static IQueryable<SelectResult> SelectValues<T>(this IQueryable<T> query, List<string> selectors)
		{

			var paramExp = Expression.Parameter(typeof(T), "x");
			var constructorInfo = typeof(SelectResult).GetConstructor(BindingFlags.Instance | BindingFlags.Public, [typeof(List<SelectValue>)]);
			var selectValueListExpression = Expression.New(typeof(List<SelectValue>));
			Expression<Func<T, SelectResult>> selectLambda = null!;

			if (selectors.Count == 0)
			{
				var resultNewExp = Expression.New(constructorInfo!, 
					selectValueListExpression);

				selectLambda = Expression.Lambda<Func<T, SelectResult>>(
					resultNewExp,
					paramExp);
				return query.Select(selectLambda);
			}

			var selectValueInits = new List<ElementInit>();
			var selectValueAddMethod = typeof(List<SelectValue>).GetMethod("Add")!;
			var selectValueConstructor = typeof(SelectValue).GetConstructor(BindingFlags.Instance | BindingFlags.Public, [typeof(string), typeof(object)])!;

			foreach (var selectorText in selectors)
			{
				PropertySelector<T> propertySelector = selectorText;
				var selectorExp = SelectorExpressions.CreateMemberAccess(paramExp, propertySelector);

				var selectValueNewExp = Expression.New(selectValueConstructor!,
					Expression.Constant(selectorText),
					Expression.Convert(
						selectorExp,
						typeof(object)));

				var elementInitExpression = Expression.ElementInit(selectValueAddMethod, selectValueNewExp);
				selectValueInits.Add(elementInitExpression);
			}

			var selectValueListInitExpression = Expression.ListInit(selectValueListExpression, selectValueInits);

			var selectResultNewExp = Expression.New(constructorInfo!,
				selectValueListInitExpression);

			selectLambda = Expression.Lambda<Func<T, SelectResult>>(
				selectResultNewExp,
				paramExp);

			return query.Select(selectLambda);
		}

		/// <summary>Projects a query with the map registered from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="mapper">The registered maps, such as the <see cref="IMapper"/> <c>AddQueryShaper</c> registers.</param>
		/// <returns>The projected query.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="mapper"/> is <see langword="null"/>.</exception>
		/// <exception cref="InvalidOperationException">No map is registered for the pair.</exception>
		public static IQueryable<TOut> Map<TIn, TOut>(this IQueryable<TIn> query, IMapper mapper)
		{
			ArgumentNullException.ThrowIfNull(mapper);

			return mapper.Map<TIn, TOut>(query);
		}

		/// <summary>Obsolete: use <see cref="GroupBy{T}"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="groupByParameters">The grouping selectors.</param>
		/// <returns>The grouped query.</returns>
		[Obsolete("Use GroupBy. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<IGrouping<GroupByKeys, T>> ApplyGrouping<T>(this IQueryable<T> query, List<PropertySelector<T>> groupByParameters)
			=> query.GroupBy(groupByParameters);

		/// <summary>Obsolete: use <see cref="Having{T}"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="groupedQuery">The grouped query.</param>
		/// <param name="having">The filters.</param>
		/// <returns>The filtered groups.</returns>
		[Obsolete("Use Having. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<IGrouping<GroupByKeys, T>> ApplyHaving<T>(this IQueryable<IGrouping<GroupByKeys, T>> groupedQuery, IEnumerable<FilterNode> having)
			=> groupedQuery.Having(having);

		/// <summary>Obsolete: use <see cref="SelectValues{T}(IQueryable{IGrouping{GroupByKeys, T}}, List{string})"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="groupedQuery">The grouped query.</param>
		/// <param name="aggregateSelectors">The selectors.</param>
		/// <returns>The projected query.</returns>
		[Obsolete("Use SelectValues. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<SelectResult> ApplySelect<T>(this IQueryable<IGrouping<GroupByKeys, T>> groupedQuery, List<string> aggregateSelectors)
			=> groupedQuery.SelectValues(aggregateSelectors);

		/// <summary>Obsolete: use <see cref="SelectValues{T}(IQueryable{T}, List{string})"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="selectors">The selectors.</param>
		/// <returns>The projected query.</returns>
		[Obsolete("Use SelectValues. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<SelectResult> ApplySelect<T>(this IQueryable<T> query, List<string> selectors)
			=> query.SelectValues(selectors);

		/// <summary>Obsolete: use <see cref="Map{TIn, TOut}(IQueryable{TIn}, IMapper)"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="mapper">The registered maps.</param>
		/// <returns>The projected query.</returns>
		[Obsolete("Use Map. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<TOut> ApplySelect<TIn, TOut>(this IQueryable<TIn> query, IMapper mapper)
			=> query.Map<TIn, TOut>(mapper);
	}
}
