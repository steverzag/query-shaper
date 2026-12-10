using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// Narrows a selector policy to what an EF Core model maps, so a client can't name a CLR property the database has no
	/// column for, such as a domain-event list, a computed getter or a <c>[NotMapped]</c> property. Those parse, then
	/// fail in EF when the query runs; with this filter they're rejected up front, like a missing member.
	/// </summary>
	/// <remarks>
	/// On a type the model knows (an entity type, an owned type or a complex type), only mapped properties, navigations
	/// and complex properties are allowed. The members of a property with a value converter (<c>HasConversion</c>) are
	/// hidden, since EF can't translate them; the property itself stays allowed. Other types, such as
	/// <see cref="DateTime"/> or <see cref="string"/>, are left to the policy this one narrows: combine it with a
	/// provider preset for their members. Members the server declares, such as relations between named sources and
	/// <see cref="SelectorMembers"/>, aren't CLR properties and stay allowed; hide one with <c>Except</c> if needed.
	/// With several contexts, chain one call per model (<c>.MappedOnly(sales.Model).MappedOnly(events.Model)</c>): each
	/// narrows only the types its own model knows.
	/// </remarks>
	/// <example>
	/// <code>
	/// services.AddOptions&lt;QueryShaperOptions&gt;().Configure&lt;IServiceScopeFactory&gt;((o, scopes) =>
	/// {
	///     using var scope = scopes.CreateScope();
	///     var db = scope.ServiceProvider.GetRequiredService&lt;AppDb&gt;();
	///     o.SelectorPolicy = ProviderMemberFilters.For(db).MappedOnly(db.Model);
	/// });
	/// </code>
	/// </example>
	public static class MappedMemberFilters
	{
		/// <summary>Returns a filter that also hides every member <paramref name="model"/> doesn't map.</summary>
		/// <param name="policy">The filter to narrow, such as a provider preset.</param>
		/// <param name="model">The model, such as <c>db.Model</c>. It's read once, when the policy is created.</param>
		/// <returns>A new filter; <paramref name="policy"/> is unchanged.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policy"/> or <paramref name="model"/> is <see langword="null"/>.</exception>
		public static SelectorPolicy MappedOnly(this SelectorPolicy policy, IModel model)
		{
			ArgumentNullException.ThrowIfNull(policy);
			ArgumentNullException.ThrowIfNull(model);

			var mapped = new Dictionary<Type, HashSet<string>>();
			var converted = new HashSet<(Type, string)>();

			foreach (var entityType in model.GetEntityTypes())
			{
				if (entityType.IsPropertyBag)
					continue;

				var names = AddStructure(entityType, mapped, converted);
				foreach (var navigation in entityType.GetNavigations())
					names.Add(navigation.Name);
				foreach (var navigation in entityType.GetSkipNavigations())
					names.Add(navigation.Name);
			}

			return policy.Except(context =>
				(mapped.TryGetValue(context.Type, out var names) && !names.Contains(context.Property.Name) && IsClrProperty(context))
				|| (context.Source is { } source && context.SourceType is { } sourceType && converted.Contains((sourceType, source.Name))));
		}

		private static bool IsClrProperty(MemberContext context)
			=> context.Type.GetProperties(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance).Any(p => p.Name == context.Property.Name);

		/// <summary>Returns a filter that also hides every member the context's model doesn't map.</summary>
		/// <param name="policy">The filter to narrow, such as <c>ProviderMemberFilters.For(context)</c>.</param>
		/// <param name="context">The context whose <see cref="DbContext.Model"/> to read.</param>
		/// <returns>A new filter; <paramref name="policy"/> is unchanged.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="policy"/> or <paramref name="context"/> is <see langword="null"/>.</exception>
		public static SelectorPolicy MappedOnly(this SelectorPolicy policy, DbContext context)
		{
			ArgumentNullException.ThrowIfNull(context);
			return policy.MappedOnly(context.Model);
		}

		private static HashSet<string> AddStructure(ITypeBase type, Dictionary<Type, HashSet<string>> mapped, HashSet<(Type, string)> converted)
		{
			if (!mapped.TryGetValue(type.ClrType, out var names))
			{
				names = new HashSet<string>(StringComparer.Ordinal);
				mapped[type.ClrType] = names;
			}

			foreach (var property in type.GetProperties())
			{
				if (property.PropertyInfo is null)
					continue;

				names.Add(property.Name);
				if (property.GetValueConverter() is not null)
					converted.Add((type.ClrType, property.Name));
			}

			foreach (var complex in type.GetComplexProperties())
			{
				names.Add(complex.Name);
				AddStructure(complex.ComplexType, mapped, converted);
			}

			return names;
		}
	}
}
