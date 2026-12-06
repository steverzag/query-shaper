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

		/// <summary>
		/// Checks a table request that names its data source as <c>TableAsync</c> without a source would, page included, for
		/// every kind of data source: row sets and blends too, which <see cref="Validate(IQueryShaper, TableRequest)"/> can't
		/// check.
		/// </summary>
		/// <remarks>
		/// No rows are read. A row set is resolved with the app's <c>AddRowSets</c> resolver for its columns only, and its rows
		/// aren't enumerated; a blend's sides are built, not read, and its top layer is checked against their columns. So a
		/// limit on rows (<see cref="QueryShaperOptions.MaxRowSetRows"/>, <see cref="QueryShaperOptions.MaxBlendSideRows"/>,
		/// <see cref="QueryShaperOptions.MaxBlendRows"/>) isn't checked: it depends on the data, not the request.
		/// </remarks>
		/// <param name="shaper">The shaper, bound with <see cref="IQueryShaper.WithContext{TContext}(TContext)"/>.</param>
		/// <param name="request">The request.</param>
		/// <param name="cancellationToken">Passed to the row set resolver.</param>
		/// <returns>A task that completes when the request is checked.</returns>
		/// <exception cref="QueryRequestException">The request is invalid, at the path it would get when it runs, such as <c>dataSource.blend[1].on[0]</c>.</exception>
		/// <exception cref="InvalidOperationException">The source or the row sets are registered for another context type than the bound one, or a row set breaks the rules of <see cref="RowSet"/>. Both are server errors.</exception>
		/// <example>
		/// <code>
		/// await shaper.WithContext(ctx).ValidateAsync(view.Table, ct);   // a 400 at "dataSource.blend[0].columns.Sales", …
		/// </code>
		/// </example>
		public static async Task ValidateAsync(this IQueryShaper shaper, TableRequest request, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(request);
			QueryShaperPagingExtensions.ResolveTablePage(shaper, request);
			if (shaper is DefaultQueryShaper known)
			{
				await known.CheckTableAsync(request, cancellationToken);
			}
			else
			{
				_ = await shaper.QueryTableAsync(request, cancellationToken: cancellationToken);
			}
		}
	}
}
