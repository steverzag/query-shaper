using System.Diagnostics.CodeAnalysis;
using Steverzag.PropertySelectors.Metadata;
using System.Linq.Expressions;

namespace Steverzag.QueryShaper.Configuration;

/// <summary>
/// The maps registered for each pair of types. <c>AddQueryShaper</c> registers one, filled from <c>AddMap</c>, as
/// <see cref="IMapper"/>.
/// </summary>
[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
public sealed class Mapper : IMapper
{
	private readonly Dictionary<(Type In, Type Out), (Expression Expression, MapDescription Description)> _maps = [];

	/// <summary>Registers a map, replacing any map for the same pair. The map is checked now.</summary>
	/// <typeparam name="TIn">The source type.</typeparam>
	/// <typeparam name="TOut">The destination type.</typeparam>
	/// <param name="configuration">The map.</param>
	/// <returns>This mapper, to chain more calls.</returns>
	/// <exception cref="InvalidOperationException">
	/// A value can't be converted to its destination property, or a value that can be null goes into a property that
	/// can't hold null.
	/// </exception>
	public Mapper Register<TIn, TOut>(MappingConfiguration<TIn, TOut> configuration)
	{
		_maps[(typeof(TIn), typeof(TOut))] = configuration.Build();
		return this;
	}

	/// <inheritdoc/>
	public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source)
	{
		var exp = (Expression<Func<TIn, TOut>>)Get<TIn, TOut>().Expression;
		return source.Select(exp);
	}

	/// <inheritdoc/>
	public MapDescription Describe<TIn, TOut>() => Get<TIn, TOut>().Description;

	private (Expression Expression, MapDescription Description) Get<TIn, TOut>()
	{
		if (!_maps.TryGetValue((typeof(TIn), typeof(TOut)), out var map))
			throw new InvalidOperationException(
				$"No mapping registered for '{TypeDisplay.Name(typeof(TIn))}' -> '{TypeDisplay.Name(typeof(TOut))}'.");

		return map;
	}
}
