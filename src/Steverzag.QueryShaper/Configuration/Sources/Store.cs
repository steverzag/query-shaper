using System.Diagnostics.CodeAnalysis;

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
