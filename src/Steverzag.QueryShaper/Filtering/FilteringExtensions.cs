using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using System.Collections;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;

namespace Steverzag.QueryShaper.Linq
{
	/// <summary>Filters and searches a query, from filters and searches built in code.</summary>
	/// <remarks>
	/// For trusted input built in code: these methods have no options and no guard rails. Pass client requests
	/// through <see cref="IQueryShaper"/>, which validates them first.
	/// </remarks>
	public static class FilteringExtensions
	{

		private const string METHOD_NAME_CONTAINS = "Contains";
		private const string METHOD_NAME_STARTS_WITH = "StartsWith";
		private const string METHOD_NAME_ENDS_WITH = "EndsWith";
		private const string METHOD_NAME_ANY = "Any";
		private const string METHOD_NAME_ALL = "All";
		private const string METHOD_NAME_EQUALS = "Equals";

		//TODO: Replicate for all other methods used above
		private static MethodInfo AnyMethodInfo = typeof(Enumerable)
			.GetMethods()
			.Where(m => m.Name == METHOD_NAME_ANY && m.GetParameters().Length == 2)
			.First();
		private static MethodInfo AllMethodInfo = typeof(Enumerable)
			.GetMethods()
			.Where(m => m.Name == METHOD_NAME_ALL && m.GetParameters().Length == 2)
			.First();
		private static MethodInfo ContainsMethodInfo = typeof(Enumerable)
			.GetMethods()
			.Where(m => m.Name == METHOD_NAME_CONTAINS && m.GetParameters().Length == 2)
			.First();
		private static readonly MethodInfo StringToLowerMethodInfo = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;
		private static readonly MethodInfo StringToLowerInvariantMethodInfo = typeof(string).GetMethod(nameof(string.ToLowerInvariant), Type.EmptyTypes)!;
		private static readonly MethodInfo FoldAccentsMethodInfo = typeof(SearchText).GetMethod(nameof(SearchText.FoldAccents))!;
		

