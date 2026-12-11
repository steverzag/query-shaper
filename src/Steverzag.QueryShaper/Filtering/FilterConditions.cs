using Steverzag.QueryShaper.Linq;
using System.Collections.Concurrent;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>Which <see cref="FilterCondition"/>s a filter accepts for a field of a given type.</summary>
	/// <remarks>
	/// The answer comes from the same rules the filter builder uses, so a condition listed here builds, and one left out
	/// is rejected with <see cref="FilterNotSupportedException"/> or
	/// <see cref="FilterConditionAndValueNotSupportedException"/>. It says what the library builds, not what
	/// every database translates: on SQLite, for example, a <see cref="DateTimeOffset"/> comparison builds but fails when
	/// the query runs (see "Filter values" in <c>docs/query-shaper/reference/requests.md</c>).
	/// </remarks>
	public static class FilterConditions
	{
		private static readonly ConcurrentDictionary<Type, IReadOnlyList<FilterCondition>> Cache = new();

		private static readonly FilterCondition[] Comparisons =
			[FilterCondition.GreaterThan, FilterCondition.GreaterThanOrEqual, FilterCondition.LessThan, FilterCondition.LessThanOrEqual];

		private static readonly FilterCondition[] Equality = [FilterCondition.Equals, FilterCondition.NotEquals];

		private static readonly FilterCondition[] Emptiness = [FilterCondition.IsEmpty, FilterCondition.IsNotEmpty];

		private static readonly FilterCondition[] Lists = [FilterCondition.In, FilterCondition.NotIn];

		private static readonly FilterCondition[] Text =
		[
			FilterCondition.StartsWith, FilterCondition.DoesNotStartWith, FilterCondition.EndsWith, FilterCondition.DoesNotEndWith,
			FilterCondition.Contains, FilterCondition.DoesNotContain,
		];

		private static readonly FilterCondition[] ElementLists =
		[
			FilterCondition.ContainsAny, FilterCondition.DoesNotContainAny, FilterCondition.ContainsAll, FilterCondition.DoesNotContainAll,
		];

		/// <summary>The conditions a filter accepts for a field of <paramref name="type"/>, in the enum's order.</summary>
		/// <param name="type">
		/// The field's type: the type its selector produces, such as <c>double?</c> for <c>Reviews.Stars|Average()</c>
		/// (a parsed selector's <c>Type</c>, or <c>MappedMember.SourceValueType</c>).
		/// </param>
		/// <returns>The conditions; empty for a type no filter accepts.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="type"/> is <see langword="null"/>.</exception>
		/// <example>
		/// <code>
		/// FilterConditions.For(typeof(DateTimeOffset?));
		/// // Equals, NotEquals, GreaterThan, GreaterThanOrEqual, LessThan, LessThanOrEqual, IsEmpty, IsNotEmpty, In, NotIn
		/// </code>
		/// </example>
		public static IReadOnlyList<FilterCondition> For(Type type)
		{
			ArgumentNullException.ThrowIfNull(type);
			return Cache.GetOrAdd(type, Compute);
		}

		private static IReadOnlyList<FilterCondition> Compute(Type type)
		{
			var underlying = Nullable.GetUnderlyingType(type);
			var isNullable = underlying is not null;
			underlying ??= type;

			var conditions = new HashSet<FilterCondition>();
			if (FilteringExtensions.IsScalarType(underlying))
			{
				conditions.UnionWith(Lists);
			}

			if (underlying == typeof(string))
			{
				conditions.UnionWith(Equality);
				conditions.UnionWith(Text);
				conditions.UnionWith(Emptiness);
			}
			else if (underlying == typeof(Guid) || underlying == typeof(bool) || underlying.IsEnum)
			{
				conditions.UnionWith(Equality);
				if (isNullable)
					conditions.UnionWith(Emptiness);
			}
			else if (FilteringExtensions.IsComparableNumberType(underlying))
			{
				conditions.UnionWith(Equality);
				conditions.UnionWith(Comparisons);
				conditions.UnionWith(Emptiness);
			}
			else if (underlying == typeof(DateTime) || underlying == typeof(DateOnly) || underlying == typeof(TimeOnly) || underlying == typeof(DateTimeOffset))
			{
				conditions.UnionWith(Equality);
				conditions.UnionWith(Comparisons);
				if (isNullable)
					conditions.UnionWith(Emptiness);
			}
			else if (SelectorExpressions.TryGetEnumerableElementType(underlying, out var elementType))
			{
				conditions.UnionWith(Emptiness);
				if (elementType == typeof(string))
				{
					conditions.Add(FilterCondition.Contains);
					conditions.Add(FilterCondition.DoesNotContain);
				}
				if (FilteringExtensions.IsScalarType(Nullable.GetUnderlyingType(elementType!) ?? elementType!))
				{
					conditions.UnionWith(ElementLists);
				}
			}
			else if (!underlying.IsValueType)
			{
				conditions.UnionWith(Emptiness);
			}

			return Enum.GetValues<FilterCondition>().Where(conditions.Contains).ToArray().AsReadOnly();
		}
	}
}
