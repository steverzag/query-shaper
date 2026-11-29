using System.Reflection;
using Steverzag.QueryShaper.Filtering;

namespace Steverzag.QueryShaper.Configuration.Mapping;

/// <summary>
/// What a registered map fills: each destination property, and the source selector that fills it. Read it with
/// <see cref="IMapper.Describe{TIn, TOut}"/>, for example to tell a UI which selector to send to filter or order a
/// column.
/// </summary>
/// <remarks>
/// The description is server configuration: it isn't checked against a <c>MemberFilter</c>. A selector it lists still
/// goes through the request's filter when a client sends it, so a member hidden from that client is rejected there.
/// </remarks>
public sealed class MapDescription
{
	internal MapDescription(Type sourceType, Type destinationType, IReadOnlyList<MappedMember> members)
	{
		SourceType = sourceType;
		DestinationType = destinationType;
		Members = members;
	}

	/// <summary>The type the map reads from.</summary>
	public Type SourceType { get; }

	/// <summary>The type the map creates.</summary>
	public Type DestinationType { get; }

	/// <summary>
	/// The destination properties the map fills, in the order <see cref="Type.GetProperties()"/> returns them. A property
	/// with no <c>ForMember</c> and no source property of the same name is left at its default and isn't listed.
	/// </summary>
	public IReadOnlyList<MappedMember> Members { get; }
}

/// <summary>One destination property of a map, and the source selector that fills it.</summary>
public sealed class MappedMember
{
	internal MappedMember(PropertyInfo property, string selector, Type sourceValueType, MemberSource mappedBy)
	{
		Property = property;
		Selector = selector;
		SourceValueType = sourceValueType;
		MappedBy = mappedBy;
	}

	/// <summary>The destination property's name, such as <c>ReviewCount</c>.</summary>
	public string Name => Property.Name;

	/// <summary>The destination property.</summary>
	public PropertyInfo Property { get; }

	/// <summary>The destination property's type.</summary>
	public Type Type => Property.PropertyType;

	/// <summary>
	/// The selector on the source type that fills the property, as text a client can send as a filter or order
	/// <c>field</c>: the <c>ForMember</c> selector written canonically (<c>Reviews|$FN_AGGR_COUNT</c>), or the property
	/// name for the same-name rule.
	/// </summary>
	public string Selector { get; }

	/// <summary>
	/// The type the selector produces, before it's converted to <see cref="Type"/>: <c>double?</c> for
	/// <c>Reviews.Stars|$FN_AGGR_AVG</c> mapped into a <c>double?</c>, <c>int</c> for an <c>int</c> mapped into a
	/// <c>long</c>. Filters and orders on <see cref="Selector"/> work on this type.
	/// </summary>
	public Type SourceValueType { get; }

	/// <summary>Whether a <c>ForMember</c> or the same-name rule fills the property.</summary>
	public MemberSource MappedBy { get; }

	/// <summary>
	/// The conditions a filter on <see cref="Selector"/> accepts: <see cref="FilterConditions.For"/> of
	/// <see cref="SourceValueType"/>.
	/// </summary>
	public IReadOnlyList<FilterCondition> Conditions => FilterConditions.For(SourceValueType);
}

/// <summary>How a map fills a destination property.</summary>
public enum MemberSource
{
	/// <summary>From the selector given to <c>ForMember</c>.</summary>
	ForMember,

	/// <summary>From the source property with the same name (case-sensitive).</summary>
	SameName,
}
