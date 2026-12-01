using Steverzag.QueryShaper.Configuration.Mapping;
using Steverzag.QueryShaper.Filtering;

namespace Steverzag.QueryShaper.Describing
{
	/// <summary>
	/// The columns a registered map fills, and what a client may do with each through an <see cref="IQueryShaper"/>, as
	/// <see cref="IQueryShaper.DescribeColumns{TIn, TOut}"/> returns it.
	/// </summary>
	public sealed class ColumnsDescription
	{
		internal ColumnsDescription(MapDescription map, IReadOnlyList<ColumnDescription> columns, bool searchable, QueryLimits limits)
		{
			Map = map;
			Columns = columns;
			Searchable = searchable;
			Limits = limits;
		}

		/// <summary>The map's own description, as <see cref="IMapper.Describe{TIn, TOut}"/> returns it.</summary>
		public MapDescription Map { get; }

		/// <summary>The type the map reads from, which filters and orders name.</summary>
		public Type SourceType => Map.SourceType;

		/// <summary>The type the map creates.</summary>
		public Type DestinationType => Map.DestinationType;

		/// <summary>One entry per member the map fills, in <see cref="MapDescription.Members"/> order.</summary>
		public IReadOnlyList<ColumnDescription> Columns { get; }

		/// <summary>Whether a search is configured for <see cref="SourceType"/> and the member filter leaves it at least one lookup.</summary>
		public bool Searchable { get; }

		/// <summary>The caps a request is checked against.</summary>
		public QueryLimits Limits { get; }
	}

	/// <summary>
	/// One column a map fills, meaning a property of the destination type (not a database column), and whether the shaper
	/// accepts its selector as a <c>field</c>.
	/// </summary>
	public sealed class ColumnDescription
	{
		internal ColumnDescription(MappedMember member, bool queryable, IReadOnlyList<FilterCondition> conditions, bool sortable)
		{
			Member = member;
			Queryable = queryable;
			Conditions = conditions;
			Sortable = sortable;
		}

		/// <summary>The mapped member: destination property, selector, types and how it's filled.</summary>
		public MappedMember Member { get; }

		/// <summary>The destination property's name, such as <c>ReviewCount</c>.</summary>
		public string Name => Member.Name;

		/// <summary>The source selector to send as a filter or order <c>field</c> for this column.</summary>
		public string Selector => Member.Selector;

		/// <summary>
		/// Whether the shaper's member filter accepts <see cref="Selector"/>. A column whose selector reaches a hidden member
		/// is still in the output, since maps aren't filtered, but can't be filtered or ordered by.
		/// </summary>
		public bool Queryable { get; }

		/// <summary>
		/// The conditions a filter on the column accepts, without <see cref="QueryShaperOptions.UnsupportedConditions"/>; empty when
		/// it isn't <see cref="Queryable"/>.
		/// </summary>
		public IReadOnlyList<FilterCondition> Conditions { get; }

		/// <summary>Whether an order on the column is accepted; <see langword="false"/> when it isn't <see cref="Queryable"/>.</summary>
		public bool Sortable { get; }
	}
}
