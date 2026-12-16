using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Steverzag.QueryShaper.Configuration
{
	// Runs the presets' AtStartup steps once (decision 110.4), and gives the app's policy its functions (148), when the options are first built.
	internal sealed class PresetStartup(IServiceProvider services) : IPostConfigureOptions<QueryShaperOptions>
	{
		public void PostConfigure(string? name, QueryShaperOptions options)
		{
			if (options.QueryPreset is { IsStarted: false } preset)
				options.QueryPreset = preset.Start(services);
			if (services.GetService<SourceCatalog>() is not { } sources)
				return;
			foreach (var store in sources.Stores)
				store.Start(services);
			if (!sources.Functions.IsAll && options.SelectorPolicy is { } policy)
				options.SelectorPolicy = policy.And(sources.Functions);
		}
	}
}
