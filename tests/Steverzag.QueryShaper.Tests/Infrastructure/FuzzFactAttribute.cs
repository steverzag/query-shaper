namespace Steverzag.QueryShaper.Tests.Infrastructure
{
	/// <summary>
	/// A long property run for the <c>Fuzz</c> category (decision 123.4), skipped unless the <c>FUZZ</c> environment variable
	/// is set: <c>$env:FUZZ=1; dotnet test --filter Category=Fuzz</c>.
	/// </summary>
	public sealed class FuzzFactAttribute : FactAttribute
	{
		public const long Iterations = 20_000;

		public FuzzFactAttribute()
		{
			if (Environment.GetEnvironmentVariable("FUZZ") is null)
				Skip = "Runs with FUZZ set, before a release.";
		}
	}
}
