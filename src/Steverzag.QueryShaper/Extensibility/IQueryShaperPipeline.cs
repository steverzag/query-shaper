namespace Steverzag.QueryShaper.Extensibility
{
	/// <summary>
	/// The steps the paging extensions (<c>Page</c>, <c>CursorPage</c>, <c>Table</c> and the EF add-on's <c>…Async</c>
	/// forms) use to finish a request: build the query to page, and check the page. An endpoint doesn't call these; it
	/// calls the extensions.
	/// </summary>
	/// <remarks>
	/// The shaper <c>AddQueryShaper</c> registers implements it. A hand-written <see cref="IQueryShaper"/> or a decorator
	/// implements it to support the paging extensions; get one from any shaper with <see cref="QueryShaperPipeline.For"/>.
	/// </remarks>
	public interface IQueryShaperPipeline
	{
		/// <summary>
		/// Applies a request as <see cref="IQueryShaper.Query{T}"/> does, and makes sure the rows have an order to page by.
		/// The page isn't applied.
		/// </summary>
		/// <remarks>
		/// The order is the request's, then a tie-breaker: the default order configured for <typeparamref name="T"/>, or
		/// <paramref name="fallbackOrder"/> when none is. With no request order, a source that's already ordered keeps its
		/// order; otherwise the tie-breaker alone orders it.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <param name="fallbackOrder">An order to use when no default is configured, such as the primary key the EF add-on passes. It's trusted: it isn't validated.</param>
		/// <returns>The query, searched, filtered and ordered.</returns>
		/// <exception cref="QueryRequestException">The request is invalid.</exception>
		/// <exception cref="InvalidOperationException">Nothing orders the rows: no request order, an unordered source, no default order and no fallback. That's a server error.</exception>
		IQueryable<T> ForPaging<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? fallbackOrder = null);

		/// <summary>
		/// Applies a request for cursor (keyset) paging: its search, filters and order, then only the rows after
		/// <c>page.after</c>, at most one more than the page size.
		/// </summary>
		/// <remarks>
		/// The order is the request's, then the default order configured for <typeparamref name="T"/>, then
		/// <paramref name="uniqueKey"/>, each field once; the source's own order is replaced. The last field must be unique,
		/// or rows are skipped where a page ends: with no <paramref name="uniqueKey"/>, the default order must end in one.
		/// Nulls go where <see cref="QueryShaperOptions.OrderNulls"/> says, or last when it's unset. A cursor holds the last
		/// row's order values, the default order's and the key's included, readable by whoever has it.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request. Its page has a size and an <c>after</c>, never an index.</param>
		/// <param name="uniqueKey">A unique key to end the order with, such as the primary key the EF add-on passes. It's trusted: it isn't validated against the selector policy.</param>
		/// <returns>The query to read, and how to build the page from what it reads.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, such as a page index or a cursor this endpoint didn't return (path <c>page.after</c>).</exception>
		/// <exception cref="InvalidOperationException">No default order is configured and no <paramref name="uniqueKey"/> is given, which is a server error.</exception>
		CursorQuery<T> ForCursor<T>(IQueryable<T> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null);

		/// <summary>
		/// Applies a request for cursor paging as <see cref="ForCursor{T}"/> does, then the registered map. The order values
		/// are read next to the mapped row, so they needn't be in it.
		/// </summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <param name="request">The request.</param>
		/// <param name="uniqueKey">A unique key to end the order with. It's trusted.</param>
		/// <returns>The query to read, and how to build the page from what it reads.</returns>
		/// <exception cref="QueryRequestException">The request is invalid.</exception>
		/// <exception cref="InvalidOperationException">No default order is configured and no <paramref name="uniqueKey"/> is given, or no map is registered for the pair.</exception>
		/// <exception cref="NotSupportedException">The registered mapper doesn't project with one <c>Select</c>.</exception>
		CursorQuery<TOut> ForCursor<TIn, TOut>(IQueryable<TIn> source, QueryRequest request, IReadOnlyList<OrderParameters>? uniqueKey = null);

		/// <summary>Fills in the default page size, and checks the page against the options.</summary>
		/// <param name="page">The requested page, or <see langword="null"/> for page 1 at the default size.</param>
		/// <returns>The page, with its size set.</returns>
		/// <exception cref="QueryRequestException">The index is below 1, or the size is below 1 or above <see cref="QueryShaperOptions.MaxPageSize"/>. The path is <c>index</c> or <c>size</c>.</exception>
		PageRequest ResolvePage(PageRequest? page);

		/// <summary>
		/// Fills in the default page size of a table with <c>groupBy</c>, and checks the page against the options: as
		/// <see cref="ResolvePage"/>, with <see cref="QueryShaperOptions.DefaultGroupPageSize"/> and
		/// <see cref="QueryShaperOptions.MaxGroupPageSize"/>.
		/// </summary>
		/// <param name="page">The requested page, or <see langword="null"/> for page 1 at the default size.</param>
		/// <returns>The page, with its size set.</returns>
		/// <exception cref="QueryRequestException">The index is below 1, or the size is below 1 or above the grouped maximum. The path is <c>index</c> or <c>size</c>.</exception>
		PageRequest ResolveGroupPage(PageRequest? page);

		/// <summary>
		/// What a read's failure says about the data: an overflow or a date out of range, as the shaper's presets
		/// (<see cref="QueryPreset.RecognizeDataError"/>) and the SQL standard's codes recognize it, or
		/// <see langword="null"/> for a failure that isn't the data's. The paging extensions turn a recognized one into a
		/// request error. By default, only the SQL standard's codes and .NET's exceptions are recognized.
		/// </summary>
		/// <param name="exception">The exception the read threw.</param>
		/// <returns>What the data ran into, or <see langword="null"/>.</returns>
		DataError? DataErrorOf(Exception exception) => DataErrors.Recognize(exception, []);

		/// <summary>
		/// What to tell the developer when a query of these rows, passed by an endpoint, couldn't be translated: that it ran
		/// with no preset, and which stores have one for it. <see langword="null"/> when a preset was in effect, or no store
		/// has a source of these rows. The paging extensions add it to the exception, which stays a server error. By default,
		/// <see langword="null"/>.
		/// </summary>
		/// <param name="rowType">The type of the query's rows.</param>
		/// <returns>The hint, or <see langword="null"/>.</returns>
		string? PresetHint(Type rowType) => null;
	}

	/// <summary>Gets the <see cref="IQueryShaperPipeline"/> of a shaper.</summary>
	public static class QueryShaperPipeline
	{
		/// <summary>
		/// The shaper itself, when it implements <see cref="IQueryShaperPipeline"/>, as the one <c>AddQueryShaper</c> registers
		/// does. A hand-written shaper or a decorator implements it to work with the paging extensions.
		/// </summary>
		/// <param name="shaper">The shaper.</param>
		/// <returns>Its pipeline.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="shaper"/> is <see langword="null"/>.</exception>
		/// <exception cref="NotSupportedException"><paramref name="shaper"/> doesn't implement <see cref="IQueryShaperPipeline"/>.</exception>
		public static IQueryShaperPipeline For(IQueryShaper shaper)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			return shaper as IQueryShaperPipeline
				?? throw new NotSupportedException($"{shaper.GetType().Name} doesn't implement {nameof(IQueryShaperPipeline)}, which the paging extensions need.");
		}
	}
}
