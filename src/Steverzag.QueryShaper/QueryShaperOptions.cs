using System.Collections.Frozen;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// The settings and guard rails <see cref="IQueryShaper"/> applies to client requests. Set them through
	/// <c>AddQueryShaper(o => …)</c> or the standard options pattern.
	/// </summary>
	/// <remarks>Invalid options, such as a cap below 1 or a default page size above the maximum, stop the host when it starts, or with no host fail when <see cref="IQueryShaper"/> is first resolved.</remarks>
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

		/// <summary>
		/// The longest text a filter value may have, in characters, each text in a list on its own: a longer one is a 400 at the
		/// filter's <c>value</c>. 1,000 by default.
		/// </summary>
		public int MaxValueLength { get; set; } = 1_000;

		/// <summary>The most keys a grouped request may group by, at most <see cref="Linq.GroupByKeys.MaxKeys"/>. 5 by default.</summary>
		public int MaxGroupKeys { get; set; } = 5;

		/// <summary>The most columns a table may have, with or without <c>groupBy</c> (the group keys are capped by <see cref="MaxGroupKeys"/>). 20 by default.</summary>
		public int MaxColumns { get; set; } = 20;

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

		/// <summary>
		/// The most sides a blend may have; a request past it is a 400 at the first side over it. 0, the default, turns blends
		/// off: a blend holds its sides in server memory, so an endpoint opts in by setting it (4 is a usual value).
		/// </summary>
		public int MaxBlendSides { get; set; }

		/// <summary>
		/// The most rows one side of a blend may have; a side past it is a 400 at the side, so the client groups or filters
		/// it. A row-set side is also under <see cref="MaxRowSetRows"/>. A blend row takes about 1 KB, so a full side holds
		/// some 10 MB. 10,000 by default.
		/// </summary>
		public int MaxBlendSideRows { get; set; } = 10_000;

		/// <summary>
		/// The most rows a blend's join may give; the join stops past it, a 400 at the side's <c>on</c>, which usually means
		/// its keys aren't unique. At about 1 KB a row, some 20 MB. 20,000 by default.
		/// </summary>
		public int MaxBlendRows { get; set; } = 20_000;

		/// <summary>
		/// The largest <c>depth</c> a describe call takes (<c>DescribeFields</c>, <c>DescribeSource</c>,
		/// <c>DescribeSources</c>); past it is a 400 at <c>depth</c>. 5 by default.
		/// </summary>
		public int MaxDescribeDepth { get; set; } = 5;

		/// <summary>
		/// The app's rules for the members a request's filters and orders may reach. A field that reaches a hidden member is
		/// rejected as if the member didn't exist. <see cref="SelectorPolicy.All"/> by default. What the database can't run
		/// goes in <see cref="QueryPreset"/>; a member is allowed only if both allow it.
		/// </summary>
		public SelectorPolicy SelectorPolicy { get; set; } = SelectorPolicy.All;

		/// <summary>
		/// What the database can't run: members, unsortable types and unsupported filter conditions, such as
		/// <c>SqlitePresets.Default</c> from the EF Core provider packages. <see langword="null"/> (the default) restricts
		/// nothing, and what the database can't run fails when the query runs. It applies to the queries an endpoint passes
		/// itself on a shaper in no store, their maps and default orders included. A named source uses its store's preset, and so do those queries on a shaper bound
		/// to a store's database or after <see cref="IQueryShaper.InStore{TDb}"/>.
		/// </summary>
		public QueryPreset? QueryPreset { get; set; }

		internal IReadOnlySet<Type> UnsortableTypes => QueryPreset?.UnsortableTypes ?? FrozenSet<Type>.Empty;

		internal IReadOnlySet<UnsupportedCondition> UnsupportedConditions => QueryPreset?.UnsupportedConditions ?? FrozenSet<UnsupportedCondition>.Empty;

		/// <summary>
		/// Where every order puts the rows whose value is null, whatever the direction: a request's order, a default order
		/// and a grouped request's order. <see langword="null"/> (the default) leaves it to the database: PostgreSQL sorts
		/// nulls as the largest value, SQL Server, SQLite and LINQ to objects as the smallest. It has no effect on a value
		/// that can't be null.
		/// </summary>
		public NullsPosition? OrderNulls { get; set; }

		internal Func<Type, System.Reflection.PropertyInfo, bool?>? Navigations => QueryPreset?.Navigations;

		internal QueryShaperOptions WithPreset(QueryPreset preset)
		{
			var copy = (QueryShaperOptions)MemberwiseClone();
			copy.QueryPreset = preset;
			return copy;
		}

		internal QueryShaperOptions InMemory(SelectorPolicy appPolicy)
		{
			var copy = (QueryShaperOptions)MemberwiseClone();
			copy.SelectorPolicy = appPolicy;
			copy.QueryPreset = null;
			return copy;
		}
	}
}
