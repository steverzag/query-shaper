using System.ComponentModel.DataAnnotations.Schema;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.Tests.EntityFrameworkCore
{
	public interface IShopEvent;

	// Like the demo's template: every entity carries a list of domain events that EF doesn't map.
	public abstract class ShopEntity
	{
		private readonly List<IShopEvent> _events = [];

		public int Id { get; set; }

		public IReadOnlyList<IShopEvent> DomainEvents => _events;
	}

	public sealed record Money(decimal Amount);

	public class ShopAddress
	{
		public string City { get; set; } = "";
		public string Street { get; set; } = "";
	}

	// A complex type (ComplexProperty), with a computed member EF doesn't map.
	public class ShopContact
	{
		public string Email { get; set; } = "";
		public string Phone { get; set; } = "";

		public string Masked => Email.Length > 0 ? Email[0] + "***" : "";
	}

	// Many-to-many with ShopOrder: EF maps both collections as skip navigations.
	public class ShopTag : ShopEntity
	{
		public string Name { get; set; } = "";
		public List<ShopOrder> Orders { get; set; } = [];

		public string Label => "#" + Name;
	}

	public class ShopCustomer : ShopEntity
	{
		private readonly List<ShopOrder> _orders = [];

		public string Name { get; set; } = "";
		public ShopAddress Address { get; set; } = new();
		public ShopContact Contact { get; set; } = new();

		// Like the demo's navigations: getter-only, mapped by EF through the backing field.
		public IReadOnlyList<ShopOrder> Orders => _orders;

		public string Display => Name + " (" + Address.City + ")";
	}

	public class ShopOrder : ShopEntity
	{
		public int CustomerId { get; set; }
		public ShopCustomer Customer { get; set; } = null!;
		public DateTime CreatedAt { get; set; }
		public Money Total { get; set; } = new(0);
		public List<ShopOrderLine> Lines { get; set; } = [];
		public List<ShopTag> Tags { get; set; } = [];

		[NotMapped]
		public string? Note { get; set; }
	}

	public class ShopOrderLine : ShopEntity
	{
		public int OrderId { get; set; }
		public int Quantity { get; set; }
	}

	public class ShopContext(DbContextOptions<ShopContext> options) : DbContext(options)
	{
		public DbSet<ShopOrder> Orders => Set<ShopOrder>();
		public DbSet<ShopCustomer> Customers => Set<ShopCustomer>();

		protected override void OnModelCreating(ModelBuilder modelBuilder)
		{
			modelBuilder.Entity<ShopCustomer>().OwnsOne(c => c.Address);
			modelBuilder.Entity<ShopCustomer>().ComplexProperty(c => c.Contact);
			modelBuilder.Entity<ShopOrder>().Property(o => o.Total).HasConversion(m => m.Amount, v => new Money(v));
			modelBuilder.Entity<ShopOrder>().HasMany(o => o.Lines).WithOne().HasForeignKey(l => l.OrderId);
		}
	}

	public sealed class ShopNoConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder)
		{
		}
	}

	public sealed class ShopRelationsConfiguration : QueryShaperConfiguration
	{
		protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) => builder
			.ConfigureDefaultOrder<ShopCustomer>([new(nameof(ShopCustomer.Id))])
			.ConfigureDefaultOrder<ShopOrder>([new(nameof(ShopOrder.Id))])
			.AddRelationMany("Purchases", to: "Orders", (ShopCustomer c) => c.Id, (ShopOrder o) => o.CustomerId)
			.AddSource("Customers", (ShopContext db) => db.Customers)
			.AddSource("Orders", (ShopContext db) => db.Orders);
	}

	public sealed class ShopDatabase : IDisposable
	{
		private readonly SqliteConnection _connection = new("DataSource=:memory:");

		public ShopDatabase()
		{
			_connection.Open();
			using var context = CreateContext();
			context.Database.EnsureCreated();
			var customer = new ShopCustomer
			{
				Name = "Ana",
				Address = new() { City = "Lodz", Street = "Main" },
				Contact = new() { Email = "ana@example.net", Phone = "555" },
			};
			var urgent = new ShopTag { Name = "urgent" };
			context.Orders.AddRange(
				new ShopOrder { Customer = customer, CreatedAt = new DateTime(2026, 11, 1), Total = new(10m), Lines = [new() { Quantity = 2 }], Tags = [urgent] },
				new ShopOrder { Customer = customer, CreatedAt = new DateTime(2026, 11, 2), Total = new(20m) });
			context.SaveChanges();
		}

		public ShopContext CreateContext() => new(new DbContextOptionsBuilder<ShopContext>().UseSqlite(_connection).Options);

		public void Dispose() => _connection.Dispose();
	}

	/// <summary><see cref="MappedMemberFilters.MappedOnly(MemberFilter, Microsoft.EntityFrameworkCore.Metadata.IModel)"/> (Shapely Shop finding 15).</summary>
	public class MappedOnlyTests(ShopDatabase database) : IClassFixture<ShopDatabase>
	{
		private MemberFilter MappedOnly(MemberFilter? filter = null)
		{
			using var context = database.CreateContext();
			return (filter ?? MemberFilter.All).MappedOnly(context.Model);
		}

		private static bool Accepts(MemberFilter filter, string selector)
		{
			try
			{
				filter.Parse<ShopOrder>(selector);
				return true;
			}
			catch (SelectorParseException)
			{
				return false;
			}
		}

		[Theory]
		[InlineData("DomainEvents")]
		[InlineData("DomainEvents|Count()")]
		[InlineData("Note")]
		[InlineData("Customer.Display")]
		[InlineData("Customer.DomainEvents")]
		[InlineData("Lines.DomainEvents|Count()")]
		[InlineData("Total.Amount")]
		[InlineData("Total|Amount")]
		public void AMemberTheModelDoesntMap_IsHidden(string selector)
		{
			Assert.True(Accepts(MemberFilter.All, selector), "Without the filter the selector parses (and fails later, in EF).");
			Assert.False(Accepts(MappedOnly(), selector));
		}

		[Theory]
		[InlineData("Id")]
		[InlineData("Total")]
		[InlineData("CreatedAt")]
		[InlineData("CreatedAt.Year")]
		[InlineData("Customer.Name")]
		[InlineData("Customer.Address.City")]
		[InlineData("Customer.Orders|Count()")]
		[InlineData("Lines.Quantity|Sum()")]
		[InlineData("Lines|First()|Quantity")]
		[InlineData("Customer.Name|ToLower()")]
		public void AMappedMember_IsAllowed(string selector)
		{
			Assert.True(Accepts(MappedOnly(), selector));
		}

		[Fact]
		public void AGetterOnlyNavigationOverABackingField_IsMapped_AndAllowed()
		{
			using var context = database.CreateContext();
			var navigation = context.Model.FindEntityType(typeof(ShopCustomer))!.FindNavigation(nameof(ShopCustomer.Orders));
			Assert.NotNull(navigation);
			Assert.Equal("_orders", navigation.FieldInfo?.Name);

			var filter = MappedOnly(ProviderMemberFilters.Sqlite);
			Assert.True(Accepts(filter, "Customer.Orders|Count()"));
			Assert.True(Accepts(filter, "Customer.Orders.Id|Max()"));
			Assert.False(Accepts(filter, "Customer.Orders.DomainEvents|Count()"));

			var counts = context.Orders
				.Where([new ConditionNode { Field = "Customer.Orders|Count()", Condition = FilterCondition.Equals, Value = 2 }])
				.Count();
			Assert.Equal(2, counts);
		}

		[Fact]
		public void ASkipNavigation_IsMapped_AndAllowed()
		{
			using var context = database.CreateContext();
			Assert.NotNull(context.Model.FindEntityType(typeof(ShopOrder))!.FindSkipNavigation(nameof(ShopOrder.Tags)));
			Assert.NotNull(context.Model.FindEntityType(typeof(ShopTag))!.FindSkipNavigation(nameof(ShopTag.Orders)));

			var filter = MappedOnly(ProviderMemberFilters.Sqlite);
			Assert.True(Accepts(filter, "Tags|Count()"));
			Assert.True(Accepts(filter, "Tags.Name"));
			Assert.True(Accepts(filter, "Tags.Orders|Count()"));
			Assert.False(Accepts(filter, "Tags.Label"));
			Assert.False(Accepts(filter, "Tags.DomainEvents|Count()"));

			var tagged = context.Orders
				.Where([new ConditionNode { Field = "Tags.Name", Condition = FilterCondition.ContainsAny, Value = new List<object> { "urgent" } }])
				.Count();
			Assert.Equal(1, tagged);
		}

		[Fact]
		public void AComplexProperty_IsMapped_AndItsMembersAreChecked()
		{
			using var context = database.CreateContext();
			Assert.NotNull(context.Model.FindEntityType(typeof(ShopCustomer))!.FindComplexProperty(nameof(ShopCustomer.Contact)));

			var filter = MappedOnly(ProviderMemberFilters.Sqlite);
			Assert.True(Accepts(filter, "Customer.Contact.Email"));
			Assert.True(Accepts(filter, "Customer.Contact.Phone|Length"));
			Assert.False(Accepts(filter, "Customer.Contact.Masked"));
			Assert.True(Accepts(MemberFilter.All, "Customer.Contact.Masked"), "Without the filter the computed member parses.");

			var matched = context.Orders
				.Where([new ConditionNode { Field = "Customer.Contact.Email", Condition = FilterCondition.StartsWith, Value = "ana@" }])
				.Count();
			Assert.Equal(2, matched);
		}

		[Fact]
		public void ItNarrowsTheFilterItIsGiven()
		{
			var filter = MappedOnly(ProviderMemberFilters.Sqlite.Hide<ShopCustomer>(c => c.Name));

			Assert.False(Accepts(filter, "Customer.Name"));
			Assert.False(Accepts(filter, "CreatedAt.Ticks"));
			Assert.False(Accepts(filter, "DomainEvents"));
			Assert.True(Accepts(filter, "CreatedAt.Year"));
		}

		[Fact]
		public void EveryPathInTheFilteredTree_RunsOnTheDatabase()
		{
			// On top of the SQLite preset, as an app would use it, so date members SQLite can't translate stay out.
			var allowed = Paths(MappedOnly(ProviderMemberFilters.Sqlite));
			var unfiltered = Paths(ProviderMemberFilters.Sqlite);

			Assert.True(allowed.Count > 15, $"The tree should list columns, navigations and members, not {allowed.Count} paths.");
			// The one known exception: a complex property itself. It's mapped, so its members can be reached through it, and
			// FilterConditions offers IsEmpty/IsNotEmpty for a reference type, but EF Core 9's complex types are never null
			// and comparing one to null doesn't translate. Its members (Customer.Contact.Email) run.
			Assert.Equal(["Customer.Contact"], allowed.Where(p => !Runs(p.Path, p.Type)).Select(p => p.Path));
			// The control: without the filter, the tree offers the unmapped members, and they fail.
			var hidden = unfiltered.Select(p => p.Path).Except(allowed.Select(p => p.Path)).ToList();
			Assert.Contains("DomainEvents", hidden);
			Assert.Contains("Note", hidden);
			Assert.Contains("Customer.Display", hidden);
			Assert.Contains("Total.Amount", hidden);
			Assert.Contains("Customer.Contact.Masked", hidden);
			Assert.Contains("Tags.Label", hidden);
			Assert.Contains("Tags.Name", allowed.Select(p => p.Path));
			Assert.Contains("Customer.Contact.Email", allowed.Select(p => p.Path));
			Assert.All(unfiltered.Where(p => hidden.Contains(p.Path) && p.Path is "Note" or "Customer.Display" or "Total.Amount"),
				p => Assert.False(Runs(p.Path, p.Type), $"{p.Path} should fail without the filter."));
		}

		[Fact]
		public void ThroughTheShaper_AnUnmappedMember_IsReportedLikeAMissingOne()
		{
			var filter = MappedOnly();
			var shaper = new ServiceCollection()
				.AddQueryShaper<ShopNoConfiguration>(o => o.MemberFilter = filter)
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			using var context = database.CreateContext();

			var ex = Assert.Throws<QueryRequestException>(() =>
				shaper.Filter(context.Orders, [new ConditionNode { Field = "DomainEvents|Count()", Condition = FilterCondition.GreaterThan, Value = 0 }]));

			Assert.Equal("[0].field", ex.Path);
			Assert.StartsWith("Property 'DomainEvents' was not found on type 'ShopOrder'.", ex.Detail);
		}

		[Fact]
		public void ASelectorMember_IsNotACLRProperty_AndStaysAllowed()
		{
			using var context = database.CreateContext();
			var members = SelectorMembers.Empty.Add<ShopOrder, int>("LineCount", o => o.Lines.Count);

			Assert.True(Accepts(MappedOnly(MemberFilter.All.WithMembers(members)), "LineCount"));
			Assert.True(Accepts(MappedOnly().WithMembers(members), "LineCount"));
			Assert.False(Accepts(MappedOnly(MemberFilter.All.WithMembers(members)), "DomainEvents"));
			Assert.False(Accepts(MappedOnly(MemberFilter.All.WithMembers(members)).Except(c => c.Property.Name == "LineCount"), "LineCount"));
		}

		[Fact]
		public void ARelation_StaysAllowed_ThroughTheShaper()
		{
			// Shapely Shop finding N14: MappedOnly hid every relation, since the model never maps one.
			var filter = MappedOnly(ProviderMemberFilters.Sqlite);
			var shaper = new ServiceCollection()
				.AddQueryShaper<ShopRelationsConfiguration>(o => o.MemberFilter = filter)
				.BuildServiceProvider()
				.GetRequiredService<IQueryShaper>();
			using var context = database.CreateContext();
			var bound = shaper.WithContext(context);

			var page = bound.Table(new TableRequest { DataSource = new() { Source = "Customers" }, Columns = ["Name", "Purchases|Count()"] });
			Assert.Equal(new object?[] { "Ana", 2 }, Assert.Single(page.Rows));

			var ex = Assert.Throws<QueryRequestException>(() =>
				bound.Table(new TableRequest { DataSource = new() { Source = "Customers" }, Columns = ["Name", "Purchases.DomainEvents|Count()"] }));
			Assert.Equal("columns[1]", ex.Path);
		}

		[Fact]
		public void TheContextOverload_ReadsTheContextsModel()
		{
			using var context = database.CreateContext();
			var filter = MemberFilter.All.MappedOnly(context);

			Assert.False(Accepts(filter, "DomainEvents"));
			Assert.True(Accepts(filter, "Customer.Address.City"));
		}

		[Fact]
		public void NullArguments_Throw()
		{
			using var context = database.CreateContext();

			Assert.Throws<ArgumentNullException>(() => MemberFilter.All.MappedOnly((Microsoft.EntityFrameworkCore.Metadata.IModel)null!));
			Assert.Throws<ArgumentNullException>(() => MemberFilter.All.MappedOnly((DbContext)null!));
			Assert.Throws<ArgumentNullException>(() => ((MemberFilter)null!).MappedOnly(context.Model));
		}

		// ---- the probe

		private static List<(string Path, Type Type)> Paths(MemberFilter filter)
			=> [.. Nodes(new PropertiesExplorer<ShopOrder>().ExplorePropertiesTree(3, filter)).Select(n => (n.Path, n.Type))];

		private static IEnumerable<SelectorsMetaDataTree> Nodes(SelectorsMetaDataTree node)
			=> node.Selectors.SelectMany(child => Nodes(child).Prepend(child));

		// Runs one filter on the path, with a condition its type accepts, and reports whether the database ran it.
		private bool Runs(string path, Type type)
		{
			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			ConditionNode node = FilterConditions.For(type).Contains(FilterCondition.IsNotEmpty)
				? new() { Field = path, Condition = FilterCondition.IsNotEmpty }
				: underlying == typeof(DateTime) ? new() { Field = path, Condition = FilterCondition.Equals, Value = new DateTime(2026, 11, 1) }
				: underlying.IsEnum ? new() { Field = path, Condition = FilterCondition.Equals, Value = Enum.GetNames(underlying)[0] }
				: throw new NotSupportedException($"The probe has no value for {path} ({type.Name}).");
			try
			{
				using var context = database.CreateContext();
				_ = context.Orders.Where([node]).Count();
				return true;
			}
			catch (InvalidOperationException)
			{
				return false;
			}
		}
	}
}
