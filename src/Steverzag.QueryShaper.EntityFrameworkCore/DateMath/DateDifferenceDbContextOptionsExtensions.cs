using Microsoft.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>Registers the date difference fallback with a context's options.</summary>
	public static class DateDifferenceDbContextOptionsExtensions
	{
		/// <summary>
		/// Lets SQL Server and SQLite run <c>$FN_DT_DIFFDAYS</c>, <c>DIFFHOURS</c>, <c>DIFFMINUTES</c>, <c>DIFFSECONDS</c> and
		/// <c>DIFFWEEKS</c>, which build <c>(end - start).TotalDays</c> and friends: neither provider translates a date
		/// subtraction. It also covers <c>DIFFMONTHS</c> and <c>DIFFYEARS</c> where they need it.
		/// </summary>
		/// <remarks>
		/// <para>
		/// On SQL Server, a <see cref="DateTime"/> or <see cref="DateTimeOffset"/> difference becomes <c>DATEDIFF(minute, …)</c>
		/// plus the remainder in microseconds, which is exact, and a <see cref="DateOnly"/> one <c>DATEDIFF(day, …)</c>. On
		/// SQLite, a <see cref="DateTime"/> difference is read through <c>julianday()</c>, accurate to about a millisecond;
		/// SQLite still has no difference for <see cref="DateTimeOffset"/> or <see cref="DateOnly"/>. PostgreSQL translates
		/// all of them without this, so it does nothing there and on other providers, and it's safe to register
		/// unconditionally.
		/// </para>
		/// <para>
		/// <c>DIFFMONTHS</c> and <c>DIFFYEARS</c> are built from date parts, which translate without it on PostgreSQL, and for
		/// <see cref="DateOnly"/> everywhere. On SQL Server it reads a <see cref="DateTimeOffset"/>'s parts
		/// <c>AT TIME ZONE 'UTC'</c> (SQL Server has no <c>UtcDateTime</c>); on SQLite it compares two times of day as ticks
		/// since midnight, for <see cref="DateTime"/>.
		/// </para>
		/// <para>
		/// It rewrites every <c>(a - b).TotalDays</c>, <c>TotalHours</c>, <c>TotalMinutes</c> and <c>TotalSeconds</c> on two
		/// dates; on SQL Server every <c>a.DayNumber - b.DayNumber</c> on two <see cref="DateOnly"/> values and every part of a
		/// <see cref="DateTimeOffset"/>'s <c>UtcDateTime</c>; and on SQLite every comparison of two <see cref="DateTime"/>
		/// <c>TimeOfDay</c> values, whether a selector built it or not. EF caches a query by its original expression, so register it for every context of a
		/// type, not only some of them.
		/// </para>
		/// </remarks>
		/// <param name="optionsBuilder">The context's options.</param>
		/// <returns>The options, to chain more calls.</returns>
		/// <example><code>options.UseSqlServer(connectionString).UseDateDifferenceTranslation();</code></example>
		public static DbContextOptionsBuilder UseDateDifferenceTranslation(this DbContextOptionsBuilder optionsBuilder)
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(DateDifferenceInterceptor.Instance);
		}

		/// <inheritdoc cref="UseDateDifferenceTranslation(DbContextOptionsBuilder)"/>
		/// <typeparam name="TContext">The context type.</typeparam>
		public static DbContextOptionsBuilder<TContext> UseDateDifferenceTranslation<TContext>(this DbContextOptionsBuilder<TContext> optionsBuilder)
			where TContext : DbContext
		{
			ArgumentNullException.ThrowIfNull(optionsBuilder);
			return optionsBuilder.AddInterceptors(DateDifferenceInterceptor.Instance);
		}
	}
}
