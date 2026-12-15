using System.Diagnostics;
using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper.Configuration
{
	internal sealed class SourceCatalog
	{
		private readonly Dictionary<string, NamedSource> _sources = new(StringComparer.OrdinalIgnoreCase);
		private readonly List<NamedSource> _ordered = [];

		public IReadOnlyList<NamedSource> All => _ordered;

		public bool HasAsync { get; private set; }

		public void Add<TDb, T>(Store store, string name, Func<TDb, IQueryable<T>> factory)
		{
			ArgumentNullException.ThrowIfNull(factory);
			Register(name, new NamedSource<TDb, T>(name, store, factory));
		}

		public void Add<TDb, T>(Store store, string name, Func<TDb, CancellationToken, ValueTask<IQueryable<T>>> factory)
		{
			ArgumentNullException.ThrowIfNull(factory);
			Register(name, new AsyncNamedSource<TDb, T>(name, store, factory));
			HasAsync = true;
		}

		private void Register(string name, NamedSource source)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(name);
			if (name.Trim() != name)
			{
				throw new ArgumentException($"A source name can't start or end with white space: '{name}'.", nameof(name));
			}

			if (!_sources.TryAdd(name, source))
			{
				throw new InvalidOperationException($"A source named '{_sources[name].Name}' is already registered; names are compared ignoring case.");
			}
			_ordered.Add(source);
		}

		public NamedSource? Find(string name) => _sources.GetValueOrDefault(name);

		public RowSetResolver? RowSets { get; private set; }

		public void AddRowSets<TContext>(Func<TContext, string, CancellationToken, ValueTask<RowSet?>> resolver)
		{
			ArgumentNullException.ThrowIfNull(resolver);
			if (RowSets is not null)
			{
				throw new InvalidOperationException("A row set resolver is already registered. Register one, and route the keys in it.");
			}
			RowSets = new RowSetResolver<TContext>(resolver);
		}

		private readonly List<Relation> _relations = [];

		public IReadOnlyList<Relation> Relations => _relations;

		public void AddRelation<TFrom, TTo, TFromKey, TToKey>(RelationKind kind, string name, string to, Expression<Func<TFrom, TFromKey>> fromKey, Expression<Func<TTo, TToKey>> toKey)
		{
			ArgumentNullException.ThrowIfNull(name);
			ArgumentException.ThrowIfNullOrWhiteSpace(to);
			ArgumentNullException.ThrowIfNull(fromKey);
			ArgumentNullException.ThrowIfNull(toKey);

			var fromUnderlying = Nullable.GetUnderlyingType(typeof(TFromKey)) ?? typeof(TFromKey);
			var toUnderlying = Nullable.GetUnderlyingType(typeof(TToKey)) ?? typeof(TToKey);
			if (fromUnderlying != toUnderlying)
			{
				throw new ArgumentException(
					$"The relation '{name}' on {TypeDisplay.Name(typeof(TFrom))} has keys of different types: {TypeDisplay.Name(typeof(TFromKey))} and {TypeDisplay.Name(typeof(TToKey))}.", nameof(toKey));
			}

			SelectorMembers.Empty.Add(name, (Expression<Func<TFrom, int>>)(_ => 0));

			if (_relations.FirstOrDefault(r => r.FromType == typeof(TFrom) && string.Equals(r.Name, name, StringComparison.OrdinalIgnoreCase)) is { } existing)
			{
				throw new InvalidOperationException($"A relation named '{existing.Name}' is already declared on {TypeDisplay.Name(typeof(TFrom))}; names are compared ignoring case.");
			}

			_relations.Add(new Relation<TFrom, TTo, TFromKey, TToKey>(name, kind, to, fromKey, toKey));
		}

		public void CheckRelations()
		{
			foreach (var relation in _relations)
			{
				var target = Find(relation.Target) ?? throw new InvalidOperationException(
					$"The relation '{relation.Name}' on {TypeDisplay.Name(relation.FromType)} targets the source '{relation.Target}', which isn't registered.");
				if (target.ElementType != relation.ToType)
				{
					throw new InvalidOperationException(
						$"The relation '{relation.Name}' on {TypeDisplay.Name(relation.FromType)} targets the source '{target.Name}', whose rows are {TypeDisplay.Name(target.ElementType)}, not {TypeDisplay.Name(relation.ToType)}.");
				}
				if (target.IsAsync)
				{
					throw new InvalidOperationException(
						$"The relation '{relation.Name}' on {TypeDisplay.Name(relation.FromType)} targets the source '{target.Name}', whose factory is asynchronous. "
						+ "A relation reads its target inside the query, so the target needs a synchronous factory.");
				}
			}
		}

		public SelectorMembers Members(object context, int maxDepth, IReadOnlyDictionary<NamedSource, IQueryable>? resolved, Store? store)
		{
			var members = SelectorMembers.Empty.WithMaxDepth(maxDepth);
			Dictionary<NamedSource, IQueryProvider?>? providers = null;
			foreach (var relation in _relations)
			{
				var target = Find(relation.Target)!;
				if (!target.Accepts(context))
					continue;
				if (store is not null && target.Store != store)
				{
					members = relation.AddUnavailableTo(members, OtherStoreReason(relation.Name, target, store));
					continue;
				}
				providers ??= [];
				members = CrossingFrom(relation, target, context, providers, resolved) is { } from
					? relation.AddUnavailableTo(members, CrossingReason(relation.Name, target.Name, from.Name))
					: relation.AddTo(members, () => target.Create(context));
			}
			return members;
		}

		public static string OtherStoreReason(string relation, NamedSource target, Store store)
			=> $"'{relation}' reads the source '{target.Name}' in the store '{target.Store.Name}', and a query reads one store ('{store.Name}'). Read them side by side in a blend.";

		private readonly Dictionary<string, Store> _stores = new(StringComparer.OrdinalIgnoreCase);

		public IEnumerable<Store> Stores => _stores.Values;

		public List<Store> StoresOf(Type type) => [.. _stores.Values.Where(store => _ordered.Any(s => s.Store == store && s.ElementType == type))];

		public QueryPreset? PresetOf(Type type, QueryPreset? appPreset) => StoresOf(type) is [var only] ? only.Preset : appPreset;

		public Store StoreOf(string name) => _stores.GetValueOrDefault(name)
			?? throw new InvalidOperationException($"There's no store named '{name}'.{StoreNames()}");

		public Store StoreOf(Type database)
		{
			var stores = _stores.Values.Where(s => s.DatabaseType == database).ToList();
			return stores switch
			{
				[var only] => only,
				[] => throw new InvalidOperationException($"There's no store on {TypeDisplay.Name(database)}.{StoreNames()}"),
				_ => throw new InvalidOperationException(
					$"{stores.Count} stores are on {TypeDisplay.Name(database)} ({string.Join(", ", stores.Select(s => $"'{s.Name}'"))}): pick one by its name."),
			};
		}

		private string StoreNames() => _stores.Count == 0 ? " No store is registered." : $" The stores are {string.Join(", ", _stores.Values.Select(s => $"'{s.Name}'"))}.";

		public Store AddStore<TContext, TDb>(string name, Func<TContext, TDb> database, QueryPreset preset)
			where TDb : class
		{
			ArgumentNullException.ThrowIfNull(database);
			ArgumentNullException.ThrowIfNull(preset);
			ArgumentException.ThrowIfNullOrWhiteSpace(name);
			if (name.Trim() != name)
			{
				throw new ArgumentException($"A store name can't start or end with white space: '{name}'.", nameof(name));
			}
			var store = new Store<TContext, TDb>(name, database, preset);
			if (!_stores.TryAdd(name, store))
			{
				throw new InvalidOperationException($"A store named '{_stores[name].Name}' is already registered; names are compared ignoring case. "
					+ "Register its sources in one Store call, or name each store.");
			}
			return store;
		}

		public static string CrossingReason(string relation, string target, string from)
			=> $"'{relation}' reads the source '{target}' from another context than '{from}', and one query reads one context. "
				+ "Read them side by side in a blend.";

		public static bool SameQuery(IQueryProvider a, IQueryProvider b) => ReferenceEquals(a, b) || (a is EnumerableQuery && b is EnumerableQuery);

		private NamedSource? CrossingFrom(Relation relation, NamedSource target, object context, Dictionary<NamedSource, IQueryProvider?> providers, IReadOnlyDictionary<NamedSource, IQueryable>? resolved)
		{
			var targetProvider = ProviderOf(target, context, providers, resolved)!;
			NamedSource? crossing = null;
			foreach (var source in _ordered)
			{
				if (!source.Accepts(context) || !relation.FromType.IsAssignableFrom(source.ElementType))
					continue;
				if (ProviderOf(source, context, providers, resolved) is not { } provider)
					continue;
				if (SameQuery(provider, targetProvider))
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
	}

	internal interface ISourceUser<out TResult>
	{
		TResult Use<T>(IQueryable<T> source);
	}

	internal interface ISourceTypeUser<out TResult>
	{
		TResult Use<T>();
	}

	internal abstract class NamedSource(string name, Store store)
	{
		public string Name { get; } = name;

		public Store Store { get; } = store;

		public abstract Type ElementType { get; }

		public abstract TResult Use<TResult>(object context, ISourceUser<TResult> user);

		public abstract TResult Use<TResult>(ISourceTypeUser<TResult> user);

		public bool Accepts(object context) => Store.Accepts(context);

		public abstract IQueryable Create(object context);

		public virtual bool IsAsync => false;

		public virtual ValueTask<IQueryable> CreateAsync(object context, CancellationToken cancellationToken) => new(Create(context));

		public abstract TResult UseResolved<TResult>(IQueryable query, ISourceUser<TResult> user);

		protected object DatabaseOf(object context) => Accepts(context) ? Store.DatabaseOf(context) : throw WrongContext(context);

		private InvalidOperationException WrongContext(object context) => new(
			$"The source '{Name}' is registered for {TypeDisplay.Name(Store.ContextType)}, but the shaper is bound to "
			+ $"{TypeDisplay.Name(context.GetType())}. Bind it with WithContext to the type the source was registered for.");

		protected InvalidOperationException ReturnedNull() => new($"The factory of the source '{Name}' returned null.");
	}

	internal sealed class NamedSource<TDb, T>(string name, Store store, Func<TDb, IQueryable<T>> factory) : NamedSource(name, store)
	{
		public override Type ElementType => typeof(T);

		public override TResult Use<TResult>(object context, ISourceUser<TResult> user) => user.Use(Query(context));

		public override TResult Use<TResult>(ISourceTypeUser<TResult> user) => user.Use<T>();

		public override TResult UseResolved<TResult>(IQueryable query, ISourceUser<TResult> user) => user.Use((IQueryable<T>)query);

		public override IQueryable Create(object context) => Query(context);

		private IQueryable<T> Query(object context) => factory((TDb)DatabaseOf(context)) ?? throw ReturnedNull();
	}

	internal sealed class AsyncNamedSource<TDb, T>(string name, Store store, Func<TDb, CancellationToken, ValueTask<IQueryable<T>>> factory) : NamedSource(name, store)
	{
		public override Type ElementType => typeof(T);

		public override bool IsAsync => true;

		public override TResult Use<TResult>(object context, ISourceUser<TResult> user) => throw NotResolved();

		public override TResult Use<TResult>(ISourceTypeUser<TResult> user) => user.Use<T>();

		public override TResult UseResolved<TResult>(IQueryable query, ISourceUser<TResult> user) => user.Use((IQueryable<T>)query);

		public override IQueryable Create(object context) => throw NotResolved();

		public override async ValueTask<IQueryable> CreateAsync(object context, CancellationToken cancellationToken)
			=> await factory((TDb)DatabaseOf(context), cancellationToken).ConfigureAwait(false) ?? throw ReturnedNull();

		private UnreachableException NotResolved() => new($"The source '{Name}' has an asynchronous factory and wasn't awaited before it was read.");
	}

	internal abstract class RowSetResolver
	{
		public abstract ValueTask<RowSet?> Resolve(object context, string key, CancellationToken cancellationToken);
	}

	internal sealed class RowSetResolver<TContext>(Func<TContext, string, CancellationToken, ValueTask<RowSet?>> resolver) : RowSetResolver
	{
		public override ValueTask<RowSet?> Resolve(object context, string key, CancellationToken cancellationToken)
		{
			if (context is not TContext typed)
			{
				throw new InvalidOperationException(
					$"The row sets are registered for {TypeDisplay.Name(typeof(TContext))}, but the shaper is bound to "
					+ $"{TypeDisplay.Name(context.GetType())}. Bind it with WithContext to the type the row sets were registered for.");
			}
			return resolver(typed, key, cancellationToken);
		}
	}
}