		/// <summary>
		/// Obsolete: use <see cref="WhereSearch{T}(IQueryable{T}, IEnumerable{string}, string, bool)"/>, then
		/// <see cref="Where"/>.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchLookups">String selectors to search, or <see langword="null"/>.</param>
		/// <param name="searchValue">The text to search for. A blank value skips the search.</param>
		/// <param name="logicFilters">The filters, combined left to right, or <see langword="null"/> for none.</param>
		/// <param name="caseSensitive">Whether the search compares case.</param>
		/// <returns>The filtered query.</returns>
		[Obsolete("Use WhereSearch(lookups, search, caseSensitive).Where(filters). See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<T> ApplyFilters<T>(this IQueryable<T> query, IEnumerable<string>? searchLookups, string? searchValue, IEnumerable<FilterNode> logicFilters, bool caseSensitive = false)
		{
			if (searchLookups is not null)
			{
				query = query.WhereSearch(searchLookups, searchValue, caseSensitive);
			}

			if (logicFilters is not null)
			{
				query = query.Where(logicFilters);
			}

			return query;
		}

		/// <summary>Obsolete: use <see cref="Where"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="logicFilters">The filters.</param>
		/// <returns>The filtered query.</returns>
		[Obsolete("Use Where. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<T> ApplyLogicsFilter<T>(this IQueryable<T> query, IEnumerable<FilterNode> logicFilters)
			=> query.Where(logicFilters);

		/// <summary>Obsolete: use <see cref="WhereSearch{T}(IQueryable{T}, string, IBaseSearchConfiguration)"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchValue">The text to search for.</param>
		/// <param name="configuration">The configured searches.</param>
		/// <returns>The searched query.</returns>
		[Obsolete("Use WhereSearch. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<T> ApplyBaseFilter<T>(this IQueryable<T> query, string? searchValue, IBaseSearchConfiguration configuration)
			=> query.WhereSearch(searchValue, configuration);

		/// <summary>Obsolete: use <see cref="WhereSearch{T}(IQueryable{T}, IEnumerable{string}, string, bool)"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="searchValue">The text to search for.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text as written.</param>
		/// <returns>The searched query.</returns>
		[Obsolete("Use WhereSearch. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<T> ApplyBaseFilter<T>(this IQueryable<T> query, IEnumerable<string>? searchLookups, string? searchValue, bool caseSensitive = false)
			=> query.WhereSearch(searchLookups, searchValue, caseSensitive);

		/// <summary>Obsolete: use <see cref="WhereSearch{T}(IQueryable{T}, IEnumerable{string}, string, bool, bool)"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="searchValue">The text to search for.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text's case as written.</param>
		/// <param name="ignoreAccents"><see langword="true"/> to match letters whatever their accents.</param>
		/// <returns>The searched query.</returns>
		[Obsolete("Use WhereSearch. See the upgrade notes in the CHANGELOG.")]
		public static IQueryable<T> ApplyBaseFilter<T>(this IQueryable<T> query, IEnumerable<string>? searchLookups, string? searchValue, bool caseSensitive, bool ignoreAccents)
			=> query.WhereSearch(searchLookups, searchValue, caseSensitive, ignoreAccents);

		/// <summary>Applies filters, combined strictly left to right. Values reach the database as parameters.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="logicFilters">The filters. An empty list leaves the query unchanged.</param>
		/// <returns>The filtered query.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="logicFilters"/> is <see langword="null"/>.</exception>
		/// <exception cref="ArgumentException">The list contains a <see langword="null"/> node.</exception>
		/// <exception cref="PropertySelectors.SelectorParseException">A field isn't a valid selector for <typeparamref name="T"/>.</exception>
		/// <exception cref="FilterConditionAndValueNotSupportedException">A value can't be used with its field and condition.</exception>
		/// <exception cref="FilterNotSupportedException">A field's type doesn't support its condition.</exception>
		public static IQueryable<T> Where<T>(this IQueryable<T> query, IEnumerable<FilterNode> logicFilters)
		{
			if (logicFilters is null)
			{
				throw new ArgumentNullException(nameof(logicFilters));
			}
			else if (logicFilters is null || !logicFilters.Any())
			{
				return query;
			}

			return query.Where(CreateFilterLambda<T>(logicFilters, path: null));
		}

		// With a path, a failing condition is reported as a QueryRequestException at its place in the list.
		internal static Expression<Func<T, bool>> CreateFilterLambda<T>(IEnumerable<FilterNode> nodes, string? path)
		{
			var parameterExpressions = Expression.Parameter(typeof(T), name: "x");
			return Expression.Lambda<Func<T, bool>>(CombineNodes(parameterExpressions, nodes, path), parameterExpressions);
		}

		private static Expression CombineNodes(ParameterExpression parameterExpressions, IEnumerable<FilterNode> nodes, string? path)
		{
			Expression? combinedExpression = null;
			var index = 0;
			foreach (var node in nodes)
			{
				var nodePath = path is null ? null : $"{path}[{index}]";
				var nodeExpression = BuildFilterExpression(parameterExpressions, node, nodePath);

				combinedExpression = combinedExpression is null ? nodeExpression
					: node.Connector == LogicalConnector.And ? Expression.AndAlso(combinedExpression, nodeExpression)
					: Expression.OrElse(combinedExpression, nodeExpression);
				index++;
			}

			// Callers pass a non-empty list: Where returns early on an empty one, and GroupNode rejects one.
			return combinedExpression!;
		}

		private static Expression BuildFilterExpression(ParameterExpression parameterExpressions, FilterNode node, string? path) => node switch
		{
			ConditionNode condition when path is null => CreateFilterConditionExpression(parameterExpressions, condition),
			ConditionNode condition => BuildConditionExpression(parameterExpressions, condition, path),
			GroupNode group => CombineNodes(parameterExpressions, group.Filters, path is null ? null : path + ".filters"),
			null => throw new ArgumentException("A filter list cannot contain null nodes."),
			_ => throw new NotSupportedException($"Unknown filter node type {TypeDisplay.Name(node.GetType())}."),
		};

		private static Expression BuildConditionExpression(ParameterExpression parameterExpressions, ConditionNode filter, string path)
		{
			try
			{
				return CreateFilterConditionExpression(parameterExpressions, filter);
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException(path + ".field", ex.Message, ex);
			}
			catch (FilterNotSupportedException ex)
			{
				throw new QueryRequestException(path + ".condition", ex.Message, ex);
			}
			catch (Exception ex) when (ex is FilterConditionAndValueNotSupportedException or InvalidCastException or FormatException or ArgumentException)
			{
				throw new QueryRequestException(path + ".value", ex.Message, ex);
			}
		}

		private static Expression CreateFilterConditionExpression(ParameterExpression parameterExpressions, ConditionNode filter)
		{
			var propertyExpression = SelectorExpressions.CreateMemberAccess(parameterExpressions, filter.Field);

			var propertyType = Nullable.GetUnderlyingType(propertyExpression.Type);
			var isNullableType = propertyType != null;
			if (!isNullableType)
			{
				propertyType = propertyExpression.Type;
			}

			var isInOrNotInCondition = filter.Condition is FilterCondition.In or FilterCondition.NotIn;

			if (propertyType == typeof(string) && !isInOrNotInCondition)
			{
				string? stringValue = null;
				List<object>? listValue = null;

				if (filter.Value is not null && filter.Value.Value.GetKind() is FilterValueKind.Enumerable)
				{
					listValue = (List<object>)filter.Value.Value;
				}
				else
				{
					stringValue = filter.Value is null ? null : (string)filter.Value;
				}

				return filter.Condition switch
				{
					FilterCondition.Contains when stringValue is not null => CreateContainsExpression(propertyExpression, stringValue),
					FilterCondition.DoesNotContain when stringValue is not null => Expression.Not(CreateContainsExpression(propertyExpression, stringValue)),
					FilterCondition.Equals when stringValue is not null => CreateEqualsExpression(propertyExpression, stringValue),
					FilterCondition.NotEquals when stringValue is not null => Expression.Not(CreateEqualsExpression(propertyExpression, stringValue)),
					FilterCondition.StartsWith when stringValue is not null => CreateStartsWithExpression(propertyExpression, stringValue),
					FilterCondition.DoesNotStartWith when stringValue is not null => Expression.Not(CreateStartsWithExpression(propertyExpression, stringValue)),
					FilterCondition.EndsWith when stringValue is not null => CreateEndsWithExpression(propertyExpression, stringValue),
					FilterCondition.DoesNotEndWith when stringValue is not null => Expression.Not(CreateEndsWithExpression(propertyExpression, stringValue)),
					FilterCondition.IsEmpty => Expression.Equal(Expression.Coalesce(propertyExpression, Expression.Constant(string.Empty)), Expression.Constant(string.Empty)),
					FilterCondition.IsNotEmpty => Expression.Not(Expression.Equal(Expression.Coalesce(propertyExpression, Expression.Constant(string.Empty)), Expression.Constant(string.Empty))),
					_ when stringValue is null => throw new FilterConditionAndValueNotSupportedException($"Null value filtering is only supported for {nameof(FilterCondition.IsEmpty)} and {nameof(FilterCondition.IsNotEmpty)} conditions."),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType == typeof(Guid) && !isInOrNotInCondition)
			{
				var constantType = isNullableType ? typeof(Guid?) : typeof(Guid);
				Expression Value() => ParameterHolder.Parameter(ReadGuid(filter, propertyType), constantType);
				return filter.Condition switch
				{
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty when isNullableType => Expression.Equal(propertyExpression, Expression.Constant(null, typeof(Guid?))),
					FilterCondition.IsNotEmpty when isNullableType => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(null, typeof(Guid?)))),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType == typeof(bool) && !isInOrNotInCondition)
			{
				var constantType = isNullableType ? typeof(bool?) : typeof(bool);
				Expression Value() => ParameterHolder.Parameter((bool)RequireValue(filter, propertyType), constantType);
				return filter.Condition switch
				{
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty when isNullableType => Expression.Equal(propertyExpression, Expression.Constant(null, typeof(bool?))),
					FilterCondition.IsNotEmpty when isNullableType => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(null, typeof(bool?)))),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType is { } numberType && IsComparableNumberType(numberType) && !isInOrNotInCondition)
			{
				var zero = Expression.Constant(Activator.CreateInstance(numberType), numberType);
				Expression Empty() => isNullableType
					? Expression.Equal(Expression.Coalesce(propertyExpression, zero), zero)
					: Expression.Equal(propertyExpression, zero);
				Expression Value() => ParameterHolder.Parameter(ReadNumber(filter, numberType), propertyExpression.Type);

				return filter.Condition switch
				{
					FilterCondition.GreaterThan => Expression.GreaterThan(propertyExpression, Value()),
					FilterCondition.GreaterThanOrEqual => Expression.GreaterThanOrEqual(propertyExpression, Value()),
					FilterCondition.LessThan => Expression.LessThan(propertyExpression, Value()),
					FilterCondition.LessThanOrEqual => Expression.LessThanOrEqual(propertyExpression, Value()),
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty => Empty(),
					FilterCondition.IsNotEmpty => Expression.Not(Empty()),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType == typeof(DateTime) && !isInOrNotInCondition)
			{
				Expression Value() => ParameterHolder.Parameter(ReadTemporal(filter, propertyType, v => (DateTime)v), propertyExpression.Type);
				return filter.Condition switch
				{
					FilterCondition.GreaterThan => Expression.GreaterThan(propertyExpression, Value()),
					FilterCondition.GreaterThanOrEqual => Expression.GreaterThanOrEqual(propertyExpression, Value()),
					FilterCondition.LessThan => Expression.LessThan(propertyExpression, Value()),
					FilterCondition.LessThanOrEqual => Expression.LessThanOrEqual(propertyExpression, Value()),
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty when isNullableType => Expression.Equal(propertyExpression, Expression.Constant(null, typeof(DateTime?))),
					FilterCondition.IsNotEmpty when isNullableType => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(null, typeof(DateTime?)))),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType == typeof(DateOnly) && !isInOrNotInCondition)
			{
				Expression Value() => ParameterHolder.Parameter(ReadTemporal(filter, propertyType, v => (DateOnly)v), propertyExpression.Type);
				return filter.Condition switch
				{
					FilterCondition.GreaterThan => Expression.GreaterThan(propertyExpression, Value()),
					FilterCondition.GreaterThanOrEqual => Expression.GreaterThanOrEqual(propertyExpression, Value()),
					FilterCondition.LessThan => Expression.LessThan(propertyExpression, Value()),
					FilterCondition.LessThanOrEqual => Expression.LessThanOrEqual(propertyExpression, Value()),
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty when isNullableType => Expression.Equal(propertyExpression, Expression.Constant(null, typeof(DateOnly?))),
					FilterCondition.IsNotEmpty when isNullableType => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(null, typeof(DateOnly?)))),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType == typeof(TimeOnly) && !isInOrNotInCondition)
			{
				Expression Value() => ParameterHolder.Parameter(ReadTemporal(filter, propertyType, v => (TimeOnly)v), propertyExpression.Type);
				return filter.Condition switch
				{
					FilterCondition.GreaterThan => Expression.GreaterThan(propertyExpression, Value()),
					FilterCondition.GreaterThanOrEqual => Expression.GreaterThanOrEqual(propertyExpression, Value()),
					FilterCondition.LessThan => Expression.LessThan(propertyExpression, Value()),
					FilterCondition.LessThanOrEqual => Expression.LessThanOrEqual(propertyExpression, Value()),
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty when isNullableType => Expression.Equal(propertyExpression, Expression.Constant(null, typeof(TimeOnly?))),
					FilterCondition.IsNotEmpty when isNullableType => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(null, typeof(TimeOnly?)))),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType == typeof(DateTimeOffset) && !isInOrNotInCondition)
			{
				Expression Value() => ParameterHolder.Parameter(
					ReadTemporal(filter, propertyType, v => (DateTimeOffset)v).ToUniversalTime(), propertyExpression.Type);
				return filter.Condition switch
				{
					FilterCondition.GreaterThan => Expression.GreaterThan(propertyExpression, Value()),
					FilterCondition.GreaterThanOrEqual => Expression.GreaterThanOrEqual(propertyExpression, Value()),
					FilterCondition.LessThan => Expression.LessThan(propertyExpression, Value()),
					FilterCondition.LessThanOrEqual => Expression.LessThanOrEqual(propertyExpression, Value()),
					FilterCondition.Equals => Expression.Equal(propertyExpression, Value()),
					FilterCondition.NotEquals => Expression.Not(Expression.Equal(propertyExpression, Value())),
					FilterCondition.IsEmpty when isNullableType => Expression.Equal(propertyExpression, Expression.Constant(null, typeof(DateTimeOffset?))),
					FilterCondition.IsNotEmpty when isNullableType => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(null, typeof(DateTimeOffset?)))),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (propertyType!.IsEnum && !isInOrNotInCondition)
			{

				if (!isNullableType && filter.Condition is FilterCondition.IsEmpty or FilterCondition.IsNotEmpty)
				{
					throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type);
				}

				if (filter.Value is null && !isNullableType)
				{
					throw new FilterConditionAndValueNotSupportedException(
						$"A value is required for non-nullable enum type {TypeDisplay.Name(propertyType)}.");
				}

				object? rawEnumValue = filter.Value is null ? null
					: filter.Value?.GetKind() switch
					{
						// Read as long: ParseEnumValue rejects values outside the enum's own underlying type.
						FilterValueKind.Integer => (long?)filter.Value!,
						FilterValueKind.String => (string)filter.Value!,
						var kind => throw new FilterConditionAndValueNotSupportedException(
							$"A {kind} value cannot be used for enum type {TypeDisplay.Name(propertyType)}; pass the underlying integer or a member name."),
					};

				object? enumValue = rawEnumValue is null ? null : ParseEnumValue(propertyType, rawEnumValue);
				var enumConstant = ParameterHolder.Parameter(enumValue, propertyExpression.Type);

				return filter.Condition switch
				{
					FilterCondition.Equals when enumValue is not null => Expression.Equal(propertyExpression, enumConstant),
					FilterCondition.NotEquals when enumValue is not null => Expression.Not(Expression.Equal(propertyExpression, enumConstant)),
					FilterCondition.IsEmpty when enumValue is null => Expression.Equal(propertyExpression, Expression.Constant(Activator.CreateInstance(propertyExpression.Type))),
					FilterCondition.IsNotEmpty when enumValue is null => Expression.Not(Expression.Equal(propertyExpression, Expression.Constant(Activator.CreateInstance(propertyExpression.Type)))),
					_ when enumValue is null => throw new FilterConditionAndValueNotSupportedException($"Null enum filtering is only supported for {nameof(FilterCondition.IsEmpty)} and {nameof(FilterCondition.IsNotEmpty)} conditions."),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (isInOrNotInCondition)
			{
				List<object> valuesList = (List<object>)filter.Value!;

				return filter.Condition switch
				{
					FilterCondition.In => CreateInExpression(propertyExpression, valuesList, filter),
					FilterCondition.NotIn => Expression.Not(CreateInExpression(propertyExpression, valuesList, filter)),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else if (SelectorExpressions.TryGetEnumerableElementType(propertyType, out var elementType))
			{
				return filter.Condition switch
				{
					FilterCondition.Contains when elementType == typeof(string) => CreateEnumerableContainsExpression(propertyExpression, (string)filter.Value!),
					FilterCondition.DoesNotContain when elementType == typeof(string) => Expression.Not(CreateEnumerableContainsExpression(propertyExpression, (string)filter.Value!)),
					FilterCondition.ContainsAny => CreateContainsAnyExpression(propertyExpression, elementType, (List<object>)filter.Value!, filter),
					FilterCondition.DoesNotContainAny => Expression.Not(CreateContainsAnyExpression(propertyExpression, elementType, (List<object>)filter.Value!, filter)),
					FilterCondition.ContainsAll => CreateContainsAllExpression(propertyExpression, elementType, (List<object>)filter.Value!, filter),
					FilterCondition.DoesNotContainAll => Expression.Not(CreateContainsAllExpression(propertyExpression, elementType, (List<object>)filter.Value!, filter)),
					FilterCondition.IsEmpty => Expression.Equal(Expression.Call(typeof(Enumerable), METHOD_NAME_ANY, [elementType!], propertyExpression), Expression.Constant(false)),
					FilterCondition.IsNotEmpty => Expression.Equal(Expression.Call(typeof(Enumerable), METHOD_NAME_ANY, [elementType!], propertyExpression), Expression.Constant(true)),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyType)
				};
			}
			else if (!propertyType.IsValueType)
			{
				var isNull = Expression.Equal(propertyExpression, Expression.Constant(null, propertyExpression.Type));
				return filter.Condition switch
				{
					FilterCondition.IsEmpty => isNull,
					FilterCondition.IsNotEmpty => Expression.Not(isNull),
					_ => throw new FilterNotSupportedException(filter.Condition, propertyExpression.Type)
				};
			}
			else
			{
				throw new FilterNotSupportedException(propertyExpression.Type);
			}
		}

		private static Expression CreateContainsAnyExpression(Expression propertyExpression, Type? elementType, List<object> valuesList, ConditionNode filter)
		{
			ArgumentNullException.ThrowIfNull(elementType, nameof(elementType));
			ArgumentNullException.ThrowIfNull(valuesList, nameof(valuesList));
			if (valuesList.Count == 0)
			{
				throw new ArgumentException("Values List must contain at least one value", nameof(valuesList));
			}

			// x.Collection.Any(y => values.Contains(y))
			var list = CreateTypedValueList(elementType, valuesList, filter);
			ParameterExpression parameter = Expression.Parameter(elementType, "y");

			Expression containsCall = ParameterHolder.UsesScalarParameters(elementType)
				? ParameterHolder.AnyEquals(list, parameter)
				: Expression.Call(ContainsMethodInfo.MakeGenericMethod(elementType), ParameterHolder.List(list), parameter);

			var anyMethod = AnyMethodInfo.MakeGenericMethod(elementType);
			var lambda = Expression.Lambda(containsCall, parameter);
			return Expression.Call(anyMethod, propertyExpression, lambda);
		}

		private static Expression CreateContainsAllExpression(Expression propertyExpression, Type? elementType, List<object> valuesList, ConditionNode filter)
		{
			ArgumentNullException.ThrowIfNull(elementType, nameof(elementType));
			ArgumentNullException.ThrowIfNull(valuesList, nameof(valuesList));
			if (!valuesList.Any())
			{
				throw new ArgumentException("Values List must contain at least one value", nameof(valuesList));
			}

			ParameterExpression parameter = Expression.Parameter(elementType, "y");
			ParameterExpression parameter2 = Expression.Parameter(elementType, "z");

			var list = CreateTypedValueList(elementType, valuesList, filter);

			var allMethod = AllMethodInfo.MakeGenericMethod(elementType);
			var anyMethod = AnyMethodInfo.MakeGenericMethod(elementType);

			if (ParameterHolder.UsesScalarParameters(elementType))
			{
				Expression? all = null;
				foreach (var item in list)
				{
					var contains = Expression.Call(anyMethod, propertyExpression,
						Expression.Lambda(Expression.Equal(parameter2, ParameterHolder.Parameter(item, elementType)), parameter2));
					all = all is null ? contains : Expression.AndAlso(all, contains);
				}
				return all!;
			}

			var anyLambda = Expression.Lambda(Expression.Equal(parameter, parameter2), parameter2);
			var anyMethodCall = Expression.Call(anyMethod, propertyExpression, anyLambda);

			var allLambda = Expression.Lambda(anyMethodCall, parameter);
			var allMethodCall = Expression.Call(allMethod, ParameterHolder.List(list), allLambda);

			return allMethodCall;
		}

		private static Expression CreateInExpression(Expression propertyExpression, List<object> valuesList, ConditionNode filter)
		{
			ArgumentNullException.ThrowIfNull(valuesList, nameof(valuesList));
			if (valuesList.Count == 0)
			{
				throw new ArgumentException("Values List must contain at least one value", nameof(valuesList));
			}

			// The list's item type must match the property exactly (int? for an int? property),
			// or Enumerable.Contains can't be called with it.
			var itemType = propertyExpression.Type;
			var list = CreateTypedValueList(itemType, valuesList, filter);

			if (ParameterHolder.UsesScalarParameters(itemType))
				return ParameterHolder.AnyEquals(list, propertyExpression);

			var containsMethod = ContainsMethodInfo.MakeGenericMethod(itemType);
			return Expression.Call(containsMethod, ParameterHolder.List(list), propertyExpression);
		}

		private static IList CreateTypedValueList(Type itemType, List<object> values, ConditionNode filter)
		{
			var underlyingType = Nullable.GetUnderlyingType(itemType) ?? itemType;
			if (!IsScalarType(underlyingType))
			{
				throw new FilterNotSupportedException(filter.Condition, itemType);
			}

			var acceptsNull = !itemType.IsValueType || underlyingType != itemType;
			var list = (IList)Activator.CreateInstance(typeof(List<>).MakeGenericType(itemType))!;

			foreach (var value in values)
			{
				if (value is null)
				{
					list.Add(acceptsNull
						? null
						: throw new FilterConditionAndValueNotSupportedException(
							$"A null value in the list is not supported for non-nullable type {TypeDisplay.Name(itemType)}."));
				}
				else if (underlyingType.IsEnum)
				{
					list.Add(ParseEnumValue(underlyingType, value));
				}
				else if (underlyingType.IsInstanceOfType(value))
				{
					list.Add(value);
				}
				else if (value is string text && FilterText.IsConvertible(underlyingType))
				{
					list.Add(FilterText.Parse(text, underlyingType, filter.Field.ToString()));
				}
				else if (IsNumericType(underlyingType) && IsNumericType(value.GetType()))
				{
					list.Add(ConvertNumber(value, underlyingType));
				}
				else
				{
					throw new InvalidCastException(
						$"The value '{value}' of type {TypeDisplay.Name(value.GetType())} cannot be used for type {TypeDisplay.Name(itemType)}.");
				}
			}

			return list;
		}

		private static object ParseEnumValue(Type enumType, object value)
		{
			var text = Convert.ToString(value, CultureInfo.InvariantCulture);
			return Enum.TryParse(enumType, text, out var enumValue) && IsDefinedEnumValue(enumType, enumValue!)
				? enumValue!
				: throw new FilterConditionAndValueNotSupportedException(
					$"Invalid value ({value}) provided for type {TypeDisplay.Name(enumType)}.");
		}

		private static bool IsDefinedEnumValue(Type enumType, object enumValue)
		{
			if (Enum.IsDefined(enumType, enumValue))
			{
				return true;
			}

			if (!enumType.IsDefined(typeof(FlagsAttribute), inherit: false))
			{
				return false;
			}

			ulong declaredBits = 0;
			foreach (var member in Enum.GetValues(enumType))
			{
				declaredBits |= ToEnumBits(member);
			}

			return (ToEnumBits(enumValue) & ~declaredBits) == 0;
		}

		private static ulong ToEnumBits(object enumValue) => Convert.GetTypeCode(enumValue) switch
		{
			TypeCode.Byte or TypeCode.UInt16 or TypeCode.UInt32 or TypeCode.UInt64 => Convert.ToUInt64(enumValue),
			_ => unchecked((ulong)Convert.ToInt64(enumValue)),
		};

		private static object ConvertNumber(object value, Type targetType)
		{
			try
			{
				if (IsIntegralType(targetType) && !IsIntegralType(value.GetType()))
				{
					// double/float/decimal → integer: only whole numbers. ToDecimal throws OverflowException
					// for NaN, infinity and values far outside every integer range.
					var number = Convert.ToDecimal(value, CultureInfo.InvariantCulture);
					if (decimal.Truncate(number) != number)
					{
						throw new FilterConditionAndValueNotSupportedException(
							$"The value '{value}' has a fractional part, so it cannot be used for type {TypeDisplay.Name(targetType)}.");
					}
					value = number;
				}

				var converted = Convert.ChangeType(value, targetType, CultureInfo.InvariantCulture);

				// Narrowing to float doesn't throw, it gives infinity.
				if (converted is float f && float.IsInfinity(f) && !IsInfinity(value))
				{
					throw new OverflowException();
				}

				return converted;
			}
			catch (OverflowException)
			{
				throw new FilterConditionAndValueNotSupportedException(
					$"The value '{value}' of type {TypeDisplay.Name(value.GetType())} is out of range for type {TypeDisplay.Name(targetType)}.");
			}

			static bool IsInfinity(object number) => number is double d && double.IsInfinity(d);
		}

		private static T ReadTemporal<T>(ConditionNode filter, Type propertyType, Func<FilterValue, T> cast)
		{
			var value = RequireValue(filter, propertyType);
			return value.GetKind() is FilterValueKind.String
				? (T)FilterText.Parse((string)value, typeof(T), filter.Field.ToString())
				: cast(value);
		}

		private static FilterValue RequireValue(ConditionNode filter, Type propertyType)
			=> filter.Value is { } value && value.ToObject() is not null
				? value
				: throw new FilterConditionAndValueNotSupportedException(
					$"{filter.Condition} on type {TypeDisplay.Name(propertyType)} needs a value; only {nameof(FilterCondition.IsEmpty)} and {nameof(FilterCondition.IsNotEmpty)} work without one.");

		private static Guid ReadGuid(ConditionNode filter, Type propertyType)
		{
			var value = RequireValue(filter, propertyType);
			try
			{
				return (Guid)value;
			}
			catch (FormatException)
			{
				throw new FilterConditionAndValueNotSupportedException(
					$"The filter value for '{filter.Field}' is not a valid Guid: '{value.ToObject()}'.");
			}
		}

		private static object ReadNumber(ConditionNode filter, Type numberType)
		{
			var value = RequireValue(filter, numberType).ToObject()!;
			return IsNumericType(value.GetType())
				? ConvertNumber(value, numberType)
				: throw new InvalidCastException(
					$"The value '{value}' of type {TypeDisplay.Name(value.GetType())} cannot be used for type {TypeDisplay.Name(numberType)}.");
		}

		internal static bool IsComparableNumberType(Type type) =>
			type == typeof(byte) || type == typeof(short) || type == typeof(int) || type == typeof(long)
			|| type == typeof(float) || type == typeof(double) || type == typeof(decimal);

		private static bool IsIntegralType(Type type) =>
			type == typeof(byte) || type == typeof(sbyte)
			|| type == typeof(short) || type == typeof(ushort)
			|| type == typeof(int) || type == typeof(uint)
			|| type == typeof(long) || type == typeof(ulong);

		private static bool IsNumericType(Type type) =>
			IsIntegralType(type) || type == typeof(float) || type == typeof(double) || type == typeof(decimal);

		internal static bool IsScalarType(Type type) =>
			type.IsPrimitive
			|| type.IsEnum
			|| type == typeof(string)
			|| type == typeof(decimal)
			|| type == typeof(Guid)
			|| type == typeof(DateTime)
			|| type == typeof(DateOnly)
			|| type == typeof(TimeOnly)
			|| type == typeof(TimeSpan)
			|| type == typeof(DateTimeOffset);

		/// <summary>Applies the search configured for <typeparamref name="T"/>.</summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchValue">The text to search for. A blank value leaves the query unchanged.</param>
		/// <param name="configuration">The configured searches, such as the <see cref="IBaseSearchConfiguration"/> <c>AddQueryShaper</c> registers.</param>
		/// <returns>The searched query.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="configuration"/> is <see langword="null"/>.</exception>
		/// <exception cref="InvalidOperationException">The value isn't blank and no search is configured for <typeparamref name="T"/>.</exception>
		public static IQueryable<T> WhereSearch<T>(this IQueryable<T> query, string? searchValue, IBaseSearchConfiguration configuration)
		{
			ArgumentNullException.ThrowIfNull(configuration);

			if (string.IsNullOrWhiteSpace(searchValue))
			{
				return query;
			}

			if (!configuration.TryGetSearchPredicate<T>(searchValue, out var predicate))
			{
				throw new InvalidOperationException(
					$"No base search is configured for type {TypeDisplay.Name(typeof(T))}. " +
					$"Configure one with ConfigureSearch<{TypeDisplay.Name(typeof(T))}>(…) or {nameof(BaseSearchConfiguration)}.Configure<{TypeDisplay.Name(typeof(T))}>(…), " +
					$"or pass a blank search value to skip it.");
			}

			return query.Where(predicate!);
		}

		/// <summary>Applies a search over the given lookups: a row matches when any lookup contains the text. It needs no configuration.</summary>
		/// <remarks>
		/// By default case is ignored: a lookup matches when it contains the text as written, or when its lowercase form
		/// contains the text's. The database lowercases the column, so which letters fold is the provider's rule; SQLite's
		/// <c>lower()</c> folds ASCII letters only.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>, or <see langword="null"/> for no search.</param>
		/// <param name="searchValue">The text to search for. A blank value leaves the query unchanged.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text as written.</param>
		/// <returns>The searched query.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public static IQueryable<T> WhereSearch<T>(this IQueryable<T> query, IEnumerable<string>? searchLookups, string? searchValue, bool caseSensitive = false)
		{
			if (searchLookups is null)
			{
				throw new ArgumentNullException(nameof(searchLookups));
			}
			else if (string.IsNullOrWhiteSpace(searchValue) || !searchLookups.Any())
			{
				return query;
			}

			var lambda = CreateBaseSearchLambdaExpression<T>(searchLookups, searchValue, caseSensitive);

			return query.Where(lambda);
		}

		/// <summary>
		/// Applies a search over the given lookups, as <see cref="WhereSearch{T}(IQueryable{T}, IEnumerable{string}, string, bool)"/>
		/// does, optionally ignoring accents.
		/// </summary>
		/// <remarks>
		/// With <paramref name="ignoreAccents"/>, each lookup and the text are wrapped in <see cref="SearchText.FoldAccents"/>,
		/// so <c>jose</c> finds <c>José</c>. On EF Core, register the EF add-on's <c>UseAccentInsensitiveSearch()</c>,
		/// which translates it on PostgreSQL and SQL Server.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="query">The query.</param>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="searchValue">The text to search for. A blank value leaves the query unchanged.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text's case as written.</param>
		/// <param name="ignoreAccents"><see langword="true"/> to match letters whatever their accents.</param>
		/// <returns>The searched query.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public static IQueryable<T> WhereSearch<T>(this IQueryable<T> query, IEnumerable<string>? searchLookups, string? searchValue, bool caseSensitive, bool ignoreAccents)
		{
			ArgumentNullException.ThrowIfNull(searchLookups);
			if (string.IsNullOrWhiteSpace(searchValue) || !searchLookups.Any())
				return query;

			return query.Where(CreateBaseSearchLambdaExpression<T>(searchLookups, searchValue, caseSensitive, ignoreAccents));
		}

		/// <summary>
		/// Builds the predicate <see cref="WhereSearch{T}(IQueryable{T}, IEnumerable{string}, string, bool)"/> applies, to
		/// combine it with your own conditions.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="searchValue">The text to search for.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text as written.</param>
		/// <returns>The predicate.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public static Expression<Func<T, bool>> CreateBaseSearchLambdaExpression<T>(IEnumerable<string>? searchLookups, string? searchValue, bool caseSensitive = false)
		{
			var parameterExpression = Expression.Parameter(typeof(T), "x");
			var body = CreateBaseSearchBody(parameterExpression, searchLookups, ParameterHolder.Parameter(searchValue, typeof(string)), caseSensitive);

			return Expression.Lambda<Func<T, bool>>(body, parameterExpression);
		}

		/// <summary>
		/// Builds the predicate <see cref="WhereSearch{T}(IQueryable{T}, IEnumerable{string}, string, bool, bool)"/> applies, to
		/// combine it with your own conditions.
		/// </summary>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="searchValue">The text to search for.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text's case as written.</param>
		/// <param name="ignoreAccents"><see langword="true"/> to match letters whatever their accents.</param>
		/// <returns>The predicate.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public static Expression<Func<T, bool>> CreateBaseSearchLambdaExpression<T>(IEnumerable<string>? searchLookups, string? searchValue, bool caseSensitive, bool ignoreAccents)
		{
			var parameterExpression = Expression.Parameter(typeof(T), "x");
			var body = CreateBaseSearchBody(parameterExpression, searchLookups, ParameterHolder.Parameter(searchValue, typeof(string)), caseSensitive, ignoreAccents);

			return Expression.Lambda<Func<T, bool>>(body, parameterExpression);
		}

		internal static Expression CreateBaseSearchBody(ParameterExpression entityParameter, IEnumerable<string>? searchLookups, Expression searchValue, bool caseSensitive, bool ignoreAccents = false)
		{
			ArgumentNullException.ThrowIfNull(searchLookups);
			if (!searchLookups.Any())
			{
				throw new ArgumentException("At least one search lookup is required.", nameof(searchLookups));
			}

			Expression? combinedExpression = null;

			foreach (var field in searchLookups)
			{
				var propertyExpression = SelectorExpressions.CreateMemberAccess(entityParameter, field);
				if (propertyExpression.Type != typeof(string))
				{
					throw new ArgumentException(
						$"Search lookups must be strings: '{field}' is {TypeDisplay.Name(propertyExpression.Type)} on {TypeDisplay.Name(entityParameter.Type)}.",
						nameof(searchLookups));
				}

				Expression lookupValue = ignoreAccents ? Expression.Call(FoldAccentsMethodInfo, propertyExpression) : propertyExpression;
				Expression searchedValue = ignoreAccents ? Expression.Call(FoldAccentsMethodInfo, searchValue) : searchValue;

				Expression containingExpression = CreateContainsExpression(lookupValue, searchedValue);
				if (!caseSensitive)
				{
					containingExpression = Expression.OrElse(
						containingExpression,
						CreateContainsExpression(Expression.Call(lookupValue, StringToLowerMethodInfo), Expression.Call(searchedValue, StringToLowerInvariantMethodInfo)));
				}

				containingExpression = NotNullAnd(propertyExpression, containingExpression);

				combinedExpression = combinedExpression is null
					? containingExpression
					: Expression.OrElse(combinedExpression, containingExpression);
			}

			return combinedExpression!;
		}


		private static MethodCallExpression CreateContainsExpression(Expression propertyExpression, Expression valueExpression)
		{
			var method = typeof(string).GetMethod(METHOD_NAME_CONTAINS, [typeof(string)])!;

			return Expression.Call(propertyExpression, method, valueExpression);
		}

		private static Expression CreateContainsExpression(Expression propertyExpression, string value)
		{
			var method = typeof(string).GetMethod(METHOD_NAME_CONTAINS, [typeof(string)])!;

			return NotNullAnd(propertyExpression, Expression.Call(propertyExpression, method, ParameterHolder.Parameter(value, typeof(string))));
		}

		private static Expression NotNullAnd(Expression propertyExpression, Expression condition)
			=> Expression.AndAlso(Expression.NotEqual(propertyExpression, Expression.Constant(null, typeof(string))), condition);

		private static MethodCallExpression CreateEnumerableContainsExpression(Expression propertyExpression, string value)
		{
			var anyMethod = AnyMethodInfo.MakeGenericMethod(typeof(string));
			var containMethod = typeof(string).GetMethod(METHOD_NAME_CONTAINS, [typeof(string)])!;

			var parameter = Expression.Parameter(typeof(string), "y");

			var containsMethodCall = Expression.Call(parameter, containMethod, ParameterHolder.Parameter(value, typeof(string)));
			var lambda = Expression.Lambda(containsMethodCall, parameter);
			var anyMethodCall = Expression.Call(anyMethod, propertyExpression, lambda);
			return anyMethodCall;
		}

		private static Expression CreateEqualsExpression(Expression propertyExpression, string value)
		{
			var method = typeof(string).GetMethod(METHOD_NAME_EQUALS, [typeof(string)])!;

			return NotNullAnd(propertyExpression, Expression.Call(propertyExpression, method, ParameterHolder.Parameter(value, typeof(string))));
		}

		private static Expression CreateStartsWithExpression(Expression propertyExpression, string value)
		{
			var method = typeof(string).GetMethod(METHOD_NAME_STARTS_WITH, [typeof(string)])!;

			return NotNullAnd(propertyExpression, Expression.Call(propertyExpression, method, ParameterHolder.Parameter(value, typeof(string))));
		}

		private static Expression CreateEndsWithExpression(Expression propertyExpression, string value)
		{
			var method = typeof(string).GetMethod(METHOD_NAME_ENDS_WITH, [typeof(string)])!;

			return NotNullAnd(propertyExpression, Expression.Call(propertyExpression, method, ParameterHolder.Parameter(value, typeof(string))));
		}
	}
}
