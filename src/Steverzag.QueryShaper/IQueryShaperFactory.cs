using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// Creates an <see cref="IQueryShaper"/> that applies a <see cref="MemberFilter"/> of your choosing on top of
	/// <see cref="QueryShaperOptions.MemberFilter"/>, such as one per role or per tenant.
	/// </summary>
	/// <remarks>
	/// The created shaper uses the same options, maps, searches and default orders as the injected
	/// <see cref="IQueryShaper"/>. A member must pass both filters, so the filter you pass can only hide more: the
	/// global one keeps its provider preset and app-wide rules. The filter applies to the <c>field</c> of filters and
	/// orders, and to the lookups of a search configured from lookups, which skips the hidden ones; a search written as
	/// an expression and the maps are server configuration and aren't filtered. Creating a shaper is
	/// cheap, so create one per request. Registered as a singleton by <c>AddQueryShaper</c>.
	/// </remarks>
	/// <example>
	/// <code>
	/// app.MapPost("/products/query", (QueryRequest request, AppDb db, IQueryShaperFactory shapers, HttpContext http) =>
	/// {
	///     var shaper = shapers.Create(http.User.IsInRole("admin") ? MemberFilter.All : VendorFilter);
	///     var page = shaper.ApplyPaged&lt;Product, ProductDto&gt;(db.Products, request);
	///     return new { items = page, page.PageIndex, page.PageSize, page.TotalCount, page.TotalPages };
	/// });
	/// </code>
	/// </example>
	public interface IQueryShaperFactory
	{
		/// <summary>Creates a shaper whose member filter is <see cref="QueryShaperOptions.MemberFilter"/> narrowed by <paramref name="memberFilter"/>.</summary>
		/// <param name="memberFilter">The extra filter. <see cref="MemberFilter.All"/> adds nothing.</param>
		/// <returns>The shaper.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="memberFilter"/> is <see langword="null"/>.</exception>
		IQueryShaper Create(MemberFilter memberFilter);
	}
}
