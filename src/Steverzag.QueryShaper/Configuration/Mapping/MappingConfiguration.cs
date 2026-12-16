using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper.Configuration;

/// <summary>
/// A map from <typeparamref name="TIn"/> to <typeparamref name="TOut"/>. Each public property of the destination is
/// filled from its <c>ForMember</c> selector, or else from the source property with the same name
/// (case-sensitive), or else left at its default.
/// </summary>
/// <typeparam name="TIn">The source type.</typeparam>
/// <typeparam name="TOut">The destination type.</typeparam>
public sealed class MappingConfiguration<TIn, TOut>
{
	private readonly SelectorPolicy _functions;

	/// <summary>Creates an empty map.</summary>
	public MappingConfiguration() : this(SelectorPolicy.All) { }

	internal MappingConfiguration(SelectorPolicy functions) => _functions = functions;

	internal Dictionary<string, PropertySelector> Mappings { get; } = new(StringComparer.Ordinal);

	/// <summary>Fills a destination property from a selector on the source.</summary>
	/// <typeparam name="TProp">The destination property's type.</typeparam>
	/// <param name="destinationMember">The destination property, read directly: <c>d => d.PhoneCount</c>, not <c>d => d.Inner.X</c>.</param>
	/// <param name="selector">The selector on the source, such as <c>"Phones|Count()"</c>. Its value is converted to the property's type.</param>
	/// <returns>This map, to chain more calls.</returns>
	/// <exception cref="ArgumentException"><paramref name="destinationMember"/> isn't a property of the destination read directly.</exception>
	public MappingConfiguration<TIn, TOut> ForMember<TProp>(
		Expression<Func<TOut, TProp>> destinationMember,
		PropertySelector<TIn> selector)
	{
		// Only a property directly on the destination (d => d.X) can be bound. d => d.Inner.X or d => d.X.Length
		// are member accesses too, but would never be applied, so they are rejected here.
		if (destinationMember.Body is not MemberExpression memberExpr
			|| memberExpr.Member is not PropertyInfo prop
			|| memberExpr.Expression is not ParameterExpression)
			throw new ArgumentException("Destination must be a simple property access.", nameof(destinationMember));

		Mappings[prop.Name] = selector;
		return this;
	}

	/// <summary>
	/// Fills a destination property from a selector on the source, which can call the functions added with
	/// <see cref="QueryShaperConfigurationBuilder.AddFunction"/>.
	/// </summary>
	/// <typeparam name="TProp">The destination property's type.</typeparam>
	/// <param name="destinationMember">The destination property, read directly: <c>d => d.PhoneCount</c>, not <c>d => d.Inner.X</c>.</param>
	/// <param name="selector">The selector's text, such as <c>"Phones|Count()"</c>. Its value is converted to the property's type.</param>
	/// <returns>This map, to chain more calls.</returns>
	/// <exception cref="ArgumentException"><paramref name="destinationMember"/> isn't a property of the destination read directly.</exception>
	/// <exception cref="SelectorParseException">The selector isn't valid for <typeparamref name="TIn"/>.</exception>
	public MappingConfiguration<TIn, TOut> ForMember<TProp>(Expression<Func<TOut, TProp>> destinationMember, string selector)
		=> ForMember(destinationMember, _functions.IsAll ? (PropertySelector<TIn>)selector : _functions.Parse<TIn>(selector));

	internal (Expression<Func<TIn, TOut>> Expression, MapDescription Description) Build(SelectorPolicy policy)
	{
		var param = Expression.Parameter(typeof(TIn), "src");
		var bindings = new List<MemberBinding>(Mappings.Count);
		var members = new List<MappedMember>(Mappings.Count);

		foreach (var prop in typeof(TOut).GetProperties(BindingFlags.Public | BindingFlags.Instance))
		{
			if (!Mappings.TryGetValue(prop.Name, out var selector) && typeof(TIn).GetProperty(prop.Name) is null)
				continue;

			var source = selector is null ? $"'{TypeDisplay.Name(typeof(TIn))}.{prop.Name}'" : $"its ForMember selector '{selector}'";
			Expression valueExpr;
			try
			{
				valueExpr = policy.IsAll
					? SelectorExpressions.CreateMemberAccess(param, selector ?? prop.Name)
					: SelectorExpressions.CreateMemberAccess(param, policy.Parse<TIn>(selector?.ToString() ?? prop.Name));
			}
			catch (SelectorParseException ex)
			{
				throw new InvalidOperationException(
					$"Can't map '{TypeDisplay.Name(typeof(TOut))}.{prop.Name}' in the map {TypeDisplay.Name(typeof(TIn))} -> {TypeDisplay.Name(typeof(TOut))} " +
					$"from {source} under the preset: {PresetMessages.Of(ex)}", ex);
			}

			if (Nullable.GetUnderlyingType(valueExpr.Type) is { } underlying
				&& prop.PropertyType.IsValueType
				&& Nullable.GetUnderlyingType(prop.PropertyType) is null)
			{
				throw new InvalidOperationException(
					$"Can't map '{TypeDisplay.Name(typeof(TOut))}.{prop.Name}' ({TypeDisplay.Name(prop.PropertyType)}) from {source} ({TypeDisplay.Name(underlying)}?): " +
					$"the source can be null and the destination can't. Make the destination nullable ({TypeDisplay.Name(prop.PropertyType)}?).");
			}

			Expression assignExpr;
			try
			{
				assignExpr = valueExpr.Type != prop.PropertyType
					? Expression.Convert(valueExpr, prop.PropertyType)
					: valueExpr;
			}
			catch (InvalidOperationException ex)
			{
				throw new InvalidOperationException(
					$"Can't map '{TypeDisplay.Name(typeof(TOut))}.{prop.Name}' ({TypeDisplay.Name(prop.PropertyType)}) in the map " +
					$"{TypeDisplay.Name(typeof(TIn))} -> {TypeDisplay.Name(typeof(TOut))} from {source} ({TypeDisplay.Name(valueExpr.Type)}): " +
					"there is no conversion between the two types.", ex);
			}

			bindings.Add(Expression.Bind(prop, assignExpr));
			members.Add(selector is null
				? new MappedMember(prop, prop.Name, valueExpr.Type, MemberSource.SameName)
				: new MappedMember(prop, selector.ToString(), valueExpr.Type, MemberSource.ForMember));
		}

		var body = Expression.MemberInit(Expression.New(typeof(TOut)), bindings);
		var lambda = Expression.Lambda<Func<TIn, TOut>>(body, param);
		return (lambda, new MapDescription(typeof(TIn), typeof(TOut), members.AsReadOnly()));
	}
}
