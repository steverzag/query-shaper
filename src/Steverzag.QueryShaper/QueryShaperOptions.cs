using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// The settings and guard rails <see cref="IQueryShaper"/> applies to client requests. Set them through
	/// <c>AddQueryShaper(o => …)</c> or the standard options pattern.
	/// </summary>
	/// <remarks>Invalid options, such as a cap below 1 or a default page size above the maximum, fail when <see cref="IQueryShaper"/> is first resolved.</remarks>
	public sealed class QueryShaperOptions
	{
		/// <summary>The page size for a request that doesn't give one. 10 by default.</summary>
		public int DefaultPageSize { get; set; } = 10;

		/// <summary>The largest page size a request may ask for. A larger size is rejected, not clamped. 100 by default.</summary>
		public int MaxPageSize { get; set; } = 100;

		/// <summary>
		/// The largest page size a grouped request may ask for, apart from the grids' <see cref="MaxPageSize"/>, since a
		/// report often needs every group on one page. <see langword="null"/> (the default) uses <see cref="MaxPageSize"/>.
		/// </summary>
		public int? MaxGroupPageSize { get; set; }

		/// <summary>
		/// The page size for a grouped request that doesn't give one. <see langword="null"/> (the default) uses
		/// <see cref="DefaultPageSize"/>, or the grouped maximum if that's smaller.
		/// </summary>
		public int? DefaultGroupPageSize { get; set; }

		internal int EffectiveMaxGroupPageSize => MaxGroupPageSize ?? MaxPageSize;

		internal int EffectiveDefaultGroupPageSize => DefaultGroupPageSize ?? Math.Min(DefaultPageSize, EffectiveMaxGroupPageSize);

		/// <summary>The most filter nodes a request may have, groups included, so it also bounds how deeply groups nest. 50 by default.</summary>
		public int MaxFilters { get; set; } = 50;

		/// <summary>The most values in one list condition (<c>In</c>, <c>NotIn</c>, <c>ContainsAny</c>, <c>ContainsAll</c>). 100 by default.</summary>
		public int MaxListValues { get; set; } = 100;

		/// <summary>The most orders a request may have. 10 by default.</summary>
		public int MaxOrders { get; set; } = 10;

		/// <summary>The longest search a request may have, in characters, white space included. 200 by default.</summary>
		public int MaxSearchLength { get; set; } = 200;

		/// <summary>The most keys a grouped request may group by, at most <see cref="Linq.GroupByKeys.MaxKeys"/>. 5 by default.</summary>
		public int MaxGroupKeys { get; set; } = 5;

		/// <summary>The most aggregates a grouped request may compute. 20 by default.</summary>
		public int MaxAggregates { get; set; } = 20;

		/// <summary>The most variables a request's <c>let</c> may have. 10 by default.</summary>
		public int MaxVariables { get; set; } = 10;

		/// <summary>
		/// How far a table column may reach with <c>Previous(n)</c> and <c>Next(n)</c>, in rows. The readers read that many
		/// extra rows on each side of the page. 12 by default (the same month last year).
		/// </summary>
		public int MaxNeighborOffset { get; set; } = 12;

		/// <summary>The most columns a union may have, at most <see cref="Linq.UnionRow.SlotsPerType"/>. 20 by default.</summary>
		public int MaxUnionColumns { get; set; } = Linq.UnionRow.SlotsPerType;

		/// <summary>The most branches a union may have. 10 by default.</summary>
		public int MaxUnionBranches { get; set; } = 10;

		/// <summary>
		/// How many relations (<c>AddRelationMany</c>, <c>AddRelationOne</c>) one field may nest, each a subquery:
		/// <c>Visits|First()|Contact|Visits</c> nests three, and so does <c>Visits|Sum(Contact|Visits|Count())</c>. A field
		/// past it is a 400 at the field. 3 by default.
		/// </summary>
		public int MaxRelationDepth { get; set; } = 3;

		/// <summary>
		/// The most joins one source may have: a request's <c>join</c> list, or each union branch's on its own. Each join can
		/// multiply the rows, so the default stays low. A request past it is a 400 at the first join over it. 0 turns joins
		/// off. 3 by default, four sides in a row.
		/// </summary>
		public int MaxJoins { get; set; } = 3;

		/// <summary>
		/// The most columns a row set (<c>AddRowSets</c>) may have, at most <see cref="Linq.TextRow.SlotsPerType"/>. A row set
		/// with more is an app error, an <see cref="InvalidOperationException"/>. 64 by default.
		/// </summary>
		public int MaxRowSetColumns { get; set; } = Linq.TextRow.SlotsPerType;

		/// <summary>
		/// The most rows a table request may read from a row set; reading stops at the next one, and the request is a 400 at
		/// <c>dataSource.rowSet</c>. 50,000 by default.
		/// </summary>
		public int MaxRowSetRows { get; set; } = 50_000;

		/// <summary>The most sides a blend may have; a request past it is a 400 at the first side over it. 0 turns blends off. 4 by default.</summary>
		public int MaxBlendSides { get; set; } = 4;

		/// <summary>
		/// The most rows one side of a blend may have; a side past it is a 400 at the side, so the client groups or filters
		/// it. A row-set side is also under <see cref="MaxRowSetRows"/>. 50,000 by default.
		/// </summary>
		public int MaxBlendSideRows { get; set; } = 50_000;

		/// <summary>
		/// The most rows a blend's join may give; the join stops past it, a 400 at the side's <c>on</c>, which usually means
		/// its keys aren't unique. 100,000 by default.
		/// </summary>
		public int MaxBlendRows { get; set; } = 100_000;

		/// <summary>
		/// The largest <c>depth</c> a describe call takes (<c>DescribeFields</c>, <c>DescribeSource</c>,
		/// <c>DescribeSources</c>); past it is a 400 at <c>depth</c>. 5 by default.
		/// </summary>
		public int MaxDescribeDepth { get; set; } = 5;

		/// <summary>
		/// The members a request's filters and orders may reach. A field that reaches a hidden member is rejected as if
		/// the member didn't exist. <see cref="SelectorPolicy.All"/> by default; consider <see cref="SelectorPolicy.Portable"/>
		/// or a provider preset from the EF Core add-on.
		/// </summary>
		public SelectorPolicy SelectorPolicy { get; set; } = SelectorPolicy.All;

		/// <summary>
		/// Types the database can't sort, such as <see cref="decimal"/> on SQLite. An order on one is rejected as a request
		/// error instead of failing when the query runs. Empty by default; the EF Core add-on has a list per provider.
		/// </summary>
		public ISet<Type> UnsortableTypes { get; set; } = new HashSet<Type>();

		/// <summary>
		/// Filter conditions the database can't run correctly on a type, such as comparing <see cref="DateTimeOffset"/> values
		/// on SQLite. A filter that uses one is rejected as a request error instead of failing when the query runs or
		/// returning the wrong rows. Empty by default; the EF Core add-on has a list per provider.
		/// </summary>
		public ISet<UnsupportedCondition> UnsupportedConditions { get; set; } = new HashSet<UnsupportedCondition>();

		/// <summary>
		/// Where every order puts the rows whose value is null, whatever the direction: a request's order, a default order
		/// and a grouped request's order. <see langword="null"/> (the default) leaves it to the database: PostgreSQL sorts
		/// nulls as the largest value, SQL Server, SQLite and LINQ to objects as the smallest. It has no effect on a value
		/// that can't be null.
		/// </summary>
		public NullsPosition? OrderNulls { get; set; }

		/// <summary>
		/// Which members of a row type are navigations a join may follow, from the model: <see langword="true"/> for a
		/// navigation, <see langword="false"/> for a member that isn't one, such as a complex type, and <see langword="null"/>
		/// for a type it doesn't know, which is judged by its shape (a class, or a collection of classes). A join of a member
		/// it rejects is a request error that says to read its members instead, and
		/// <see cref="FieldDescription.Joinable"/> follows it. <see langword="null"/> (the default) judges every member by its
		/// shape. The EF Core add-on builds it from a model.
		/// </summary>
		public Func<Type, System.Reflection.PropertyInfo, bool?>? Navigations { get; set; }

		internal QueryShaperOptions InMemory()
		{
			var copy = (QueryShaperOptions)MemberwiseClone();
			copy.SelectorPolicy = SelectorPolicy.All;
			copy.UnsortableTypes = new HashSet<Type>();
			copy.UnsupportedConditions = new HashSet<UnsupportedCondition>();
			return copy;
		}
	}
}
