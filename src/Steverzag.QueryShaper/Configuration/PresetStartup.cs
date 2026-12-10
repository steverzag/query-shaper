using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Steverzag.QueryShaper.Configuration
{
	// Runs the presets' AtStartup steps once, when the options are first built (decision 110.4).
	internal sealed class PresetStartup(IServiceProvider services) : IPostConfigureOptions<QueryShaperOptions>
	{
		public void PostConfigure(string? name, QueryShaperOptions options)
		{
			if (options.QueryPreset is { IsStarted: false } preset)
				options.QueryPreset = preset.Start(services);
			foreach (var store in services.GetService<SourceCatalog>()?.Stores ?? [])
				store.Start(services);
		}
	}
}
