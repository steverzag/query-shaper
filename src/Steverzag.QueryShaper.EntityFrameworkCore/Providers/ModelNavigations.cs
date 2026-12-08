using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// Sets <see cref="QueryShaperOptions.Navigations"/> from an EF Core model, so a join follows only what the model
	/// navigates, and descriptions mark exactly those fields <see cref="FieldDescription.Joinable"/>.
	/// </summary>
	/// <remarks>
	/// On a type the model knows (an entity type or a complex type), a navigation or skip navigation is joinable, and
	/// every other member isn't: a complex property, an owned reference (one value per row, read as <c>Contact.Email</c>)
	/// and an unmapped CLR property. An owned collection is a navigation. Types the model doesn't know are left to the
	/// rule set before, then to the member's shape. Relations the server declares stay joinable. With several contexts,
	/// chain one call per model (<c>o.NavigationsOf(sales.Model).NavigationsOf(events.Model)</c>).
	/// </remarks>
	/// <example>
	/// <code>
	/// services.AddOptions&lt;QueryShaperOptions&gt;().Configure&lt;IServiceScopeFactory&gt;((o, scopes) =>
	/// {
	///     using var scope = scopes.CreateScope();
	///     var db = scope.ServiceProvider.GetRequiredService&lt;AppDb&gt;();
	///     o.NavigationsOf(db.Model);
	/// });
	/// </code>
	/// </example>
	public static class ModelNavigations
	{
		/// <summary>Sets <see cref="QueryShaperOptions.Navigations"/> to <paramref name="model"/>'s navigations, keeping the rule already set for other types.</summary>
		/// <param name="options">The options to set.</param>
		/// <param name="model">The model, such as <c>db.Model</c>. It's read once, when this is called.</param>
		/// <returns><paramref name="options"/>, to chain another model.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="model"/> is <see langword="null"/>.</exception>
		public static QueryShaperOptions NavigationsOf(this QueryShaperOptions options, IModel model)
		{
			ArgumentNullException.ThrowIfNull(options);
			ArgumentNullException.ThrowIfNull(model);

			var navigations = new Dictionary<Type, HashSet<string>>();
			foreach (var entityType in model.GetEntityTypes())
			{
				if (entityType.IsPropertyBag)
					continue;

				var names = Known(entityType.ClrType, navigations);
				foreach (var navigation in entityType.GetNavigations())
				{
					if (navigation.IsCollection || !navigation.ForeignKey.IsOwnership || navigation.IsOnDependent)
						names.Add(navigation.Name);
				}
				foreach (var navigation in entityType.GetSkipNavigations())
					names.Add(navigation.Name);
				AddComplexTypes(entityType, navigations);
			}

			var previous = options.Navigations;
			options.Navigations = (type, property) => navigations.TryGetValue(type, out var names)
				? names.Contains(property.Name)
				: previous?.Invoke(type, property);
			return options;
		}

		/// <summary>Sets <see cref="QueryShaperOptions.Navigations"/> to the context's model's navigations, keeping the rule already set for other types.</summary>
		/// <param name="options">The options to set.</param>
		/// <param name="context">The context whose <see cref="DbContext.Model"/> to read.</param>
		/// <returns><paramref name="options"/>, to chain another model.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="options"/> or <paramref name="context"/> is <see langword="null"/>.</exception>
		public static QueryShaperOptions NavigationsOf(this QueryShaperOptions options, DbContext context)
		{
			ArgumentNullException.ThrowIfNull(context);
			return options.NavigationsOf(context.Model);
		}

		private static HashSet<string> Known(Type type, Dictionary<Type, HashSet<string>> navigations)
		{
			if (!navigations.TryGetValue(type, out var names))
			{
				names = new HashSet<string>(StringComparer.Ordinal);
				navigations[type] = names;
			}
			return names;
		}

		private static void AddComplexTypes(ITypeBase type, Dictionary<Type, HashSet<string>> navigations)
		{
			foreach (var complex in type.GetComplexProperties())
			{
				Known(complex.ComplexType.ClrType, navigations);
				AddComplexTypes(complex.ComplexType, navigations);
			}
		}
	}
}
