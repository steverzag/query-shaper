namespace Steverzag.QueryShaper;

internal readonly record struct PageWindow(int Skip, int Take)
{
	public static readonly PageWindow Unreachable = new(0, 0);

	public static PageWindow For(int pageIndex, int pageSize, CountMode count)
	{
		var offset = (pageIndex - 1L) * pageSize;
		return offset > int.MaxValue
			? Unreachable
			: new((int)offset, count == CountMode.None && pageSize < int.MaxValue ? pageSize + 1 : pageSize);
	}

	public int? Total(int read)
		=> read < Take && (read > 0 || Skip == 0) && (long)Skip + read <= int.MaxValue ? Skip + read : null;

	public int AtLeast(int read) => read == 0 ? 0 : (int)Math.Min(int.MaxValue, (long)Skip + read);
}
