using Microsoft.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>Registers the translation of an accent-insensitive search with a context's options.</summary>
	public static class AccentInsensitiveSearchDbContextOptionsExtensions
	{
		/// <summary>
		/// Lets PostgreSQL and SQL Server run a search configured with <c>ignoreAccents: true</c>, whose lookups and text are
		/// wrapped in <c>SearchText.FoldAccents</c>, so <c>jose</c> finds <c>José</c>.
		/// </summary>
		/// <remarks>
		/// <para>
		/// The search text is a parameter, so EF folds it in .NET before the query is sent; this folds the column. On
		/// PostgreSQL the column becomes <c>unaccent(x)</c>, which needs the <c>unaccent</c> extension in the database
		/// (<c>CREATE EXTENSION unaccent</c>, or <c>modelBuilder.HasPostgresExtension("unaccent")</c> in a migration).
		/// </para>
		/// <para>
		/// On SQL Server it becomes <c>x COLLATE Latin1_General_100_CS_AI</c>, which compares letters without their
		/// accents but with their case, so <c>caseSensitive: true</c> compares case even when the column's collation
		/// ignores it; without it, case is ignored as usual.
		/// </para>
		/// <para>
		/// SQLite has no function to remove accents, so a query with such a search throws <see cref="NotSupportedException"/>.
		/// Other providers are left as they are, and EF reports that the call can't be translated. It rewrites every
		/// <c>SearchText.FoldAccents</c> call, including one in a search written as an expression. EF caches a query by its
		/// original expression, so register it for every context of a type, not only some of them.
		/// </para>
		/// </remarks>
		/// <param name="optionsBuilder">The context's options.</param>
		/// <returns>The options, to chain more calls.</returns>
		/// <example><code>options.UseNpgsql(connectionString).UseAccentInsensitiveSearch();</code></example>
		public static DbContextOptionsBuilder UseAccentInsensitiveSearch(this DbContextOptionsBuilder optionsBuilder)
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(AccentInsensitiveSearchInterceptor.Instance);
		}

		/// <inheritdoc cref="UseAccentInsensitiveSearch(DbContextOptionsBuilder)"/>
		/// <typeparam name="TContext">The context type.</typeparam>
		public static DbContextOptionsBuilder<TContext> UseAccentInsensitiveSearch<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder)
			where TContext : DbContext
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(AccentInsensitiveSearchInterceptor.Instance);
		}
	}
}
