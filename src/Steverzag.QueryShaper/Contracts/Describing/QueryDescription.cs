using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	/// <summary>What rows a <see cref="QueryDescription"/> describes, as <see cref="QueryDescription.Kind"/> reports it.</summary>
	[System.Text.Json.Serialization.JsonConverter(typeof(Serialization.NameOnlyEnumConverter<DataSourceKind>))]
	public enum DataSourceKind
	{
		/// <summary>A source's rows, or a type's: <see cref="QueryDescription.Root"/> is the source type.</summary>
		Source,
		/// <summary>A union's columns. <see cref="QueryDescription.Root"/> is QueryShaper's own row type.</summary>
		Union,
		/// <summary>A row set's columns. <see cref="QueryDescription.Root"/> is QueryShaper's own row type.</summary>
		RowSet,
		/// <summary>A blend's sides and top layer. <see cref="QueryDescription.Root"/> is QueryShaper's own row type.</summary>
		Blend,
	}

	/// <summary>
	/// What a client may send to an <see cref="IQueryShaper"/> for one source type, as
	/// <see cref="IQueryShaper.DescribeFields{T}(string?, int)"/> returns it: the fields below <see cref="From"/>, under the
	/// shaper's selector policy, and the request caps.
	/// </summary>
	public sealed class QueryDescription
	{
		internal QueryDescription(
			Type root,
			string from,
			Type? chainType,
			bool sortable,
			bool groupable,
			IReadOnlyList<FilterCondition> conditions,
			IReadOnlyList<FunctionMatch> functions,
			IReadOnlyList<OperatorMatch> operators,
			IReadOnlyList<FieldDescription> fields,
			bool searchable,
			QueryLimits limits)
		{
			Root = root;
			From = from;
			ChainType = chainType;
			Sortable = sortable;
			Groupable = groupable;
			Conditions = conditions;
			Functions = functions;
			Operators = operators;
			Fields = fields;
			Searchable = searchable;
			Limits = limits;
		}

		/// <summary>
		/// The source type. For a union, a row set or a blend (see <see cref="Kind"/>) it's QueryShaper's own row type, which
		/// a client shouldn't show or rely on.
		/// </summary>
		public Type Root { get; }

		/// <summary>What rows this describes: a source's, a union's, a row set's or a blend's.</summary>
		public DataSourceKind Kind { get; private init; }

		/// <summary>The selector the description starts from, as written, or an empty string for <see cref="Root"/>.</summary>
		public string From { get; }

		/// <summary>The type <see cref="From"/> builds, or <see langword="null"/> when it's empty.</summary>
		public Type? ChainType { get; }

		/// <summary>The element type when <see cref="ChainType"/> is a collection, or <see langword="null"/>.</summary>
		public Type? ElementType => ChainType is null ? null : FieldDescription.ElementOf(ChainType);

		/// <summary>Whether <see cref="ChainType"/> is a collection, which is where aggregates apply.</summary>
		public bool IsCollection => ElementType is not null;

		/// <summary>
		/// The conditions a filter on <see cref="From"/> accepts: <see cref="FilterConditions.For"/> of <see cref="ChainType"/>,
		/// without <see cref="QueryShaperOptions.UnsupportedConditions"/>; empty when it's empty.
		/// </summary>
		public IReadOnlyList<FilterCondition> Conditions { get; }

		/// <summary>Whether an order on <see cref="From"/> is accepted; <see langword="false"/> when it's empty.</summary>
		public bool Sortable { get; }

		/// <summary>
		/// Whether <see cref="From"/> is accepted as a key in a grouped request's <c>groupBy</c>; <see langword="false"/> when
		/// it's empty.
		/// </summary>
		public bool Groupable { get; }

		/// <summary>The functions that can follow <see cref="From"/> after a <c>|</c>; empty when it's empty.</summary>
		public IReadOnlyList<FunctionMatch> Functions { get; }

		/// <summary>
		/// The operators that can follow <see cref="From"/> in a condition field (decision 079): <see cref="OperatorCatalog.After(Type, PropertySelectors.SelectorPolicy)"/> under the shaper's policy
		/// of <see cref="ChainType"/>; empty when it's empty.
		/// </summary>
		public IReadOnlyList<OperatorMatch> Operators { get; }

		/// <summary>The fields below <see cref="From"/>, each of which the shaper accepts as a <c>field</c>.</summary>
		public IReadOnlyList<FieldDescription> Fields { get; }

		/// <summary>Whether a search is configured for <see cref="Root"/> and the selector policy leaves it at least one lookup.</summary>
		public bool Searchable { get; }

		/// <summary>The caps a request is checked against.</summary>
		public QueryLimits Limits { get; }

		internal QueryDescription With(string from, IReadOnlyList<FieldDescription> fields, Type? root = null) =>
			new(root ?? Root, from, ChainType, Sortable, Groupable, Conditions, Functions, Operators, fields, Searchable, Limits) { Kind = Kind };

		internal QueryDescription OnGroup(string from, Type root, Func<string, string>? selector = null) =>
			new(root, from, ChainType, Sortable, false, Conditions, Functions, Operators, [.. Fields.Select(f => f.OnGroup(selector ?? (s => s)))], Searchable, Limits) { Kind = Kind };

		internal QueryDescription Of(DataSourceKind kind) =>
			new(Root, From, ChainType, Sortable, Groupable, Conditions, Functions, Operators, Fields, Searchable, Limits) { Kind = kind };
	}

	/// <summary>One field a client may send as a <c>field</c>, as <see cref="QueryDescription.Fields"/> lists it.</summary>
	public sealed class FieldDescription
	{
		internal FieldDescription(
			string name,
			string selector,
			Type memberType,
			Type chainType,
			bool sortable,
			bool groupable,
			IReadOnlyList<FilterCondition> conditions,
			IReadOnlyList<FunctionMatch> functions,
			IReadOnlyList<OperatorMatch> operators,
			IReadOnlyList<FieldDescription> fields,
			bool hasMore,
			RelationKind? relation = null,
			JoinKind? join = null,
			bool joinable = false)
		{
			Joinable = joinable;
			Relation = relation;
			Join = join;
			Name = name;
			Selector = selector;
			MemberType = memberType;
			ChainType = chainType;
			Sortable = sortable;
			Groupable = groupable;
			Conditions = conditions;
			Functions = functions;
			Operators = operators;
			Fields = fields;
			HasMore = hasMore;
		}

		/// <summary>The property's name.</summary>
		public string Name { get; }

		/// <summary>
		/// Whether the field is a relation the server declared: <see cref="RelationKind.Many"/> for a collection of related
		/// rows (offer aggregates), <see cref="RelationKind.One"/> for a related row or <see langword="null"/> (offer its
		/// members), or <see langword="null"/> for a plain member. Listed only by a shaper bound with
		/// <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>, in a store.
		/// </summary>
		public RelationKind? Relation { get; }

		/// <summary>
		/// Whether the field is a join's alias, as <see cref="IQueryShaper.DescribeSourceAsync(TableDataSource, string?, int, bool, IReadOnlyDictionary{string, QueryVariable}?, CancellationToken)"/>
		/// lists it: the join's kind, <see cref="JoinKind.Left"/> when the side's fields may be <see langword="null"/>, or
		/// <see langword="null"/> for any other field. The alias's <see cref="Fields"/> are the joined side's, written after
		/// it (<c>v.Page</c>).
		/// </summary>
		public JoinKind? Join { get; }

		/// <summary>
		/// Whether a join from the field's row can follow it (<c>{ "relation": "Orders", "as": "o" }</c>): a relation the
		/// server declared, or a navigation to other rows, judged by <see cref="QueryShaperOptions.Navigations"/> when it's
		/// set and by the member's shape (a class, or a collection of classes) otherwise. A join starts from the source or an
		/// earlier alias, one step per entry, so a field further down is joined from an alias of its row.
		/// </summary>
		public bool Joinable { get; }

		/// <summary>The text to send as a filter or order <c>field</c>, such as <c>Category.Name</c>.</summary>
		public string Selector { get; }

		/// <summary>The property's own type: <c>Stars</c> on a review is <c>int</c>.</summary>
		public Type MemberType { get; }

		/// <summary>The type <see cref="Selector"/> builds: <c>Reviews.Stars</c> is <c>IEnumerable&lt;int&gt;</c>.</summary>
		public Type ChainType { get; }

		/// <summary>The element type when <see cref="ChainType"/> is a collection, or <see langword="null"/>.</summary>
		public Type? ElementType => ElementOf(ChainType);

		/// <summary>Whether <see cref="ChainType"/> is a collection, which is where aggregates apply.</summary>
		public bool IsCollection => ElementType is not null;

		/// <summary>
		/// The conditions a filter on <see cref="Selector"/> accepts: <see cref="FilterConditions.For"/> of <see cref="ChainType"/>,
		/// without <see cref="QueryShaperOptions.UnsupportedConditions"/>.
		/// </summary>
		public IReadOnlyList<FilterCondition> Conditions { get; }

		/// <summary>Whether an order on <see cref="Selector"/> is accepted: a single value whose type the database can sort.</summary>
		public bool Sortable { get; }

		/// <summary>
		/// Whether <see cref="Selector"/> is accepted as a key in a grouped request's <c>groupBy</c>: a single value. Unlike
		/// <see cref="Sortable"/>, a type in <see cref="QueryShaperOptions.UnsortableTypes"/> can still be a key.
		/// </summary>
		public bool Groupable { get; }

		/// <summary>The functions that can follow <see cref="Selector"/> after a <c>|</c>, such as the aggregates on a collection.</summary>
		public IReadOnlyList<FunctionMatch> Functions { get; }

		/// <summary>
		/// The operators that can follow <see cref="Selector"/> in a condition field (decision 079), such as <c>&gt;</c> on a
		/// number or <c>&amp;&amp;</c> on a <see cref="bool"/>: <see cref="OperatorCatalog.After(Type, PropertySelectors.SelectorPolicy)"/> under the shaper's policy of <see cref="ChainType"/>.
		/// </summary>
		public IReadOnlyList<OperatorMatch> Operators { get; }

		/// <summary>The fields below this one, up to the requested depth.</summary>
		public IReadOnlyList<FieldDescription> Fields { get; }

		/// <summary>
		/// Whether there are fields below this one that <see cref="Fields"/> leaves out, because of the depth or because
		/// the type is already on the way down. Call <see cref="IQueryShaper.DescribeFields{T}(string?, int)"/> with
		/// <see cref="Selector"/> as <c>from</c> to list them.
		/// </summary>
		public bool HasMore { get; }

		internal FieldDescription Renamed(string name, Func<string, string> selector) =>
			new(name, selector(Selector), MemberType, ChainType, Sortable, Groupable, Conditions, Functions, Operators,
				[.. Fields.Select(f => f.Renamed(f.Name, selector))], HasMore, Relation, Join, Joinable);

		internal FieldDescription OnGroup(Func<string, string> selector) =>
			new(Name, selector(Selector), MemberType, ChainType, Sortable, false, Conditions, Functions, Operators,
				[.. Fields.Select(f => f.OnGroup(selector))], HasMore, Relation, Join, Joinable);

		internal FieldDescription WithPrefix(string prefix) =>
			new(Name, prefix + Selector, MemberType, ChainType, Sortable, Groupable, Conditions, Functions, Operators,
				[.. Fields.Select(f => f.WithPrefix(prefix))], HasMore, Relation, Join, Joinable);

		internal static Type? ElementOf(Type type) =>
			PropertySelectors.SelectorExpressions.TryGetEnumerableElementType(type, out var element) ? element : null;
	}

	/// <summary>The caps from <see cref="QueryShaperOptions"/> that a request is checked against.</summary>
	/// <param name="MaxFilters">See <see cref="QueryShaperOptions.MaxFilters"/>.</param>
	/// <param name="MaxOrders">See <see cref="QueryShaperOptions.MaxOrders"/>.</param>
	/// <param name="MaxListValues">See <see cref="QueryShaperOptions.MaxListValues"/>.</param>
	/// <param name="MaxSearchLength">See <see cref="QueryShaperOptions.MaxSearchLength"/>.</param>
	/// <param name="MaxPageSize">See <see cref="QueryShaperOptions.MaxPageSize"/>.</param>
	/// <param name="DefaultPageSize">See <see cref="QueryShaperOptions.DefaultPageSize"/>.</param>
	/// <param name="MaxGroupKeys">See <see cref="QueryShaperOptions.MaxGroupKeys"/>.</param>
	/// <param name="MaxColumns">See <see cref="QueryShaperOptions.MaxColumns"/>.</param>
	public sealed record QueryLimits(int MaxFilters, int MaxOrders, int MaxListValues, int MaxSearchLength, int MaxPageSize, int DefaultPageSize, int MaxGroupKeys, int MaxColumns)
	{
		/// <summary>The largest page of a grouped request: <see cref="QueryShaperOptions.MaxGroupPageSize"/>, or <see cref="MaxPageSize"/> when it isn't set.</summary>
		public int MaxGroupPageSize { get; init; } = MaxPageSize;

		/// <summary>The page size of a grouped request that doesn't give one, worked out as <see cref="QueryShaperOptions.DefaultGroupPageSize"/> describes.</summary>
		public int DefaultGroupPageSize { get; init; } = Math.Min(DefaultPageSize, MaxPageSize);

		/// <summary>See <see cref="QueryShaperOptions.MaxValueLength"/>.</summary>
		public int MaxValueLength { get; init; } = 1_000;

		/// <summary>See <see cref="QueryShaperOptions.MaxVariables"/>.</summary>
		public int MaxVariables { get; init; } = 10;

		/// <summary>See <see cref="QueryShaperOptions.MaxNeighborOffset"/>.</summary>
		public int MaxNeighborOffset { get; init; } = 12;

		/// <summary>See <see cref="QueryShaperOptions.MaxUnionColumns"/>.</summary>
		public int MaxUnionColumns { get; init; } = Linq.UnionRow.SlotsPerType;

		/// <summary>See <see cref="QueryShaperOptions.MaxUnionBranches"/>.</summary>
		public int MaxUnionBranches { get; init; } = 10;

		/// <summary>See <see cref="QueryShaperOptions.MaxRelationDepth"/>.</summary>
		public int MaxRelationDepth { get; init; } = 3;

		/// <summary>See <see cref="QueryShaperOptions.MaxJoins"/>.</summary>
		public int MaxJoins { get; init; } = 3;

		/// <summary>See <see cref="QueryShaperOptions.MaxRowSetColumns"/>.</summary>
		public int MaxRowSetColumns { get; init; } = Linq.TextRow.SlotsPerType;

		/// <summary>See <see cref="QueryShaperOptions.MaxRowSetRows"/>.</summary>
		public int MaxRowSetRows { get; init; } = 50_000;

		/// <summary>See <see cref="QueryShaperOptions.MaxBlendSides"/>.</summary>
		public int MaxBlendSides { get; init; }

		/// <summary>See <see cref="QueryShaperOptions.MaxBlendSideRows"/>.</summary>
		public int MaxBlendSideRows { get; init; } = 10_000;

		/// <summary>See <see cref="QueryShaperOptions.MaxBlendRows"/>.</summary>
		public int MaxBlendRows { get; init; } = 20_000;

		/// <summary>See <see cref="QueryShaperOptions.MaxDescribeDepth"/>.</summary>
		public int MaxDescribeDepth { get; init; } = 5;
	}
}
