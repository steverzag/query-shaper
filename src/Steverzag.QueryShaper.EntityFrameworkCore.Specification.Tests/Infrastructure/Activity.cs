namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	public enum LeadStatus
	{
		New = 1,
		Won = 3,
		Lost = 2,
	}

	/// <summary>Three unrelated tables with columns of different types for the same idea, for the union probe (decision 089).</summary>
	public class Lead
	{
		public int Id { get; set; }
		public int RepId { get; set; }
		public DateTime CreatedAt { get; set; }
		public LeadStatus Status { get; set; }

		/// <summary>A model navigation, for the joins probe (decision 091.g): leads 2 and 3 have none.</summary>
		public List<Contract> Contracts { get; set; } = [];

		public static List<Lead> Rows() =>
		[
			new() { Id = 1, RepId = 7, CreatedAt = Utc(2026, 1, 10), Status = LeadStatus.Won },
			new() { Id = 2, RepId = 7, CreatedAt = Utc(2026, 6, 15), Status = LeadStatus.New },
			new() { Id = 3, RepId = 8, CreatedAt = Utc(2026, 7, 1), Status = LeadStatus.Lost },
			new() { Id = 4, RepId = 8, CreatedAt = Utc(2026, 9, 20), Status = LeadStatus.Won },
			new() { Id = 5, RepId = 7, CreatedAt = Utc(2026, 11, 2), Status = LeadStatus.New },
		];

		internal static DateTime Utc(int year, int month, int day) => new(year, month, day, 0, 0, 0, DateTimeKind.Utc);
	}

	public class Tour
	{
		public int Id { get; set; }
		public int LeadId { get; set; }
		public int RepId { get; set; }
		public DateTime Date { get; set; }
		public int Fee { get; set; }

		public static List<Tour> Rows() =>
		[
			new() { Id = 1, LeadId = 1, RepId = 7, Date = Lead.Utc(2026, 1, 20), Fee = 50 },
			new() { Id = 2, LeadId = 2, RepId = 7, Date = Lead.Utc(2026, 6, 25), Fee = 0 },
			new() { Id = 3, LeadId = 4, RepId = 8, Date = Lead.Utc(2026, 10, 5), Fee = 75 },
			new() { Id = 4, LeadId = 5, RepId = 7, Date = Lead.Utc(2026, 11, 12), Fee = 50 },
		];
	}

	public class Contract
	{
		public int Id { get; set; }
		public int LeadId { get; set; }
		public Lead? Lead { get; set; }
		public long RepId { get; set; }
		public DateTime? SignedAt { get; set; }
		public decimal Amount { get; set; }

		public static List<Contract> Rows() =>
		[
			new() { Id = 1, LeadId = 1, RepId = 7, SignedAt = Lead.Utc(2026, 2, 1), Amount = 1200.50m },
			new() { Id = 2, LeadId = 4, RepId = 8, SignedAt = Lead.Utc(2026, 10, 30), Amount = 980.25m },
			new() { Id = 3, LeadId = 5, RepId = 7, SignedAt = null, Amount = 300m },
		];
	}
}
