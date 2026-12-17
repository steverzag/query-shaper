using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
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

		/// <summary>Date arithmetic past its type's range fails (SQLite gives null instead).</summary>
		public virtual bool FailsOnDateOutOfRange => true;

		/// <summary>Whether the database takes any number of digits in <c>ROUND</c>, and gives a number .NET can't hold.</summary>
		public virtual bool ComputedDigitsCanOverflow => false;

		/// <summary>Computed decimal values compare and order (SQLite stores decimals as text and can't).</summary>
		public virtual bool ComparesComputedDecimals => true;

		/// <summary><c>Max</c> and <c>Min</c> run on a <see cref="Guid"/> (PostgreSQL has neither for a <c>uuid</c>, so its preset rejects them).</summary>
		public virtual bool HasGuidExtremes => true;

		/// <summary>Nulls sort after every value in ascending order (PostgreSQL); SQLite and SQL Server sort them first.</summary>
		public virtual bool NullsSortHigh => false;

		/// <summary>A case-sensitive comparison tells <c>ab</c> from <c>AB</c> (SQL Server's default collation can't).</summary>
		public virtual bool ComparesCase => true;

		/// <summary>Case is ignored for letters past ASCII too, such as <c>Á</c> and <c>á</c> (SQLite's <c>LIKE</c> folds ASCII only).</summary>
		public virtual bool FoldsNonAsciiCase => true;

		/// <summary>Runs once after the database is created, before the seed: for extensions the tests need.</summary>
		protected virtual Task OnCreatedAsync(MomentContext context) => Task.CompletedTask;

		/// <summary>How close a date difference read on the database is to the one in memory.</summary>
		public virtual double DateDifferenceTolerance => 1e-6;

		/// <summary>SQL the preset's <c>Diff…</c> writes, checked when not empty.</summary>
		public virtual IReadOnlyList<string> DateDifferenceSql => [];

		/// <summary>The SQL the preset folds a column's accents with, or <see langword="null"/> where it can't.</summary>
		public virtual string? AccentFoldingSql => null;

		/// <summary>A shaper with <see cref="Preset"/> and no configuration, for the requests the tests run.</summary>
		public IQueryShaper Shaper => _shaper ??= new ServiceCollection()
			.AddQueryShaper<NoConfiguration>(o => o.QueryPreset = Preset)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		private IQueryShaper? _shaper;

		private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, MemoryCache> CountingCaches = new();

		public List<Moment> Rows { get; private set; } = [];

		public MomentContext CreateContext()
		{
			var context = new MomentContext(_options ?? throw new InvalidOperationException("The database isn't started."));
			context.ChangeTracker.QueryTrackingBehavior = QueryTrackingBehavior.NoTracking;
			return context;
		}

		/// <summary>
		/// Contexts with a compiled-query cache apart from the default one, with no size limit. For tests that count
		/// compilations: the default cache is shared by every test class on the provider and capped, and a full cache drops
		/// entries, so a query compiled once may compile again. The cache is one per fixture type for the whole run (EF keeps
		/// the model in it too, so providers can't share one), which adds a single EF service provider per provider (EF allows
		/// twenty); the tests that use it must count queries no other test compiles.
		/// </summary>
		public Func<MomentContext> WithPrivateQueryCache()
		{
			var options = new DbContextOptionsBuilder<MomentContext>(_options ?? throw new InvalidOperationException("The database isn't started."))
				.UseMemoryCache(CountingCaches.GetOrAdd(GetType(), _ => new MemoryCache(new MemoryCacheOptions())))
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
