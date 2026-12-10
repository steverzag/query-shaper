namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>
	/// A web visit that points at a lead by id with no navigation, for the relations probe (decision 090.8). The key is
	/// nullable (an anonymous visit), one visit points at a lead that doesn't exist, and <see cref="Bot"/> is what the
	/// restricted source leaves out.
	/// </summary>
	public class Visit
	{
		public int Id { get; set; }
		public int? LeadId { get; set; }
		public DateTime At { get; set; }
		public string Page { get; set; } = "";
		public bool Bot { get; set; }

		public static List<Visit> Rows() =>
		[
			new() { Id = 1, LeadId = 1, At = Lead.Utc(2026, 1, 12), Page = "/pricing" },
			new() { Id = 2, LeadId = 1, At = Lead.Utc(2026, 2, 3), Page = "/home" },
			new() { Id = 3, LeadId = 2, At = Lead.Utc(2026, 6, 20), Page = "/pricing" },
			new() { Id = 4, LeadId = 3, At = Lead.Utc(2026, 7, 2), Page = "/blog" },
			new() { Id = 5, LeadId = 3, At = Lead.Utc(2026, 7, 3), Page = "/home", Bot = true },
			new() { Id = 6, LeadId = 4, At = Lead.Utc(2026, 9, 25), Page = "/pricing" },
			new() { Id = 7, LeadId = null, At = Lead.Utc(2026, 10, 1), Page = "/home" },
			new() { Id = 8, LeadId = 9, At = Lead.Utc(2026, 10, 2), Page = "/blog" },
			new() { Id = 9, LeadId = 4, At = Lead.Utc(2026, 10, 10), Page = "/contact" },
		];
	}
}
