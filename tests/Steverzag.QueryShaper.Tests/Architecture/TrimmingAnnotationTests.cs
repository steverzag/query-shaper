using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.Tests.Architecture
{
	/// <summary>
	/// The entry points of QueryShaper and its EF add-on carry <see cref="RequiresUnreferencedCodeAttribute"/> and
	/// <see cref="RequiresDynamicCodeAttribute"/> (decision 128.2): what an app can call before any other annotated entry
	/// point. Extensions on <see cref="IQueryShaper"/> aren't, since a shaper comes from <c>AddQueryShaper</c>.
	/// <c>lab/TrimCheck</c> shows the warnings.
	/// </summary>
	public class TrimmingAnnotationTests
	{
		public static TheoryData<Type> Classes() =>
		[
			typeof(QueryShaperServiceCollectionExtensions), typeof(FilteringExtensions), typeof(OrderingExtensions),
			typeof(QueryableExtensions), typeof(Mapper),
		];

		public static TheoryData<Type, string> Methods() => new()
		{
			{ typeof(PaginationExtensions), nameof(PaginationExtensions.CursorPaginate) },
			{ typeof(PaginationExtensions), nameof(PaginationExtensions.ForCursor) },
			{ typeof(EntityFrameworkPaginationExtensions), nameof(EntityFrameworkPaginationExtensions.CursorPaginateAsync) },
		};

		private static void AssertAnnotated(MemberInfo member)
		{
			Assert.NotNull(member.GetCustomAttribute<RequiresUnreferencedCodeAttribute>());
			Assert.NotNull(member.GetCustomAttribute<RequiresDynamicCodeAttribute>());
		}

		[Theory]
		[MemberData(nameof(Classes))]
		public void AnEntryClass_IsAnnotated(Type type) => AssertAnnotated(type);

		[Theory]
		[MemberData(nameof(Methods))]
		public void AnEntryMethod_IsAnnotated(Type type, string name)
		{
			var methods = type.GetMethods(BindingFlags.Public | BindingFlags.Static).Where(m => m.Name == name).ToList();

			Assert.NotEmpty(methods);
			methods.ForEach(AssertAnnotated);
		}

		[Fact]
		public void Paginate_IsNotAnnotated()
		{
			// Plain Skip and Take: nothing to warn about.
			Assert.All(typeof(PaginationExtensions).GetMethods().Where(m => m.Name == nameof(PaginationExtensions.Paginate)),
				m => Assert.Null(m.GetCustomAttribute<RequiresUnreferencedCodeAttribute>()));
		}
	}
}
