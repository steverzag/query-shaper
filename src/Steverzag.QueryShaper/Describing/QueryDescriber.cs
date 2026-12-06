using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal static class QueryDescriber
	{
		internal static QueryDescription DescribeFields<T>(MemberFilter filter, QueryShaperOptions options, bool searchable, string? from, int depth, Func<Type, string, RelationKind?>? relationOf = null)
		{
			ArgumentOutOfRangeException.ThrowIfLessThan(depth, 1);
			from ??= string.Empty;

			var limits = Limits(options);

			if (from.Length == 0)
			{
				var visitedRoot = new HashSet<Type> { typeof(T) };
				var rootFields = Fields<T>(filter, options, filter.Complete<T>(string.Empty), depth, visitedRoot, relationOf);
				return new QueryDescription(typeof(T), from, null, false, false, [], [], [], rootFields, searchable, limits);
			}

			Type chainType;
			try
			{
				chainType = TypeOf(filter.Parse<T>(from));
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException("from", ex.Message, ex);
			}

			var next = Next<T>(filter, from + ".");
			if (next is null || next.Members.Count == 0)
				next = Next<T>(filter, from + SelectorDefaults.PropertyDelimiter) ?? next;

			var visited = new HashSet<Type> { MembersType(chainType) };
			var fields = next is null ? [] : Fields<T>(filter, options, next, depth, visited, relationOf);
			return new QueryDescription(typeof(T), from, chainType, IsSortable(chainType, options), GroupedRequests.IsGroupable(chainType), Conditions(chainType, options), FunctionsAfter(chainType), OperatorCatalog.After(chainType), fields, searchable, limits);
		}

		internal static ColumnsDescription DescribeColumns<TIn>(MemberFilter filter, QueryShaperOptions options, bool searchable, MapDescription map)
		{
			var columns = new List<ColumnDescription>(map.Members.Count);
			foreach (var member in map.Members)
			{
				bool queryable;
				try
				{
					filter.Parse<TIn>(member.Selector);
					queryable = true;
				}
				catch (SelectorParseException)
				{
					queryable = false;
				}

				columns.Add(new ColumnDescription(member, queryable,
					queryable ? Conditions(member.SourceValueType, options) : [], queryable && IsSortable(member.SourceValueType, options)));
			}

			return new ColumnsDescription(map, columns, searchable, Limits(options));
		}

		private static QueryLimits Limits(QueryShaperOptions options) =>
			new(options.MaxFilters, options.MaxOrders, options.MaxListValues, options.MaxSearchLength, options.MaxPageSize, options.DefaultPageSize, options.MaxGroupKeys, options.MaxAggregates)
			{
				MaxGroupPageSize = options.EffectiveMaxGroupPageSize,
				DefaultGroupPageSize = options.EffectiveDefaultGroupPageSize,
				MaxVariables = options.MaxVariables,
				MaxNeighborOffset = options.MaxNeighborOffset,
				MaxUnionColumns = options.MaxUnionColumns,
				MaxUnionBranches = options.MaxUnionBranches,
				MaxRelationDepth = options.MaxRelationDepth,
				MaxJoins = options.MaxJoins,
			};

		private static List<FieldDescription> Fields<T>(MemberFilter filter, QueryShaperOptions options, SelectorContinuations next, int depth, HashSet<Type> visited, Func<Type, string, RelationKind?>? relationOf)
		{
			var separator = next.Separator switch
			{
				SelectorSeparator.Pipe => SelectorDefaults.PropertyDelimiter,
				SelectorSeparator.Dot => ".",
				_ => string.Empty,
			};

			var fields = new List<FieldDescription>(next.Members.Count);
			foreach (var member in next.Members)
			{
				var selector = next.Prefix + separator + member.Text;
				var membersType = MembersType(member.ChainType);
				List<FieldDescription> children = [];
				var hasMore = false;

				if (depth > 1 && visited.Add(membersType))
				{
					if (Next<T>(filter, selector + ".") is { } below)
						children = Fields<T>(filter, options, below, depth - 1, visited, relationOf);
					visited.Remove(membersType);
				}
				else
				{
					hasMore = Next<T>(filter, selector + ".") is { Members.Count: > 0 };
				}

				fields.Add(new FieldDescription(
					member.Name, selector, member.MemberType, member.ChainType, IsSortable(member.ChainType, options), GroupedRequests.IsGroupable(member.ChainType), Conditions(member.ChainType, options),
					FunctionsAfter(member.ChainType), OperatorCatalog.After(member.ChainType), children, hasMore, relationOf?.Invoke(MembersType(next.ChainType ?? typeof(T)), member.Name)));
			}

			return fields;
		}

		private static SelectorContinuations? Next<T>(MemberFilter filter, string prefix)
		{
			try
			{
				return filter.Complete<T>(prefix);
			}
			catch (Exception ex) when (ex is SelectorParseException or ArgumentException)
			{
				return null;
			}
		}

		private static IReadOnlyList<FilterCondition> Conditions(Type type, QueryShaperOptions options) =>
			UnsupportedCondition.Filter(type, FilterConditions.For(type), options.UnsupportedConditions);

		internal static bool IsSortable(Type type, QueryShaperOptions options) => Sortability.IsSortable(type, options.UnsortableTypes);

		private static List<FunctionMatch> FunctionsAfter(Type type) =>
			[.. FunctionCatalog.After(type).Where(match => match.Function.HasGenericForm)];

		private static Type MembersType(Type type)
		{
			if (FieldDescription.ElementOf(type) is { } element)
				type = element;
			return Nullable.GetUnderlyingType(type) ?? type;
		}

		private static Type TypeOf<T>(PropertySelector<T> selector) =>
			selector.Type ?? SelectorExpressions.CreateMemberAccess(Expression.Parameter(typeof(T), "x"), selector).Type;
	}
}
