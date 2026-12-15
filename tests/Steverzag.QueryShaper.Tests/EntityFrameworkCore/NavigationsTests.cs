using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.EntityFrameworkCore
{
	/// <summary>
	/// Finding R13: <see cref="ModelPresets.MappedOnly(QueryPreset, Microsoft.EntityFrameworkCore.Metadata.IModel)"/>
	/// tells joins and descriptions which members the model navigates; a complex or owned member is a 400 that says to
	/// read its members.
	/// </summary>
	public class NavigationsTests(ShopDatabase database) : IClassFixture<ShopDatabase>
	{
		private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

		private IQueryShaper Bound(bool navigations = true, SelectorPolicy? filter = null)
		{
			using var model = database.CreateContext();
			var shaper = new ServiceCollection()
				.AddSingleton(new StorePreset(navigations ? new QueryPreset().MappedOnly(model.Model) : new QueryPreset()))
				.AddQueryShaper<ShopRelationsConfiguration>(o => o.SelectorPolicy = filter ?? SelectorPolicy.All)
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			return shaper.WithContext(database.CreateContext());
		}

		private static TableRequest Bind(string json) => JsonSerializer.Deserialize<TableRequest>(json, Web)!;

		private static string Join(string relation, string rest = "\"columns\": [\"Name\"]")
			=> $$"""{ "dataSource": { "source": "Customers", "join": [{ "relation": "{{relation}}", "as": "j" }] }, {{rest}} }""";

		[Theory]
		[InlineData("Contact", "'Contact.Email'")]
		[InlineData("Address", "'Address.City'")]
		public async Task JoiningAMemberThatIsntANavigation_IsA400_ThatSaysToReadItsMembers(string member, string example)
		{
			var read = await Assert.ThrowsAsync<QueryRequestException>(() => Bound().TableAsync(Bind(Join(member))));
			var validated = await Assert.ThrowsAsync<QueryRequestException>(() => Bound().ValidateAsync(Bind(Join(member))));

			Assert.Equal("dataSource.join[0].relation", read.Path);
			Assert.Equal($"'{member}' isn't a navigation or a relation of ShopCustomer, so it can't be joined. Read it on its row instead, as {example}.", read.Detail);
			Assert.Equal(read.Detail, validated.Detail);
		}

		[Fact]
		public async Task TheHint_NamesAMemberTheFilterAllows()
		{
			var filter = SelectorPolicy.All.Except(c => c.Type == typeof(ShopContact) && c.Property.Name == nameof(ShopContact.Email));

			var ex = await Assert.ThrowsAsync<QueryRequestException>(() => Bound(filter: filter).TableAsync(Bind(Join("Contact"))));

			Assert.Contains("'Contact.Phone'", ex.Detail);
			Assert.DoesNotContain("Email", ex.Detail);
		}

		[Fact]
		public async Task Navigations_SkipNavigations_AndRelations_StillJoin()
		{
			var orders = await Bound().TableAsync(Bind(Join("Orders", "\"columns\": [\"Name\", \"j.CreatedAt\"]")));
			Assert.Equal(2, orders.Rows.Count);

			var purchases = await Bound().TableAsync(Bind(Join("Purchases", "\"groupBy\": [\"Name\"], \"columns\": [\"Count()\"]")));
			Assert.Equal(new object?[] { "Ana", 2 }, Assert.Single(purchases.Rows));

			var tags = await Bound().TableAsync(Bind("""
				{ "dataSource": { "source": "Orders", "join": [{ "relation": "Tags", "as": "t" }] }, "groupBy": ["t.Name"], "columns": ["Count()"] }
				"""));
			Assert.Equal(new object?[] { "urgent", 1 }, Assert.Single(tags.Rows));
		}

		[Fact]
		public void DescribeSource_MarksWhatAJoinFollows()
		{
			var fields = Bound().DescribeSource("Customers").Fields.ToDictionary(f => f.Name);

			Assert.True(fields["Orders"].Joinable);
			Assert.True(fields["Purchases"].Joinable);
			Assert.False(fields["Contact"].Joinable);
			Assert.False(fields["Address"].Joinable);
			Assert.False(fields["Name"].Joinable);
			Assert.True(Assert.Single(fields["Orders"].Fields, f => f.Name == "Lines").Joinable);
		}

		[Fact]
		public void WithoutTheRule_JoinableFollowsTheMembersShape()
		{
			var fields = Bound(navigations: false).DescribeSource("Customers").Fields.ToDictionary(f => f.Name);

			Assert.True(fields["Orders"].Joinable);
			Assert.True(fields["Contact"].Joinable);
			Assert.False(fields["Name"].Joinable);
		}

		[Fact]
		public void MappedOnly_KeepsTheNavigationsSetBefore_ForTypesTheModelDoesntKnow()
		{
			using var context = database.CreateContext();
			var preset = new QueryPreset { Navigations = (_, _) => false };

			preset = preset.MappedOnly(context.Model);

			Assert.True(preset.Navigations!(typeof(ShopCustomer), typeof(ShopCustomer).GetProperty(nameof(ShopCustomer.Orders))!));
			Assert.False(preset.Navigations!(typeof(ShopCustomer), typeof(ShopCustomer).GetProperty(nameof(ShopCustomer.Contact))!));
			Assert.False(preset.Navigations!(typeof(Product), typeof(Product).GetProperty(nameof(Product.Category))!));
		}
	}
}
