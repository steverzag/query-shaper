namespace Steverzag.QueryShaper.Configuration
{
	internal sealed class Store(string name, QueryPreset? preset)
	{
		public string Name { get; } = name;

		public QueryPreset? Preset { get; private set; } = preset;

		public void Start(IServiceProvider services)
		{
			if (Preset is { IsStarted: false } preset)
				Preset = preset.Start(services);
		}
	}
}
