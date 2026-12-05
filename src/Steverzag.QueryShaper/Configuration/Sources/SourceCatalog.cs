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
	}
}
