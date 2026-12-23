namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	internal static class CountedPage
	{
		public static TableRequest PastTheEnd(this TableRequest request) => request with { Page = new PageRequest(Index: 100_000, Size: 1) };
	}
}
