using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.EntityFrameworkCore;
using Testcontainers.MsSql;
using Testcontainers.PostgreSql;

namespace Steverzag.ProviderTests.Infrastructure
{
	/// <summary>A seeded database for one provider. SQL Server and PostgreSQL run in containers, so Docker must be running.</summary>
	public abstract class ProviderFixture : IAsyncLifetime
	{
		private DbContextOptions<MomentContext>? _options;

		public abstract Provider Provider { get; }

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
				context.Moments.AddRange(MomentSeed.Rows(Provider));
				context.Scalars.AddRange(Scalar.Rows());
				context.Spans.AddRange(Span.Rows(Provider));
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

	public sealed class SqliteFixture : ProviderFixture
	{
		private readonly SqliteConnection _connection = new("DataSource=:memory:");

		public override Provider Provider => Provider.Sqlite;

		protected override async Task<DbContextOptions<MomentContext>> StartAsync()
		{
			await _connection.OpenAsync();
			return new DbContextOptionsBuilder<MomentContext>().UseSqlite(_connection).Options;
		}

		public override Task DisposeAsync() => _connection.DisposeAsync().AsTask();
	}

	public sealed class SqlServerFixture : ProviderFixture
	{
		private readonly MsSqlContainer _container = new MsSqlBuilder("mcr.microsoft.com/mssql/server:2022-latest").Build();

		public override Provider Provider => Provider.SqlServer;

		protected override async Task<DbContextOptions<MomentContext>> StartAsync()
		{
			await _container.StartAsync();
			return new DbContextOptionsBuilder<MomentContext>().UseSqlServer(_container.GetConnectionString()).Options;
		}

		public override Task DisposeAsync() => _container.DisposeAsync().AsTask();
	}

	public sealed class PostgreSqlFixture : ProviderFixture
	{
		private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:17").Build();

		public override Provider Provider => Provider.PostgreSql;

		protected override async Task<DbContextOptions<MomentContext>> StartAsync()
		{
			await _container.StartAsync();
			return new DbContextOptionsBuilder<MomentContext>().UseNpgsql(_container.GetConnectionString()).Options;
		}

		public override Task DisposeAsync() => _container.DisposeAsync().AsTask();
	}
}
