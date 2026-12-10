using System.Reflection;
using System.Runtime.CompilerServices;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace Steverzag.QueryShaper.Tests.Architecture
{
	/// <summary>
	/// Provider packages are built on public API only (decision 118): no library grants them its internals, so a third
	/// party writing a provider package has everything ours have.
	/// </summary>
	public class ProviderPackageTests
	{
		private static readonly Assembly[] Libraries =
		[
			typeof(PropertySelectors.SelectorPolicy).Assembly,
			typeof(QueryRequest).Assembly,
			typeof(MappedMemberFilters).Assembly,
		];

		[Fact]
		public void NoLibrary_GrantsItsInternals_ToAProviderPackage()
		{
			var grants = Libraries
				.SelectMany(a => a.GetCustomAttributes<InternalsVisibleToAttribute>().Select(g => (Library: a.GetName().Name, g.AssemblyName)))
				.Where(g => g.AssemblyName.StartsWith("Steverzag.QueryShaper.EntityFrameworkCore.", StringComparison.Ordinal))
				.Select(g => $"{g.Library} → {g.AssemblyName}");

			Assert.Empty(grants);
		}
	}
}
