using System.Collections.Concurrent;
using System.Diagnostics.CodeAnalysis;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using System.Linq.Expressions;
using Microsoft.Extensions.Options;

namespace Steverzag.QueryShaper.Configuration;

/// <summary>
/// The maps registered for each pair of types. <c>AddQueryShaper</c> registers one, filled from <c>AddMap</c>, as
/// <see cref="IMapper"/>.
/// </summary>
/// <remarks>
/// The one <c>AddQueryShaper</c> registers builds each map under a preset, so a map's selectors get the database's
/// versions of the built-ins, as a client's selectors do: the preset of the store whose sources have the map's source
/// type, when exactly one store has, or else the app-wide <see cref="QueryShaperOptions.QueryPreset"/>.
/// </remarks>
[RequiresUnreferencedCode(TrimmingMessages.Unreferenced), RequiresDynamicCode(TrimmingMessages.Dynamic)]
public sealed class Mapper : IMapper
{
	private readonly Dictionary<(Type In, Type Out), RegisteredMap> _maps = [];
	private IOptions<QueryShaperOptions>? _options;
	private SourceCatalog? _sources;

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
		ArgumentNullException.ThrowIfNull(configuration);
		_maps[(typeof(TIn), typeof(TOut))] = new RegisteredMap<TIn, TOut>(configuration);
		return this;
	}

	/// <inheritdoc/>
	public IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source) => Map<TIn, TOut>(source, AppPolicy(typeof(TIn)));

	/// <inheritdoc/>
	public MapDescription Describe<TIn, TOut>() => Describe<TIn, TOut>(AppPolicy(typeof(TIn)));

	internal void UseOptions(IOptions<QueryShaperOptions> options, SourceCatalog sources)
	{
		_options = options;
		_sources = sources;
	}

	internal IEnumerable<RegisteredMap> All => _maps.Values;

	internal IQueryable<TOut> Map<TIn, TOut>(IQueryable<TIn> source, SelectorPolicy policy)
	{
		ArgumentNullException.ThrowIfNull(source);
		return source.Select((Expression<Func<TIn, TOut>>)Get<TIn, TOut>().Under(policy).Expression);
	}

	internal MapDescription Describe<TIn, TOut>(SelectorPolicy policy) => Get<TIn, TOut>().Under(policy).Description;

	private SelectorPolicy AppPolicy(Type type)
		=> _sources is null ? _options?.Value.QueryPreset?.Policy ?? SelectorPolicy.All : _sources.AppPolicy(_sources.PresetOf(type, _options?.Value.QueryPreset));

	private RegisteredMap Get<TIn, TOut>()
	{
		if (!_maps.TryGetValue((typeof(TIn), typeof(TOut)), out var map))
			throw new InvalidOperationException(
				$"No mapping registered for '{TypeDisplay.Name(typeof(TIn))}' -> '{TypeDisplay.Name(typeof(TOut))}'.");

		return map;
	}

	internal abstract class RegisteredMap
	{
		private readonly ConcurrentDictionary<SelectorPolicy, (Expression Expression, MapDescription Description)> _built = new(ReferenceEqualityComparer.Instance);

		public abstract Type In { get; }

		public abstract Type Out { get; }

		public (Expression Expression, MapDescription Description) Under(SelectorPolicy policy) => _built.GetOrAdd(policy, Build);

		protected abstract (Expression Expression, MapDescription Description) Build(SelectorPolicy policy);
	}

	private sealed class RegisteredMap<TIn, TOut> : RegisteredMap
	{
		private readonly MappingConfiguration<TIn, TOut> _configuration;

		public RegisteredMap(MappingConfiguration<TIn, TOut> configuration)
		{
			_configuration = configuration;
			Under(SelectorPolicy.All);
		}

		public override Type In => typeof(TIn);

		public override Type Out => typeof(TOut);

		protected override (Expression Expression, MapDescription Description) Build(SelectorPolicy policy) => _configuration.Build(policy);
	}
}
