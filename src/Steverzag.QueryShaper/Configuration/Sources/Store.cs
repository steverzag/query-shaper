using System.Diagnostics.CodeAnalysis;
using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper.Configuration
{
	internal abstract class Store(string name, QueryPreset preset)
	{
		public string Name { get; } = name;

		public QueryPreset Preset { get; private set; } = preset;

		public abstract Type ContextType { get; }

		public abstract Type DatabaseType { get; }

		public abstract bool Accepts([NotNullWhen(true)] object? context);

		public abstract object DatabaseOf(object context);

		public void Start(IServiceProvider services)
		{
			if (!Preset.IsStarted)
				Preset = Preset.Start(services);
		}

		public List<NamedSource> Sources { get; } = [];

		private readonly List<Relation> _relations = [];

		public void AddRelation<TFrom, TTo, TFromKey, TToKey>(RelationKind kind, string name, NamedSource? source, Func<object, IQueryable<TTo>> target, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
		{
			ArgumentNullException.ThrowIfNull(name);
			ArgumentNullException.ThrowIfNull(fromKey);
			ArgumentNullException.ThrowIfNull(toKey);

			var on = $"The relation '{name}' on {TypeDisplay.Name(typeof(TFrom))}";
			if (source is not null && source.Store != this)
			{
				throw new ArgumentException($"{on} is in the store '{Name}' and targets the source '{source.Name}' of the store '{source.Store.Name}'. One query reads one store, so target a source of '{Name}'.", nameof(source));
			}

			var fromUnderlying = Nullable.GetUnderlyingType(typeof(TFromKey)) ?? typeof(TFromKey);
			var toUnderlying = Nullable.GetUnderlyingType(typeof(TToKey)) ?? typeof(TToKey);
			if (fromUnderlying != toUnderlying)
			{
				throw new ArgumentException($"{on} has keys of different types: {TypeDisplay.Name(typeof(TFromKey))} and {TypeDisplay.Name(typeof(TToKey))}.", nameof(toKey));
			}

			SelectorMembers.Empty.Add(name, (Expression<Func<TFrom, int>>)(_ => 0));

			if (_relations.FirstOrDefault(r => r.FromType == typeof(TFrom) && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing)
			{
				throw new InvalidOperationException($"A relation named '{existing.Name}' is already declared on {TypeDisplay.Name(typeof(TFrom))}; names are compared ignoring case.");
			}

			_relations.Add(new Relation<TFrom, TTo, TFromKey, TToKey>(name, kind, source?.Name, target, fromKey, toKey));
		}

		public bool HasRelations => _relations.Count > 0;

		public RelationKind? KindOf(Type type, string name) => FindRelation(type, name, StringComparison.Ordinal)?.Kind;

		public Relation? FindRelation(Type type, string name, StringComparison comparison)
		{
			Relation? found = null;
			foreach (var relation in _relations)
			{
				if (string.Equals(relation.Name, name, comparison) && relation.FromType.IsAssignableFrom(type) && (found is null || found.FromType.IsAssignableFrom(relation.FromType)))
					found = relation;
			}
			return found;
		}

		public SelectorMembers Members(object context, int maxDepth, IReadOnlyDictionary<NamedSource, IQueryable>? resolved)
		{
			var members = SelectorMembers.Empty.WithMaxDepth(maxDepth);
			if (!Accepts(context))
				return members;
			Dictionary<NamedSource, IQueryProvider?> providers = [];
			foreach (var relation in _relations)
			{
				members = CrossingFrom(relation, context, providers, resolved) is { } from
					? relation.AddUnavailableTo(members, relation.CrossingReason(from.Name))
					: relation.AddTo(members, context);
			}
			return members;
		}

		// A store's selector can return the whole context, so two of its sources can still read different databases.
		private NamedSource? CrossingFrom(Relation relation, object context, Dictionary<NamedSource, IQueryProvider?> providers, IReadOnlyDictionary<NamedSource, IQueryable>? resolved)
		{
			IQueryProvider? target = null;
			NamedSource? crossing = null;
			foreach (var source in Sources)
			{
				if (!relation.FromType.IsAssignableFrom(source.ElementType) || ProviderOf(source, context, providers, resolved) is not { } provider)
					continue;
				target ??= relation.Target(context).Provider;
				if (SourceCatalog.SameQuery(provider, target))
					return null;
				crossing ??= source;
			}
			return crossing;
		}

		private static IQueryProvider? ProviderOf(NamedSource source, object context, Dictionary<NamedSource, IQueryProvider?> providers, IReadOnlyDictionary<NamedSource, IQueryable>? resolved)
		{
			if (!providers.TryGetValue(source, out var provider))
			{
				providers[source] = provider = resolved?.GetValueOrDefault(source)?.Provider
					?? (source.IsAsync ? null : source.Create(context).Provider);
			}
			return provider;
		}
	}

	internal sealed class Store<TContext, TDb>(string name, Func<TContext, TDb> database, QueryPreset preset) : Store(name, preset)
		where TDb : class
	{
		public override Type ContextType => typeof(TContext);

		public override Type DatabaseType => typeof(TDb);

		public override bool Accepts([NotNullWhen(true)] object? context) => context is TContext;

		public override object DatabaseOf(object context)
			=> database((TContext)context) ?? throw new InvalidOperationException($"The store '{Name}' got null from the function that reads its database from the bound context.");
	}
}
