using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A filter condition the database can't run correctly on a type, for <see cref="QueryShaperOptions.UnsupportedConditions"/>:
	/// on SQLite, for example, <see cref="FilterCondition.GreaterThan"/> on a <see cref="DateTimeOffset"/>.
	/// </summary>
	/// <param name="Type">The field's type, without <see cref="Nullable{T}"/>: <see cref="DateTimeOffset"/> also covers <c>DateTimeOffset?</c>.</param>
	/// <param name="Condition">The condition.</param>
	public readonly record struct UnsupportedCondition(Type Type, FilterCondition Condition)
	{
		internal static IReadOnlyList<FilterCondition> Filter(Type type, IReadOnlyList<FilterCondition> conditions, IReadOnlySet<UnsupportedCondition> unsupported)
		{
			if (unsupported.Count == 0)
				return conditions;
			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			return [.. conditions.Where(c => !unsupported.Contains(new(underlying, c)))];
		}

		internal static string? Problem(Type type, FilterCondition condition, IReadOnlySet<UnsupportedCondition> unsupported, string field)
		{
			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			return unsupported.Contains(new(underlying, condition))
				? $"'{field}' can't use {condition}: the database can't run it on {TypeDisplay.Name(underlying)} values."
				: null;
		}
	}
}
