using System.Linq.Expressions;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// A request applied for cursor paging, before it's read: <see cref="Rows"/> reads one row more than the page holds,
	/// and <see cref="ToPage"/> builds the page from what it read.
	/// </summary>
	/// <remarks>
	/// What <see cref="Extensibility.IQueryShaperPipeline.ForCursor{T}"/> returns. <c>CursorPage</c> reads <see cref="Rows"/> with
	/// <c>ToList</c>, the EF add-on's <c>CursorPageAsync</c> with <c>ToListAsync</c>.
	/// </remarks>
	/// <typeparam name="T">The row type.</typeparam>
	public sealed class CursorQuery<T>
	{
		private readonly Func<IReadOnlyList<object?>, string> _encode;

		internal CursorQuery(IQueryable<CursorRow<T>> rows, int pageSize, Func<IReadOnlyList<object?>, string> encode)
		{
			Rows = rows;
			PageSize = pageSize;
			_encode = encode;
		}

		internal static CursorQuery<T> Over(IQueryable<T> sorted, Keyset<T> keyset, int pageSize)
		{
			var parameter = Expression.Parameter(typeof(T), "p");
			var keys = Expression.NewArrayInit(typeof(object),
				keyset.Keys(parameter).Select(k => Expression.Convert(k.Key, typeof(object))));
			var row = Expression.MemberInit(
				Expression.New(typeof(CursorRow<T>)),
				Expression.Bind(typeof(CursorRow<T>).GetProperty(nameof(CursorRow<T>.Item))!, parameter),
				Expression.Bind(typeof(CursorRow<T>).GetProperty(nameof(CursorRow<T>.Keys))!, keys));
			var select = Expression.Lambda<Func<T, CursorRow<T>>>(row, parameter);
			return new CursorQuery<T>(sorted.Take(pageSize + 1).Select(select), pageSize, keyset.Write);
		}

		/// <summary>The rows after the cursor, in order, each with its order values: at most one more than <see cref="PageSize"/>.</summary>
		public IQueryable<CursorRow<T>> Rows { get; }

		/// <summary>The page size.</summary>
		public int PageSize { get; }

		/// <summary>Builds the page from the rows <see cref="Rows"/> read.</summary>
		/// <param name="rows">The rows read.</param>
		/// <returns>The page: up to <see cref="PageSize"/> rows, and a cursor when more were read.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="rows"/> is <see langword="null"/>.</exception>
		public CursorPage<T> ToPage(IReadOnlyList<CursorRow<T>> rows)
		{
			ArgumentNullException.ThrowIfNull(rows);
			var hasMore = rows.Count > PageSize;
			var items = hasMore ? rows.Take(PageSize) : rows;
			var next = hasMore ? _encode(rows[PageSize - 1].Keys) : null;
			return new CursorPage<T>(items.Select(r => r.Item), next, PageSize);
		}
	}

	/// <summary>A row read for cursor paging, with the values it's ordered by. Only <see cref="CursorQuery{T}"/> builds and reads it.</summary>
	/// <typeparam name="T">The row type.</typeparam>
	public sealed class CursorRow<T>
	{
		/// <summary>The row.</summary>
		public T Item { get; init; } = default!;

		/// <summary>The row's order values, one per order key.</summary>
		public IReadOnlyList<object?> Keys { get; init; } = [];
	}
}
