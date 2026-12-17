using Microsoft.EntityFrameworkCore;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>One column per framework date/time type, plain and nullable. The probe reads every member of each.</summary>
	public class Moment
	{
		public int Id { get; set; }

		public DateTime At { get; set; }
		public DateTime? MaybeAt { get; set; }

		public DateTimeOffset AtOffset { get; set; }
		public DateTimeOffset? MaybeAtOffset { get; set; }

		public DateOnly Day { get; set; }
		public DateOnly? MaybeDay { get; set; }

		public TimeOnly Time { get; set; }
		public TimeOnly? MaybeTime { get; set; }

		public TimeSpan Duration { get; set; }
		public TimeSpan? MaybeDuration { get; set; }
	}

	public class MomentContext(DbContextOptions<MomentContext> options) : DbContext(options)
	{
		public DbSet<Moment> Moments => Set<Moment>();
		public DbSet<Scalar> Scalars => Set<Scalar>();
		public DbSet<Span> Spans => Set<Span>();
		public DbSet<Word> Words => Set<Word>();
		public DbSet<Lead> Leads => Set<Lead>();
		public DbSet<Tour> Tours => Set<Tour>();
		public DbSet<Contract> Contracts => Set<Contract>();
		public DbSet<Visit> Visits => Set<Visit>();

		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			modelBuilder.Entity<Moment>().Property(m => m.Id).ValueGeneratedNever();
			modelBuilder.Entity<Scalar>().Property(s => s.Id).ValueGeneratedNever();
			modelBuilder.Entity<Span>().Property(s => s.Id).ValueGeneratedNever();
			modelBuilder.Entity<Word>().Property(w => w.Id).ValueGeneratedNever();
			modelBuilder.Entity<Lead>().Property(l => l.Id).ValueGeneratedNever();
			modelBuilder.Entity<Tour>().Property(t => t.Id).ValueGeneratedNever();
			modelBuilder.Entity<Contract>().Property(c => c.Id).ValueGeneratedNever();
			modelBuilder.Entity<Contract>().Property(c => c.Amount).HasPrecision(18, 2);
			modelBuilder.Entity<Contract>().HasOne(c => c.Lead).WithMany(l => l.Contracts).HasForeignKey(c => c.LeadId);
			modelBuilder.Entity<Visit>().Property(v => v.Id).ValueGeneratedNever();
			modelBuilder.Entity<Visit>().HasIndex(v => v.LeadId);
		}
	}

	/// <summary>Text with accents and letters that don't decompose, for the accent-insensitive search.</summary>
	public class Word
	{
		public int Id { get; set; }
		public string Text { get; set; } = "";

		public static List<Word> Rows() =>
		[
			new() { Id = 1, Text = "José Pérez" },
			new() { Id = 2, Text = "Anna Müller" },
			new() { Id = 3, Text = "Łódź" },
			new() { Id = 4, Text = "jose" },
			new() { Id = 5, Text = "ÑANDÚ" },
			new() { Id = 6, Text = "Straße" },
			new() { Id = 7, Text = "Ørsted" },
		];
	}

	public enum Level
	{
		Low = 1,
		High = 3,
		Mid = 2,
	}

	/// <summary>One column per common scalar type, for the ordering probe. Values are chosen so that text order differs from value order.</summary>
	public class Scalar
	{
		public int Id { get; set; }
		public bool Flag { get; set; }
		public byte Tiny { get; set; }
		public short Small { get; set; }
		public int Number { get; set; }
		public long Big { get; set; }
		public ulong Huge { get; set; }
		public float Single { get; set; }
		public double Real { get; set; }
		public decimal Amount { get; set; }
		public decimal? MaybeAmount { get; set; }
		public char Letter { get; set; }
		public string Text { get; set; } = "";
		[System.ComponentModel.DataAnnotations.MaxLength(20)]
		public string Label { get; set; } = "label";
		public Guid Code { get; set; }
		public Level Level { get; set; }
		public byte[] Blob { get; set; } = [];

		public static List<Scalar> Rows() =>
		[
			new() { Id = 1, Flag = true, Tiny = 9, Small = -2, Number = 10, Big = 9_000_000_000, Huge = 18_446_744_073_709_551_615, Single = 2.5f, Real = 10.25, Amount = 10.5m, MaybeAmount = 10.5m, Letter = 'b', Text = "b", Code = Guid.Parse("00000000-0000-0000-0000-000000000002"), Level = Level.High, Blob = [2] },
			new() { Id = 2, Flag = false, Tiny = 10, Small = 3, Number = 9, Big = -1, Huge = 9_223_372_036_854_775_808, Single = -1f, Real = 9.5, Amount = 9.25m, MaybeAmount = 9.25m, Letter = 'a', Text = "ab", Code = Guid.Parse("01000000-0000-0000-0000-000000000000"), Level = Level.Low, Blob = [1, 5] },
			new() { Id = 3, Flag = true, Tiny = 1, Small = 100, Number = -5, Big = 42, Huge = 5, Single = 100f, Real = -3, Amount = -0.75m, MaybeAmount = null, Letter = 'c', Text = "a", Code = Guid.Parse("00000000-0000-0000-0000-000000000001"), Level = Level.Mid, Blob = [10] },
		];
	}

	public static class MomentSeed
	{
		/// <summary>
		/// Values every provider can store. PostgreSQL's <c>timestamptz</c> only takes UTC, so its offsets are 0.
		/// SQL Server stores a <c>TimeSpan</c> as <c>time</c>, so its durations stay within one day.
		/// The probe compares against the rows as read back, so a provider's storage precision isn't counted as a failure.
		/// </summary>
		public static List<Moment> Rows(bool utcOnly, bool durationsWithinOneDay)
		{
			var offsets = utcOnly
				? new[] { TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero, TimeSpan.Zero }
				: new[] { TimeSpan.FromHours(5), TimeSpan.Zero, TimeSpan.FromHours(-3.5), TimeSpan.FromHours(14) };

			var durations = durationsWithinOneDay
				? new[] { new TimeSpan(0, 23, 59, 59, 999), TimeSpan.Zero, new TimeSpan(0, 13, 45, 30, 123, 456).Add(TimeSpan.FromTicks(7)), new TimeSpan(0, 6, 7, 8, 500) }
				: new[] { new TimeSpan(3, 23, 59, 59, 999), TimeSpan.Zero, new TimeSpan(0, 13, 45, 30, 123, 456).Add(TimeSpan.FromTicks(7)), new TimeSpan(-2, -6, -7, -8, -500) };

			var instants = new[]
			{
				new DateTime(2024, 2, 29, 23, 59, 59, 999, DateTimeKind.Utc),
				new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
				new DateTime(2026, 11, 27, 13, 45, 30, 123, 456, DateTimeKind.Utc).AddTicks(7),
				new DateTime(1999, 12, 31, 6, 7, 8, 500, DateTimeKind.Utc),
			};

			return [.. Enumerable.Range(0, 4).Select(i =>
			{
				var at = instants[i];
				var atOffset = new DateTimeOffset(DateTime.SpecifyKind(at, DateTimeKind.Unspecified), offsets[i]);
				var last = i == 3;
				return new Moment
				{
					Id = i + 1,
					At = at,
					MaybeAt = last ? null : at,
					AtOffset = atOffset,
					MaybeAtOffset = last ? null : atOffset,
					Day = DateOnly.FromDateTime(at),
					MaybeDay = last ? null : DateOnly.FromDateTime(at),
					Time = TimeOnly.FromDateTime(at),
					MaybeTime = last ? null : TimeOnly.FromDateTime(at),
					Duration = durations[i],
					MaybeDuration = last ? null : durations[i],
				};
			})];
		}
	}
}
