using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper
{
	/// <summary>Checks a request without running it, such as a saved view before it's stored.</summary>
	public static class QueryShaperValidationExtensions
	{
		/// <summary>
		/// Checks a request as <see cref="QueryShaperPagingExtensions.Page{T}(IQueryShaper, IQueryable{T}, QueryRequest)"/>
		/// would, page included, without reading anything: each problem is the <see cref="QueryRequestException"/> that
		/// <c>Page</c> or <c>PageAsync</c> would throw, at the same path.
		/// </summary>
		/// <remarks>
		/// Only the request is checked. Whether the server can order the rows (a default order, or the EF add-on's primary
		/// key) isn't, since that doesn't depend on the request.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query the request would run on. Nothing is read from it.</param>
		/// <param name="request">The request.</param>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <example>
		/// <code>
		/// app.MapPost("/views", (SavedView view, AppDb db, IQueryShaper shaper) =>
		/// {
		///     shaper.Validate(db.Orders, view.Request);   // a 400 at the request's path, as when it runs
		///     …
		/// });
		/// </code>
		/// </example>
		public static void Validate<T>(this IQueryShaper shaper, IQueryable<T> source, QueryRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			DefaultQueryShaper.Within("page", () => QueryShaperPipeline.For(shaper).ResolvePage(request.Page));
			_ = shaper.Query(source, request);
		}

		/// <summary>
		/// Checks a table request as <c>Table</c> or <c>TableAsync</c> would, page included, without reading anything: each
		/// problem is the <see cref="QueryRequestException"/> they would throw, at the same path.
		/// </summary>
		/// <remarks>
		/// Only the request is checked. Whether the server can order the rows of a table without <c>groupBy</c> isn't, since
		/// that doesn't depend on the request; a hand-written <see cref="IQueryShaper"/> may still report it.
		/// </remarks>
		/// <typeparam name="T">The source type.</typeparam>
		/// <param name="shaper">The shaper.</param>
		/// <param name="source">The query the request would run on. Nothing is read from it.</param>
		/// <param name="request">The request.</param>
		/// <exception cref="QueryRequestException">The request is invalid. A page error's path starts with <c>page</c>, such as <c>page.size</c>.</exception>
		/// <example>
		/// <code>
		/// shaper.Validate(db.OrderLines, view.Table);
		/// </code>
		/// </example>
		public static void Validate<T>(this IQueryShaper shaper, IQueryable<T> source, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(source);
			ArgumentNullException.ThrowIfNull(request);
			QueryShaperPagingExtensions.ResolveTablePage(shaper, request);
			if (shaper is DefaultQueryShaper known)
			{
				known.CheckTable(source, request);
			}
			else
			{
				_ = shaper.QueryTable(source, request);
			}
		}

		/// <summary>
		/// Checks a table request that names its source as <c>Table</c> or <c>TableAsync</c> without a source would, page
		/// included, without reading anything.
		/// </summary>
		/// <remarks>As <see cref="Validate{T}(IQueryShaper, IQueryable{T}, TableRequest)"/>. The source is built from the bound context, but nothing is read from it.</remarks>
		/// <param name="shaper">The shaper, bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>.</param>
		/// <param name="request">The request.</param>
		/// <exception cref="QueryRequestException">The request is invalid, such as a missing or unknown source (path <c>source</c>).</exception>
		/// <exception cref="InvalidOperationException">The source is registered for another context type than the bound one, which is a server error.</exception>
		public static void Validate(this IQueryShaper shaper, TableRequest request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			QueryShaperPagingExtensions.ResolveTablePage(shaper, request);
			if (shaper is DefaultQueryShaper known)
			{
				known.CheckTable(request);
			}
			else
			{
				_ = shaper.QueryTable(request);
			}
		}
	}
}
