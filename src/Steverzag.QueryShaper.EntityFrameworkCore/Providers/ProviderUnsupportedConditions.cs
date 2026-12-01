using System.Collections.Frozen;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper.Filtering;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// The filter conditions each provider can't run correctly, for <see cref="QueryShaperOptions.UnsupportedConditions"/>, so a
	/// filter that uses one is a request error instead of a failure when the query runs or the wrong rows.
	/// </summary>
	/// <example><code>services.AddQueryShaper&lt;AppConfig&gt;(o => o.UnsupportedConditions.UnionWith(ProviderUnsupportedConditions.Sqlite));</code></example>
	public static class ProviderUnsupportedConditions
	{
		/// <summary>
		/// The conditions SQLite can't run: on <see cref="DateTimeOffset"/>, stored as text, the four comparisons don't
		/// translate and <see cref="FilterCondition.Equals"/> / <see cref="FilterCondition.NotEquals"/> compare the text, so
		/// they miss the same instant stored at another offset; on <see cref="ulong"/>, <see cref="FilterCondition.In"/> and
		/// <see cref="FilterCondition.NotIn"/> miss values above <see cref="long.MaxValue"/>.
		/// </summary>
		public static IReadOnlySet<UnsupportedCondition> Sqlite { get; } = new UnsupportedCondition[]
		{
			new(typeof(DateTimeOffset), FilterCondition.Equals),
			new(typeof(DateTimeOffset), FilterCondition.NotEquals),
			new(typeof(DateTimeOffset), FilterCondition.GreaterThan),
			new(typeof(DateTimeOffset), FilterCondition.GreaterThanOrEqual),
			new(typeof(DateTimeOffset), FilterCondition.LessThan),
			new(typeof(DateTimeOffset), FilterCondition.LessThanOrEqual),
			new(typeof(ulong), FilterCondition.In),
			new(typeof(ulong), FilterCondition.NotIn),
		}.ToFrozenSet();

		/// <summary>The conditions SQL Server can't run: none.</summary>
		public static IReadOnlySet<UnsupportedCondition> SqlServer { get; } = FrozenSet<UnsupportedCondition>.Empty;

		/// <summary>The conditions PostgreSQL can't run: none.</summary>
		public static IReadOnlySet<UnsupportedCondition> PostgreSql { get; } = FrozenSet<UnsupportedCondition>.Empty;

		/// <summary>Returns the conditions a provider can't run.</summary>
		/// <param name="providerName">The provider's name, one of the <see cref="ProviderNames"/>.</param>
		/// <returns>The conditions.</returns>
		/// <exception cref="NotSupportedException">The provider isn't one of the <see cref="ProviderNames"/>.</exception>
		public static IReadOnlySet<UnsupportedCondition> For(string providerName)
		{
			ArgumentNullException.ThrowIfNull(providerName);
			return providerName switch
			{
				ProviderNames.Sqlite => Sqlite,
				ProviderNames.SqlServer => SqlServer,
				ProviderNames.PostgreSql => PostgreSql,
				_ => throw new NotSupportedException(
					$"There is no list of unsupported conditions for the provider '{providerName}'. Known providers: " +
					$"{ProviderNames.Sqlite}, {ProviderNames.SqlServer}, {ProviderNames.PostgreSql}."),
			};
		}

		/// <summary>Returns the conditions the provider a context uses can't run.</summary>
		/// <param name="context">The context.</param>
		/// <returns>The conditions.</returns>
		/// <exception cref="InvalidOperationException">The context has no provider configured.</exception>
		/// <exception cref="NotSupportedException">The provider isn't one of the <see cref="ProviderNames"/>.</exception>
		public static IReadOnlySet<UnsupportedCondition> For(DbContext context)
		{
			ArgumentNullException.ThrowIfNull(context);
			return For(context.Database.ProviderName ?? throw new InvalidOperationException("The context has no database provider configured."));
		}
	}
}
