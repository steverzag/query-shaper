using Microsoft.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>Registers the provider math fallbacks with a context's options.</summary>
	public static class DecimalMathDbContextOptionsExtensions
	{
		/// <summary>
		/// Lets SQLite run <c>ROUND</c>, <c>CEILING</c>, <c>FLOOR</c> and <c>TRUNCATE</c> on a <see cref="decimal"/>, which EF's
		/// SQLite provider can't translate, by computing them in <c>REAL</c>.
		/// </summary>
		/// <remarks>
		/// The rounding then has <see cref="double"/> precision on SQLite. Register it on SQLite only: on SQL Server and
		/// PostgreSQL, which translate these functions exactly, it would replace exact SQL with floating-point SQL.
		/// </remarks>
		/// <param name="optionsBuilder">The context's options.</param>
		/// <returns>The options, to chain more calls.</returns>
		/// <example><code>options.UseSqlite(connection).UseDecimalMathAsDouble();</code></example>
		public static DbContextOptionsBuilder UseDecimalMathAsDouble(this DbContextOptionsBuilder optionsBuilder)
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(DecimalMathAsDoubleInterceptor.Instance);
		}

		/// <inheritdoc cref="UseDecimalMathAsDouble(DbContextOptionsBuilder)"/>
		/// <typeparam name="TContext">The context type.</typeparam>
		public static DbContextOptionsBuilder<TContext> UseDecimalMathAsDouble<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder)
			where TContext : DbContext
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(DecimalMathAsDoubleInterceptor.Instance);
		}

		/// <summary>
		/// Lets PostgreSQL run <c>ROUND</c> with digits on a <see cref="double"/> (<c>Reviews.Stars|$FN_AGGR_AVG|$FN_MATH_ROUND(2)</c>),
		/// which Npgsql can't translate because PostgreSQL has no <c>round(double precision, int)</c>, by rounding in
		/// <c>numeric</c>: <c>round(x::numeric, 2)::double precision</c>.
		/// </summary>
		/// <remarks>
		/// It applies to <c>Math.Round(double, int)</c> only, which is what <c>$FN_MATH_ROUND(n)</c> builds on a <see cref="double"/>,
		/// <see cref="float"/> or integer value; every other math function already translates on PostgreSQL. It does nothing
		/// on other providers, so it's safe to register unconditionally: SQL Server and SQLite translate that overload
		/// already. In <c>numeric</c>, PostgreSQL rounds a half away from zero (<c>10.25</c> to one digit is <c>10.3</c>),
		/// where .NET rounds it to even. EF caches a query by its original expression, so register it for every context
		/// of a type, not only some of them.
		/// </remarks>
		/// <param name="optionsBuilder">The context's options.</param>
		/// <returns>The options, to chain more calls.</returns>
		/// <example><code>options.UseNpgsql(connectionString).UseDoubleRoundingAsDecimal();</code></example>
		public static DbContextOptionsBuilder UseDoubleRoundingAsDecimal(this DbContextOptionsBuilder optionsBuilder)
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(DoubleRoundingAsDecimalInterceptor.Instance);
		}

		/// <inheritdoc cref="UseDoubleRoundingAsDecimal(DbContextOptionsBuilder)"/>
		/// <typeparam name="TContext">The context type.</typeparam>
		public static DbContextOptionsBuilder<TContext> UseDoubleRoundingAsDecimal<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder)
			where TContext : DbContext
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(DoubleRoundingAsDecimalInterceptor.Instance);
		}
	}
}
