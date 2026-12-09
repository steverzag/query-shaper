namespace Steverzag.QueryShaper.EntityFrameworkCore;

internal static class PaginationGuard
{
	public static void ValidatePage(int pageIndex, int pageSize)
	{
		ArgumentOutOfRangeException.ThrowIfLessThan(pageIndex, 1);
		ArgumentOutOfRangeException.ThrowIfLessThan(pageSize, 1);
	}

	public static int RequireSize(PageRequest page)
		=> page.Size ?? throw new ArgumentException(
			$"The page has no size. Set {nameof(PageRequest.Size)}, or resolve the page with {nameof(Extensibility.IQueryShaperPipeline)}.{nameof(Extensibility.IQueryShaperPipeline.ResolvePage)}.",
			nameof(page));

	public static bool TryGetSkip(int pageIndex, int pageSize, out int skip)
	{
		long offset = (pageIndex - 1L) * pageSize;
		if (offset > int.MaxValue)
		{
			skip = 0;
			return false;
		}

		skip = (int)offset;
		return true;
	}
}
