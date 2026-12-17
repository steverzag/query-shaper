using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Configuration
{
	/// <summary>Decision 153: a preset's rewrite refuses a call with a <see cref="SelectorParseException"/>, and it's a request error wherever the call is.</summary>
	public class RefusingRewriteTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		private const string PerRow = "Reviews|Max(Id)";
		private const string PerGroup = "Max(Id)";

		private static readonly IQueryShaper Shaper = new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.QueryPreset = new QueryPreset
			{
				Policy = SelectorPolicy.All.RewriteBuiltIn("Max", _ => true, _ => throw new SelectorParseException("'Max' isn't available here.", "Max")),
			})
			.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static FilterNode[] NotEmpty(string field) => [new ConditionNode { Field = field, Condition = FilterCondition.IsNotEmpty }];

		public static TheoryData<string, TableRequest> Requests => new()
		{
			{ "columns[1]", new TableRequest { Columns = ["Id", PerRow] } },
			{ "order[0].field", new TableRequest { Columns = ["Id"], Order = [new TableOrder(PerRow)] } },
			{ "filters[0].field", new TableRequest { Columns = ["Id"], Filters = NotEmpty(PerRow) } },
			{ "groupBy[0]", new TableRequest { GroupBy = [PerRow], Columns = ["Count()"] } },
			{ "columns[0]", new TableRequest { GroupBy = ["IsActive"], Columns = [PerGroup] } },
			{ "order[0].field", new TableRequest { GroupBy = ["IsActive"], Columns = ["Count()"], Order = [new TableOrder(PerGroup)] } },
			{ "having[0].field", new TableRequest { GroupBy = ["IsActive"], Columns = ["Count()"], Having = NotEmpty(PerGroup) } },
			{ "let.top", new TableRequest { Let = new Dictionary<string, QueryVariable> { ["top"] = new() { Selector = PerGroup } }, Columns = ["Id", "top"] } },
		};

		[Theory]
		[MemberData(nameof(Requests))]
		public void ARefusedCall_IsARequestError_AtItsPart(string path, TableRequest request)
		{
			using var context = Database.CreateContext();
			Assert.Equal(path, Assert.Throws<QueryRequestException>(() => Shaper.Table(context.Products, request)).Path);
			Assert.Equal(path, Assert.Throws<QueryRequestException>(() => Shaper.Validate(context.Products, request)).Path);
		}
	}
}
