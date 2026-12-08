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

		public void Add<TContext, T>(string name, Func<TContext, IQueryable<T>> factory)
		{
			ArgumentException.ThrowIfNullOrWhiteSpace(name);
			ArgumentNullException.ThrowIfNull(factory);
			if (name.Trim() != name)
			{
				throw new ArgumentException($"A source name can't start or end with white space: '{name}'.", nameof(name));
			}

			var source = new NamedSource<TContext, T>(name, factory);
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
			}
		}

		public SelectorMembers Members(object context, int maxDepth)
		{
			var members = SelectorMembers.Empty.WithMaxDepth(maxDepth);
			Dictionary<NamedSource, IQueryProvider>? providers = null;
			foreach (var relation in _relations)
			{
				var target = Find(relation.Target)!;
				if (!target.Accepts(context))
					continue;
				providers ??= [];
				members = CrossingFrom(relation, target, context, providers) is { } from
					? relation.AddUnavailableTo(members, CrossingReason(relation.Name, target.Name, from.Name))
					: relation.AddTo(members, () => target.Create(context));
			}
			return members;
		}

		public static string CrossingReason(string relation, string target, string from)
			=> $"'{relation}' reads the source '{target}' from another context than '{from}', and one query reads one context. "
				+ "Read them side by side in a blend.";

		public static bool SameQuery(IQueryProvider a, IQueryProvider b) => ReferenceEquals(a, b) || (a is EnumerableQuery && b is EnumerableQuery);

		private NamedSource? CrossingFrom(Relation relation, NamedSource target, object context, Dictionary<NamedSource, IQueryProvider> providers)
		{
			var targetProvider = ProviderOf(target, context, providers);
			NamedSource? crossing = null;
			foreach (var source in _ordered)
			{
				if (!source.Accepts(context) || !relation.FromType.IsAssignableFrom(source.ElementType))
					continue;
				if (SameQuery(ProviderOf(source, context, providers), targetProvider))
					return null;
				crossing ??= source;
			}
			return crossing;
		}

		private static IQueryProvider ProviderOf(NamedSource source, object context, Dictionary<NamedSource, IQueryProvider> providers)
		{
			if (!providers.TryGetValue(source, out var provider))
				providers[source] = provider = source.Create(context).Provider;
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

	internal abstract class NamedSource(string name)
	{
		public string Name { get; } = name;

		public abstract Type ContextType { get; }

		public abstract Type ElementType { get; }

		public abstract TResult Use<TResult>(object context, ISourceUser<TResult> user);

		public abstract TResult Use<TResult>(ISourceTypeUser<TResult> user);

		public abstract bool Accepts(object context);

		public abstract IQueryable Create(object context);
	}

	internal sealed class NamedSource<TContext, T>(string name, Func<TContext, IQueryable<T>> factory) : NamedSource(name)
	{
		public override Type ContextType => typeof(TContext);

		public override Type ElementType => typeof(T);

		public override TResult Use<TResult>(object context, ISourceUser<TResult> user)
		{
			if (context is not TContext typed)
			{
				throw new InvalidOperationException(
					$"The source '{Name}' is registered for {TypeDisplay.Name(typeof(TContext))}, but the shaper is bound to "
					+ $"{TypeDisplay.Name(context.GetType())}. Bind it with WithContext to the type the source was registered for.");
			}
			var source = factory(typed)
				?? throw new InvalidOperationException($"The factory of the source '{Name}' returned null.");
			return user.Use(source);
		}

		public override TResult Use<TResult>(ISourceTypeUser<TResult> user) => user.Use<T>();

		public override bool Accepts(object context) => context is TContext;

		public override IQueryable Create(object context)
			=> factory((TContext)context) ?? throw new InvalidOperationException($"The factory of the source '{Name}' returned null.");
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
