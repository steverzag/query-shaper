using Microsoft.Extensions.DependencyInjection;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>A store preset a test chooses: register one, and the configurations that use <see cref="FromServices"/> read it.</summary>
	internal sealed record StorePreset(QueryPreset Preset)
	{
		public static readonly QueryPreset FromServices = new QueryPreset().AtStartup((services, none) => services.GetService<StorePreset>()?.Preset ?? none);
	}
}
