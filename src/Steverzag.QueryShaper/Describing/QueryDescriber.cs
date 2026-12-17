using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal static class QueryDescriber
	{
		internal static QueryDescription DescribeFields<T>(SelectorPolicy policy, QueryShaperOptions options, bool searchable, string? from, int depth, Func<Type, string, RelationKind?>? relationOf = null, Func<Type, string, Type, bool>? joinable = null, FunctionSet[]? sets = null, SelectorNames? names = null)
		{
			names ??= SelectorNames.Empty;
			from ??= string.Empty;
			CheckDepth(depth, from, options);

			var limits = Limits(options);

			if (from.Length == 0)
			{
				var visitedRoot = new HashSet<Type> { typeof(T) };
				var rootFields = Fields<T>(policy, options, Next<T>(policy, string.Empty, sets, names)!, depth, visitedRoot, relationOf, joinable, sets, names);
				return new QueryDescription(typeof(T), from, null, false, false, [], [], [], rootFields, searchable, limits);
			}

			Type chainType;
			try
			{
				chainType = TypeOf(sets is null ? policy.Parse<T>(from, names) : policy.Parse<T>(from, names, sets));
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException("from", ex.Message, ex);
			}

			var next = Next<T>(policy, from + ".", sets, names);
			if (next is null || next.Members.Count == 0)
				next = Next<T>(policy, from + SelectorDefaults.PropertyDelimiter, sets, names) ?? next;

			var visited = new HashSet<Type> { MembersType(chainType) };
			var fields = next is null || depth == 0 ? [] : Fields<T>(policy, options, next, depth, visited, relationOf, joinable, sets, names);
			return new QueryDescription(typeof(T), from, chainType, IsSortable(chainType, options), GroupedRequests.IsGroupable(chainType), Conditions(chainType, options), FunctionsAfter<T>(policy, from, chainType, sets, names), OperatorCatalog.After(chainType, policy), fields, searchable, limits);
		}

		internal static void CheckDepth(int depth, string? from, QueryShaperOptions options)
		{
			var max = options.MaxDescribeDepth;
			if (depth < 0 || depth > max)
			{
				throw new QueryRequestException("depth", $"The depth must be from 0 to {max}, not {depth}.");
			}
			if (depth == 0 && string.IsNullOrEmpty(from))
			{
				throw new QueryRequestException("depth", $"A depth of 0 describes the field at 'from' alone; with no 'from', give a depth from 1 to {max}.");
			}
		}

		internal static FieldDescription JoinField(string alias, Type type, JoinKind kind, IReadOnlyList<FieldDescription> fields, bool hasMore, SelectorPolicy policy, QueryShaperOptions options) =>
			new(alias, alias, type, type, IsSortable(type, options), GroupedRequests.IsGroupable(type), Conditions(type, options), FunctionsAfter(type, policy),
				OperatorCatalog.After(type, policy), [.. fields.Select(f => f.WithPrefix(alias + "."))], hasMore, relation: null, join: kind);

		internal static QueryDescription Joined(QueryDescription source, IReadOnlyList<FieldDescription> aliases) =>
			new(source.Root, source.From, null, false, false, [], [], [], [.. source.Fields, .. aliases], source.Searchable, source.Limits);

		internal static QueryDescription OfSide(Type root, string from, string alias, Type sideType, QueryDescription side, bool searchable, SelectorPolicy policy, QueryShaperOptions options)
		{
			var fields = side.Fields.Select(f => f.WithPrefix(alias + ".")).ToList();
			return side.ChainType is null
				? new(root, from, sideType, IsSortable(sideType, options), GroupedRequests.IsGroupable(sideType), Conditions(sideType, options), FunctionsAfter(sideType, policy),
					OperatorCatalog.After(sideType, policy), fields, searchable, side.Limits)
				: new(root, from, side.ChainType, side.Sortable, side.Groupable, side.Conditions, side.Functions, side.Operators, fields, searchable, side.Limits);
		}

		internal static QueryDescription OfRowSet(IReadOnlyList<string> columns, string from, QueryShaperOptions options)
		{
			var text = typeof(string);
			if (from.Length == 0)
			{
				var fields = columns.Select(c => new FieldDescription(c, c, text, text, IsSortable(text, options), true, Conditions(text, options),
					FunctionsAfter(text, options.SelectorPolicy), OperatorCatalog.After(text, options.SelectorPolicy), [], false)).ToList();
				return new QueryDescription(typeof(Linq.TextRow), from, null, false, false, [], [], [], fields, true, Limits(options));
			}
			return new QueryDescription(typeof(Linq.TextRow), from, text, IsSortable(text, options), true, Conditions(text, options),
				FunctionsAfter(text, options.SelectorPolicy), OperatorCatalog.After(text, options.SelectorPolicy), [], true, Limits(options));
		}

		internal static QueryDescription OfBlend(IReadOnlyList<(string Alias, JoinKind Kind, IReadOnlyList<(string Name, Type Type)> Columns)> sides, string from, QueryShaperOptions options)
		{
			var root = typeof(Linq.UnionRow);
			FieldDescription Column(string alias, string name, Type type) => new(name, $"{alias}.{name}", type, type, IsSortable(type, options),
				GroupedRequests.IsGroupable(type), Conditions(type, options), FunctionsAfter(type, options.SelectorPolicy), OperatorCatalog.After(type, options.SelectorPolicy), [], false);

			if (from.Length == 0)
			{
				var aliases = sides.Select(s => new FieldDescription(s.Alias, s.Alias, root, root, false, false, [], [], [],
					[.. s.Columns.Select(c => Column(s.Alias, c.Name, c.Type))], false, join: s.Kind)).ToList();
				return new QueryDescription(root, from, null, false, false, [], [], [], aliases, false, Limits(options));
			}

			var dot = from.IndexOf('.');
			var side = sides.First(s => s.Alias == (dot < 0 ? from : from[..dot]));
			if (dot < 0)
			{
				return new QueryDescription(root, from, root, false, false, [], [], [], [.. side.Columns.Select(c => Column(side.Alias, c.Name, c.Type))], false, Limits(options));
			}
			var type = side.Columns.First(c => c.Name == from[(dot + 1)..]).Type;
			return new QueryDescription(root, from, type, IsSortable(type, options), GroupedRequests.IsGroupable(type), Conditions(type, options),
				FunctionsAfter(type, options.SelectorPolicy), OperatorCatalog.After(type, options.SelectorPolicy), [], false, Limits(options));
		}

		internal static ColumnsDescription DescribeColumns<TIn>(SelectorPolicy policy, QueryShaperOptions options, bool searchable, MapDescription map)
		{
			var columns = new List<ColumnDescription>(map.Members.Count);
			foreach (var member in map.Members)
			{
				bool queryable;
				try
				{
					policy.Parse<TIn>(member.Selector);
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

		internal static QueryLimits Limits(QueryShaperOptions options) =>
			new(options.MaxFilters, options.MaxOrders, options.MaxListValues, options.MaxSearchLength, options.MaxPageSize, options.DefaultPageSize, options.MaxGroupKeys, options.MaxColumns)
			{
				MaxGroupPageSize = options.EffectiveMaxGroupPageSize,
				DefaultGroupPageSize = options.EffectiveDefaultGroupPageSize,
				MaxValueLength = options.MaxValueLength,
				MaxVariables = options.MaxVariables,
				MaxNeighborOffset = options.MaxNeighborOffset,
				MaxUnionColumns = options.MaxUnionColumns,
				MaxUnionBranches = options.MaxUnionBranches,
				MaxRelationDepth = options.MaxRelationDepth,
				MaxJoins = options.MaxJoins,
				MaxRowSetColumns = options.MaxRowSetColumns,
				MaxRowSetRows = options.MaxRowSetRows,
				MaxBlendSides = options.MaxBlendSides,
				MaxBlendSideRows = options.MaxBlendSideRows,
				MaxBlendRows = options.MaxBlendRows,
				MaxDescribeDepth = options.MaxDescribeDepth,
			};

		private static List<FieldDescription> Fields<T>(SelectorPolicy policy, QueryShaperOptions options, SelectorContinuations next, int depth, HashSet<Type> visited, Func<Type, string, RelationKind?>? relationOf, Func<Type, string, Type, bool>? joinable, FunctionSet[]? sets, SelectorNames names)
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
					if (Next<T>(policy, selector + ".", sets, names) is { } below)
						children = Fields<T>(policy, options, below, depth - 1, visited, relationOf, joinable, sets, names);
					visited.Remove(membersType);
				}
				else
				{
					hasMore = Next<T>(policy, selector + ".", sets, names) is { Members.Count: > 0 };
				}

				fields.Add(new FieldDescription(
					member.Name, selector, member.MemberType, member.ChainType, IsSortable(member.ChainType, options), GroupedRequests.IsGroupable(member.ChainType), Conditions(member.ChainType, options),
					FunctionsAfter<T>(policy, selector, member.ChainType, sets, names), OperatorCatalog.After(member.ChainType, policy), children, hasMore, relationOf?.Invoke(MembersType(next.ChainType ?? typeof(T)), member.Name),
					joinable: joinable?.Invoke(MembersType(next.ChainType ?? typeof(T)), member.Name, member.MemberType) ?? false));
			}

			return fields;
		}

		private static SelectorContinuations? Next<T>(SelectorPolicy policy, string prefix, FunctionSet[]? sets, SelectorNames names)
		{
			try
			{
				return policy.Complete<T>(prefix, names, sets ?? []);
			}
			catch (Exception ex) when (ex is SelectorParseException or ArgumentException)
			{
				return null;
			}
		}

		private static IReadOnlyList<FilterCondition> Conditions(Type type, QueryShaperOptions options) =>
			UnsupportedCondition.Filter(type, FilterConditions.For(type), options.UnsupportedConditions);

		internal static bool IsSortable(Type type, QueryShaperOptions options) => Sortability.IsSortable(type, options.UnsortableTypes);

		private static List<FunctionMatch> FunctionsAfter(Type type, SelectorPolicy policy) =>
			[.. FunctionCatalog.After(type, policy).Where(match => match.Function.HasGenericForm)];

		private static List<FunctionMatch> FunctionsAfter<T>(SelectorPolicy policy, string selector, Type type, FunctionSet[]? sets, SelectorNames names)
		{
			if (sets is null)
				return FunctionsAfter(type, policy);
			var next = Next<T>(policy, $"({selector}){SelectorDefaults.PropertyDelimiter}", sets, names);
			return next is null ? FunctionsAfter(type, policy) : [.. next.Functions.Where(match => match.Function.HasGenericForm)];
		}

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
