using System.Collections.Concurrent;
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

		private readonly ConcurrentDictionary<SelectorPolicy, SelectorPolicy> _appPolicies = new(ReferenceEqualityComparer.Instance);

		private readonly HashSet<string> _inMemoryFunctions = new(StringComparer.Ordinal);

		private readonly Dictionary<string, SelectorFunction> _functions = new(StringComparer.Ordinal);

		public SelectorPolicy Functions { get; private set; } = SelectorPolicy.All;

		public void AddFunction(SelectorFunction function)
		{
			ArgumentNullException.ThrowIfNull(function);
			if (_inMemoryFunctions.Contains(function.Name) || InMemoryFunctions.IsOwn(function.Name))
			{
				throw new InvalidOperationException($"'{function.Name}' is an in-memory function. Rename yours.");
			}
			Functions = Functions.WithFunctions(function);
			_functions[function.Name] = function;
		}

		public void CheckOverrides(QueryPreset? preset, string what)
		{
			foreach (var function in preset?.OverriddenFunctions ?? [])
			{
				if (!_functions.TryGetValue(function.Name, out var added))
				{
					throw new InvalidOperationException($"{what} overrides the function '{function.Name}', which wasn't added. Add it with {nameof(QueryShaperConfigurationBuilder.AddFunction)}.");
				}
				if (!ReferenceEquals(added, function))
				{
					throw new InvalidOperationException($"{what} overrides a function '{function.Name}' that isn't the one added with {nameof(QueryShaperConfigurationBuilder.AddFunction)}. Keep the function in a static field, and use it in both.");
				}
			}
		}

		public void AddInMemoryFunctionName(string name)
		{
			if (_functions.ContainsKey(name))
			{
				throw new InvalidOperationException($"'{name}' is already a function added with AddFunction. Rename the in-memory one.");
			}
			_inMemoryFunctions.Add(name);
		}

		// What the app's own selectors are parsed under: the preset, with the app's functions and without its rules.
		public SelectorPolicy AppPolicy(QueryPreset? preset)
			=> preset?.Policy is not { IsAll: false } policy ? Functions
				: Functions.IsAll ? policy
				: _appPolicies.GetOrAdd(policy, p => p.And(Functions));

		public bool HasAsync { get; private set; }

		public NamedSource<TDb, T> Add<TDb, T>(Store store, string name, Func<TDb, IQueryable<T>> factory)
		{
			ArgumentNullException.ThrowIfNull(factory);
			var source = new NamedSource<TDb, T>(name, store, factory);
			Register(name, source);
			return source;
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
			source.Store.Sources.Add(source);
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

		private readonly Dictionary<string, Store> _stores = new(StringComparer.OrdinalIgnoreCase);

		public IEnumerable<Store> Stores => _stores.Values;

		public List<Store> StoresOf(Type type) => [.. _stores.Values.Where(store => store.Sources.Any(s => s.ElementType == type))];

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

		// The store whose database is the bound context itself, when there's exactly one.
		public Store? StoreOn(object context)
			=> _stores.Values.Where(s => s.DatabaseType.IsInstanceOfType(context) && s.Accepts(context) && ReferenceEquals(s.DatabaseOf(context), context)).Take(2).ToList() is [var only] ? only : null;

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

		public static bool SameQuery(IQueryProvider a, IQueryProvider b) => ReferenceEquals(a, b) || (a is EnumerableQuery && b is EnumerableQuery);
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

		public IQueryable<T> Query(object context) => factory((TDb)DatabaseOf(context)) ?? throw ReturnedNull();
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
