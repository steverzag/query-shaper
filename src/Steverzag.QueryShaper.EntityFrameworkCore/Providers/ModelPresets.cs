using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	/// <summary>
	/// Narrows a <see cref="QueryPreset"/> to what an EF Core model maps and navigates (decision 110). A client can't name
	/// a CLR property the database has no column for, such as a domain-event list, a computed getter or a
	/// <c>[NotMapped]</c> property: those are rejected up front, like a missing member, instead of failing in EF when the
	/// query runs. And a join follows only what the model navigates.
	/// </summary>
	/// <remarks>
	/// <para>
	/// Members: on a type the model knows (an entity type, an owned type or a complex type), only mapped properties,
	/// navigations and complex properties are allowed. The members of a property with a value converter
	/// (<c>HasConversion</c>) are hidden, since EF can't translate them; the property itself stays allowed. Other types,
	/// such as <see cref="DateTime"/> or <see cref="string"/>, are left to the preset's policy. Members the server
	/// declares, such as relations between named sources and <see cref="SelectorMembers"/>, aren't CLR properties and stay
	/// allowed.
	/// </para>
	/// <para>
	/// Navigations (<see cref="QueryPreset.Navigations"/>): on a type the model knows, a navigation or skip navigation is
	/// joinable, and every other member isn't: a complex property, an owned reference (one value per row, read as
	/// <c>Contact.Email</c>) and an unmapped CLR property. An owned collection is a navigation. Relations the server
	/// declares stay joinable.
	/// </para>
	/// <para>
	/// Chained (<c>.MappedOnly(sales.Model).MappedOnly(events.Model)</c>), each model narrows only the types it knows.
	/// </para>
	/// </remarks>
	/// <example><code>services.AddQueryShaper&lt;AppConfig&gt;(o => o.QueryPreset = SqlitePresets.Default.MappedOnly&lt;AppDb&gt;());</code></example>
	public static class ModelPresets
	{
		/// <summary>
		/// Returns a preset that also hides every member <typeparamref name="TDbContext"/>'s model doesn't map, and follows
		/// its navigations in joins. The model is read once, from the app's services, when the shaper's options are first
		/// built.
		/// </summary>
		/// <typeparam name="TDbContext">The context, registered with <c>AddDbContext</c> or <c>AddDbContextFactory</c>.</typeparam>
		/// <param name="preset">The preset to narrow, such as <c>SqlitePresets.Default</c>.</param>
		/// <returns>A new preset; <paramref name="preset"/> is unchanged.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="preset"/> is <see langword="null"/>.</exception>
		public static QueryPreset MappedOnly<TDbContext>(this QueryPreset preset)
			where TDbContext : DbContext
		{
			ArgumentNullException.ThrowIfNull(preset);
			return preset.AtStartup((services, current) => current.MappedOnly(ModelOf<TDbContext>(services)));
		}

		/// <summary>
		/// Returns a preset that also hides every member <paramref name="model"/> doesn't map, and follows its navigations
		/// in joins. For a model already at hand, such as a compiled model.
		/// </summary>
		/// <param name="preset">The preset to narrow, such as <c>SqlitePresets.Default</c>.</param>
		/// <param name="model">The model. It's read once, when this is called.</param>
		/// <returns>A new preset; <paramref name="preset"/> is unchanged.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="preset"/> or <paramref name="model"/> is <see langword="null"/>.</exception>
		public static QueryPreset MappedOnly(this QueryPreset preset, IModel model)
		{
			ArgumentNullException.ThrowIfNull(preset);
			ArgumentNullException.ThrowIfNull(model);
			return preset with
			{
				Policy = Optional(Mapped(preset.Policy, model), model),
				Navigations = Navigations(model, preset.Navigations),
				DateTimeKindOf = preset.DateTimeKindOf?.Target is IDateTimeKinds kinds ? kinds.With(model).Of : preset.DateTimeKindOf,
				ComparableDateTime = preset.ComparableDateTime?.Target is IDateTimeKinds forms ? forms.With(model).Comparable : preset.ComparableDateTime,
			};
		}

		private static IModel ModelOf<TDbContext>(IServiceProvider services)
			where TDbContext : DbContext
		{
			if (services.GetService<IDbContextFactory<TDbContext>>() is { } factory)
			{
				using var created = factory.CreateDbContext();
				return created.Model;
			}
			using var scope = services.CreateScope();
			var context = scope.ServiceProvider.GetService<TDbContext>()
				?? throw new InvalidOperationException(
					$"MappedOnly<{typeof(TDbContext).Name}>() needs {typeof(TDbContext).Name} in the services: register it with AddDbContext or AddDbContextFactory.");
			return context.Model;
		}

		private static SelectorPolicy Optional(SelectorPolicy policy, IModel model)
		{
			var optional = new HashSet<(Type, string)>();
			foreach (var entityType in model.GetEntityTypes())
			{
				if (entityType.IsPropertyBag)
					continue;
				foreach (var navigation in entityType.GetNavigations())
				{
					if (navigation.IsCollection || navigation.PropertyInfo is null)
						continue;
					var required = navigation.IsOnDependent ? navigation.ForeignKey.IsRequired : navigation.ForeignKey.IsRequiredDependent;
					if (!required)
						optional.Add((entityType.ClrType, navigation.Name));
				}
			}
			return optional.Count == 0
				? policy
				: policy.MayBeNull((type, property) => optional.Contains((type, property.Name))
					|| (property.DeclaringType is { } declaring && declaring != type && optional.Contains((declaring, property.Name))));
		}

		private static SelectorPolicy Mapped(SelectorPolicy policy, IModel model)
		{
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

		private static HashSet<string> AddStructure(ITypeBase type, Dictionary<Type, HashSet<string>> mapped, HashSet<(Type, string)> converted)
		{
			var names = Known(type.ClrType, mapped);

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

		private static Func<Type, System.Reflection.PropertyInfo, bool?> Navigations(IModel model, Func<Type, System.Reflection.PropertyInfo, bool?>? previous)
		{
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

			return (type, property) => navigations.TryGetValue(type, out var names)
				? names.Contains(property.Name)
				: previous?.Invoke(type, property);
		}

		private static void AddComplexTypes(ITypeBase type, Dictionary<Type, HashSet<string>> navigations)
		{
			foreach (var complex in type.GetComplexProperties())
			{
				Known(complex.ComplexType.ClrType, navigations);
				AddComplexTypes(complex.ComplexType, navigations);
			}
		}

		private static HashSet<string> Known(Type type, Dictionary<Type, HashSet<string>> names)
		{
			if (!names.TryGetValue(type, out var known))
			{
				known = new HashSet<string>(StringComparer.Ordinal);
				names[type] = known;
			}
			return known;
		}
	}
}
