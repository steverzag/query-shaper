using Steverzag.QueryShaper.Extensibility;

namespace Steverzag.QueryShaper.Tests.Infrastructure
{
	internal static class PipelineExtensions
	{
		public static IQueryShaperPipeline Pipeline(this IQueryShaper shaper) => QueryShaperPipeline.For(shaper);
	}
}
