namespace Steverzag.QueryShaper.Configuration.Mapping
{
	/// <summary>
	/// Projects a query onto another type with the maps registered through <c>AddMap</c>. Inject the one
	/// <c>AddQueryShaper</c> registers.
	/// </summary>
	public interface IMapper
	{
		/// <summary>Projects a query with the map registered from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>.</summary>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <param name="source">The query.</param>
		/// <returns>The projected query, still translatable by the provider.</returns>
		/// <exception cref="InvalidOperationException">No map is registered for the pair.</exception>
		IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source);

		/// <summary>
		/// Describes the map registered from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>: each destination
		/// property it fills and the source selector that fills it.
		/// </summary>
		/// <remarks>
		/// A client filters and orders by source selectors, so this is how a server tells a UI which selector stands
		/// behind a column, without repeating the map. The description isn't member-filtered.
		/// </remarks>
		/// <typeparam name="TIn">The source type.</typeparam>
		/// <typeparam name="TOut">The destination type.</typeparam>
		/// <returns>The description.</returns>
		/// <exception cref="InvalidOperationException">No map is registered for the pair.</exception>
		/// <example>
		/// <code>
		/// app.MapGet("/grids/products/columns", (IMapper mapper) =>
		///     mapper.Describe&lt;Product, ProductRow&gt;().Members.Select(m => new { column = m.Name, field = m.Selector }));
		/// </code>
		/// </example>
		MapDescription Describe<TIn, TOut>();
	}
}
