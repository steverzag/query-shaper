using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>A seeded database for one provider. SQL Server and PostgreSQL run in containers, so Docker must be running.</summary>
	public abstract class ProviderFixture : IAsyncLifetime
	{
		private DbContextOptions<MomentContext>? _options;

		/// <summary>A short name for the reports, such as <c>Sqlite</c>.</summary>
		public abstract string Name { get; }

		/// <summary>The preset the tests hold the provider to (decision 116): what it refuses is a 400, the rest must return the right rows.</summary>
		public abstract QueryPreset Preset { get; }

		// Data quirks (decision 116.2): how the database stores or reads values, not what the libraries build.

		/// <summary>Timestamps with a time zone take only UTC (PostgreSQL's <c>timestamptz</c>): the seed's offsets are 0, and a local or unspecified <see cref="DateTime"/> is refused.</summary>
		public virtual bool UtcOnlyTimestamps => false;

		/// <summary>A <see cref="TimeSpan"/> is stored as a time of day (SQL Server's <c>time</c>), so the seed's durations stay within one day.</summary>
		public virtual bool DurationsWithinOneDay => false;

		/// <summary>A date literal selected alone as a column reads back (SQL Server sends it as text and can't).</summary>
		public virtual bool ReadsDateLiteralColumns => true;

		/// <summary>Integer arithmetic and casts past their type fail (SQLite turns them into a real instead).</summary>
		public virtual bool FailsOnOverflow => true;

		/// <summary>Computed decimal values compare and order (SQLite stores decimals as text and can't).</summary>
		public virtual bool ComparesComputedDecimals => true;

		/// <summary>Nulls sort after every value in ascending order (PostgreSQL); SQLite and SQL Server sort them first.</summary>
		public virtual bool NullsSortHigh => false;

		/// <summary>A case-sensitive comparison tells <c>ab</c> from <c>AB</c> (SQL Server's default collation can't).</summary>
		public virtual bool ComparesCase => true;

		/// <summary>Case is ignored for letters past ASCII too, such as <c>Á</c> and <c>á</c> (SQLite's <c>LIKE</c> folds ASCII only).</summary>
		public virtual bool FoldsNonAsciiCase => true;

		/// <summary>Runs once after the database is created, before the seed: for extensions the tests need.</summary>
		protected virtual Task OnCreatedAsync(MomentContext context) => Task.CompletedTask;

		// Gaps the EF add-on's interceptors cover today. They become preset content when presets carry function rules
		// (decision 097): a hidden function or a provider version of it, and these properties go.

		/// <summary><c>Round</c>, <c>Ceiling</c>, <c>Floor</c> and <c>Truncate</c> on a <see cref="decimal"/> translate (not on SQLite).</summary>
		public virtual bool RoundsDecimals => true;

		/// <summary><c>Round(digits)</c> on a <see cref="double"/> translates (not on PostgreSQL, which has no <c>round(double precision, int)</c>).</summary>
		public virtual bool RoundsDoublesToDigits => true;

		/// <summary><c>AddYears</c> down to <c>AddSeconds</c> on a <see cref="DateTimeOffset"/> translate (not on SQLite).</summary>
		public virtual bool AddsToDateTimeOffsets => true;

		/// <summary>The date types whose <c>Diff…</c> (days down to microseconds) translates without <c>UseDateDifferenceTranslation</c>.</summary>
		public virtual IReadOnlySet<Type> DateDifferenceTypes { get; } = new HashSet<Type> { typeof(DateOnly) };

		/// <summary>The date types whose <c>Diff…</c> translates with <c>UseDateDifferenceTranslation</c>.</summary>
		public virtual IReadOnlySet<Type> DateDifferenceTypesWithFallback { get; } = AllDateTypes;

		/// <summary>The date types whose <c>DiffMonths</c> / <c>DiffYears</c> translate without the fallback.</summary>
		public virtual IReadOnlySet<Type> CalendarDifferenceTypes { get; } = AllDateTypes;

		/// <summary>The date types whose <c>DiffMonths</c> / <c>DiffYears</c> translate with the fallback.</summary>
		public virtual IReadOnlySet<Type> CalendarDifferenceTypesWithFallback { get; } = AllDateTypes;

		/// <summary>How close a difference read through the fallback is to the one in memory.</summary>
		public virtual double DateDifferenceTolerance => 1e-6;

		/// <summary>SQL the date difference fallback writes, checked when not empty.</summary>
		public virtual IReadOnlyList<string> DateDifferenceFallbackSql => [];

		/// <summary>The SQL <c>UseAccentInsensitiveSearch</c> folds a column with, or <see langword="null"/> where it refuses.</summary>
		public virtual string? AccentFoldingSql => null;

		protected static readonly IReadOnlySet<Type> AllDateTypes = new HashSet<Type> { typeof(DateTime), typeof(DateTimeOffset), typeof(DateOnly) };

		public List<Moment> Rows { get; private set; } = [];

		public MomentContext CreateContext()
		{
			var context = new MomentContext(_options ?? throw new InvalidOperationException("The database isn't started."));
			context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
			return context;
		}

		/// <summary>
		/// A context on the same database, with extra options such as an interceptor. It gets its own internal service
		/// provider, so its compiled-query cache isn't shared with <see cref="CreateContext()"/>'s: a query compiled with an
		/// interceptor's rewrite would otherwise be reused by a context without it.
		/// </summary>
		public MomentContext CreateContext(Action<DbContextOptionsBuilder<MomentContext>> configure)
		{
			var builder = new DbContextOptionsBuilder<MomentContext>(_options ?? throw new InvalidOperationException("The database isn't started."));
			builder.EnableServiceProviderCaching(false);
			configure(builder);
			var context = new MomentContext(builder.Options);
			context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
			return context;
		}

		/// <summary>
		/// Contexts with a compiled-query cache of their own, shared by every context the returned function creates, with no
		/// size limit. For tests that count compilations: the default cache is shared by every test class on the provider
		/// and capped, and a full cache drops a new entry, so a query compiled once may compile again.
		/// </summary>
		public Func<MomentContext> WithPrivateQueryCache()
		{
			var options = new DbContextOptionsBuilder<MomentContext>(_options ?? throw new InvalidOperationException("The database isn't started."))
				.UseMemoryCache(new MemoryCache(new MemoryCacheOptions()))
				.Options;
			return () =>
			{
				var context = new MomentContext(options);
				context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
				return context;
			};
		}

		public async Task InitializeAsync()
		{
			_options = await StartAsync();

			await using (var context = CreateContext())
			{
				await context.Database.EnsureCreatedAsync();
				await OnCreatedAsync(context);
				context.Moments.AddRange(MomentSeed.Rows(UtcOnlyTimestamps, DurationsWithinOneDay));
				context.Scalars.AddRange(Scalar.Rows());
				context.Spans.AddRange(Span.Rows(UtcOnlyTimestamps));
				context.Words.AddRange(Word.Rows());
				context.Leads.AddRange(Lead.Rows());
				context.Tours.AddRange(Tour.Rows());
				context.Contracts.AddRange(Contract.Rows());
				context.Visits.AddRange(Visit.Rows());
				await context.SaveChangesAsync();
			}

			await using (var context = CreateContext())
			{
				Rows = await context.Moments.OrderBy(m => m.Id).ToListAsync();
				Scalars = await context.Scalars.OrderBy(s => s.Id).ToListAsync();
				Spans = await context.Spans.OrderBy(s => s.Id).ToListAsync();
			}
		}

		public List<Scalar> Scalars { get; private set; } = [];

		public List<Span> Spans { get; private set; } = [];

		protected abstract Task<DbContextOptions<MomentContext>> StartAsync();

		public abstract Task DisposeAsync();
	}
}
