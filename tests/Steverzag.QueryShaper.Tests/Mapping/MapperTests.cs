using Steverzag.PropertySelectors;
using Steverzag.QueryShaper.Aggregating;
using Steverzag.QueryShaper.Configuration.Mapping;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Ordering;
using Steverzag.QueryShaper.Pagination;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Mapping
{
	public class ProductSummary
	{
		// filled by name convention (same name on Product)
		public int Id { get; set; }
		public string Name { get; set; } = null!;
		public string? Description { get; set; }

		// filled by ForMember
		public string CategoryName { get; set; } = null!;
		public int ReviewCount { get; set; }
		public double? AverageStars { get; set; }

		// same name, different type: converted (int → long)
		public long Quantity { get; set; }

		// no source and no mapping: left at its default
		public string? Unmapped { get; set; }
	}

	public class ProductLabel
	{
		public int Id { get; set; }
		public string Name { get; set; } = null!;
		public LabelDetails Details { get; set; } = new();
	}

	public class LabelDetails
	{
		public string? Category { get; set; }
	}

	public class ProductQuantity
	{
		public int Id { get; set; }
		public int Quantity { get; set; }
	}

	public class ProductWideQuantity
	{
		public long Quantity { get; set; }
	}

	public class ProductNullableQuantity
	{
		public int? Quantity { get; set; }
	}

	public class ProductNonNullableAverage
	{
		public double AverageStars { get; set; }
	}

	// same name as Product.NullableQuantity (int?), but not nullable
	public class ProductNullableQuantityByName
	{
		public int NullableQuantity { get; set; }
	}

	public class ProductBaseRow
	{
		public int Id { get; set; }
		public string Category { get; set; } = null!;
	}

	// Category is declared on the base class, so d => d.Category carries the base class's PropertyInfo.
	public class ProductDerivedRow : ProductBaseRow
	{
		public int ReviewCount { get; set; }
	}

	public class MapperTests(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		// 1 Hammer | "Steel head"  | Tools  | Qty 100 | NullableQty 100  | stars 5, 4
		// 2 Shovel | null          | Garden | Qty 0   | NullableQty null | stars 3
		// 3 Wrench | ""            | Tools  | Qty 50  | NullableQty 0    | no reviews
		// 4 Rake   | "Garden rake" | Garden | Qty 200 | NullableQty 200  | stars 4, 4, 2

		private static Mapper SummaryMapper() => new Mapper().Register(
			new MappingConfiguration<Product, ProductSummary>()
				.ForMember(d => d.CategoryName, "Category.Name")
				.ForMember(d => d.ReviewCount, "Reviews|" + SelectorDefaults.CountAggregateFunction + "()")
				.ForMember(d => d.AverageStars, "Reviews.Stars|" + SelectorDefaults.AvgAggregateFunction + "()"));

		private List<TOut> Map<TOut>(IMapper mapper)
		{
			using var context = Database.CreateContext();
			return context.Products.OrderBy(p => p.Id).ApplySelect<Product, TOut>(mapper).ToList();
		}

		// ---- what gets filled

		[Fact]
		public void SameNameProperties_AreCopied()
		{
			var rows = Map<ProductSummary>(SummaryMapper());

			Assert.Equal([1, 2, 3, 4], rows.Select(r => r.Id));
			Assert.Equal(["Hammer", "Shovel", "Wrench", "Rake"], rows.Select(r => r.Name));
			Assert.Equal(["Steel head", null, "", "Garden rake"], rows.Select(r => r.Description));
		}

		[Fact]
		public void ForMember_NavigationPath()
		{
			Assert.Equal(["Tools", "Garden", "Tools", "Garden"], Map<ProductSummary>(SummaryMapper()).Select(r => r.CategoryName));
		}

		[Fact]
		public void ForMember_Aggregates()
		{
			var rows = Map<ProductSummary>(SummaryMapper());

			Assert.Equal([2, 1, 0, 3], rows.Select(r => r.ReviewCount));
			// AVG over no reviews is NULL in SQL, so the nullable destination receives null.
			Assert.Equal([4.5, 3.0, null, 10.0 / 3], rows.Select(r => r.AverageStars));
		}

		[Fact]
		public void SameNameWithAnotherType_IsConverted()
		{
			Assert.Equal([100L, 0L, 50L, 200L], Map<ProductSummary>(SummaryMapper()).Select(r => r.Quantity));
		}

		[Fact]
		public void PropertyWithNoSourceAndNoMapping_KeepsItsDefault()
		{
			Assert.All(Map<ProductSummary>(SummaryMapper()), r => Assert.Null(r.Unmapped));
		}

		[Fact]
		public void ForMember_WinsOverTheNameConvention()
		{
			var mapper = new Mapper().Register(
				new MappingConfiguration<Product, ProductLabel>().ForMember(d => d.Name, "Category.Name"));

			Assert.Equal(["Tools", "Garden", "Tools", "Garden"], Map<ProductLabel>(mapper).Select(r => r.Name));
		}

		[Fact]
		public void ForMember_OnANestedDestination_IsRejected()
		{
			// Only top-level destination properties are bound. A nested one used to be accepted and then
			// silently never applied.
			Assert.Throws<ArgumentException>(() =>
				new MappingConfiguration<Product, ProductLabel>().ForMember(d => d.Details.Category, "Category.Name"));
		}

		[Fact]
		public void ForMember_OnAnInheritedDestinationProperty_IsApplied()
		{
			// It used to be dropped, and the same-name rule then tried to convert Product.Category (an entity)
			// into the string, which failed at registration.
			var mapper = new Mapper().Register(
				new MappingConfiguration<Product, ProductDerivedRow>()
					.ForMember(d => d.Category, "Category.Name")
					.ForMember(d => d.ReviewCount, "Reviews|" + SelectorDefaults.CountAggregateFunction + "()"));

			var rows = Map<ProductDerivedRow>(mapper);

			Assert.Equal([1, 2, 3, 4], rows.Select(r => r.Id));
			Assert.Equal(["Tools", "Garden", "Tools", "Garden"], rows.Select(r => r.Category));
			Assert.Equal([2, 1, 0, 3], rows.Select(r => r.ReviewCount));
		}

		// ---- Describe (Shapely Shop finding 14)

		[Fact]
		public void Describe_ListsEachFilledMember_WithItsSelectorAndTypes()
		{
			var description = SummaryMapper().Describe<Product, ProductSummary>();

			Assert.Equal(typeof(Product), description.SourceType);
			Assert.Equal(typeof(ProductSummary), description.DestinationType);
			Assert.Equal(
				[
					("Id", "Id", typeof(int), typeof(int), MemberSource.SameName),
					("Name", "Name", typeof(string), typeof(string), MemberSource.SameName),
					("Description", "Description", typeof(string), typeof(string), MemberSource.SameName),
					("CategoryName", "Category.Name", typeof(string), typeof(string), MemberSource.ForMember),
					("ReviewCount", "Reviews|Count()", typeof(int), typeof(int), MemberSource.ForMember),
					("AverageStars", "Reviews.Stars|Average()", typeof(double?), typeof(double?), MemberSource.ForMember),
					("Quantity", "Quantity", typeof(long), typeof(int), MemberSource.SameName),
				],
				description.Members.Select(m => (m.Name, m.Selector, m.Type, m.SourceValueType, m.MappedBy)));
		}

		[Fact]
		public void Describe_LeavesOutAMemberTheMapDoesntFill()
		{
			Assert.DoesNotContain(SummaryMapper().Describe<Product, ProductSummary>().Members, m => m.Name == nameof(ProductSummary.Unmapped));
		}

		[Fact]
		public void Describe_GivesTheDestinationProperty()
		{
			var member = Assert.Single(SummaryMapper().Describe<Product, ProductSummary>().Members, m => m.Name == "ReviewCount");

			Assert.Equal(typeof(ProductSummary).GetProperty(nameof(ProductSummary.ReviewCount)), member.Property);
		}

		[Fact]
		public void Describe_WritesTheSelectorCanonically()
		{
			var mapper = new Mapper().Register(
				new MappingConfiguration<Product, ProductSummary>().ForMember(d => d.ReviewCount, "  Reviews |  Count() "));

			Assert.Equal("Reviews|Count()", mapper.Describe<Product, ProductSummary>().Members.Single(m => m.Name == "ReviewCount").Selector);
		}

		[Fact]
		public void Describe_IncludesInheritedMembers()
		{
			var mapper = new Mapper().Register(
				new MappingConfiguration<Product, ProductDerivedRow>().ForMember(d => d.Category, "Category.Name"));

			var members = mapper.Describe<Product, ProductDerivedRow>().Members;

			Assert.Equal(("Category.Name", MemberSource.ForMember), members.Where(m => m.Name == "Category").Select(m => (m.Selector, m.MappedBy)).Single());
			Assert.Equal(("Id", MemberSource.SameName), members.Where(m => m.Name == "Id").Select(m => (m.Selector, m.MappedBy)).Single());
		}

		[Fact]
		public void Describe_TheSelector_OrdersTheSourceLikeTheColumn()
		{
			// The point of Describe: a UI sorts the ReviewCount column by sending the member's selector.
			var mapper = SummaryMapper();
			var selector = mapper.Describe<Product, ProductSummary>().Members.Single(m => m.Name == nameof(ProductSummary.ReviewCount)).Selector;
			using var context = Database.CreateContext();

			var bySelector = context.Products
				.ApplyOrder([new OrderParameters(selector, OrderDirection.Descending), new OrderParameters(nameof(Product.Id))])
				.ApplySelect<Product, ProductSummary>(mapper).Select(r => r.Id).ToList();
			var byColumn = Map<ProductSummary>(mapper).OrderByDescending(r => r.ReviewCount).ThenBy(r => r.Id).Select(r => r.Id).ToList();

			Assert.Equal(byColumn, bySelector);
			Assert.Equal([4, 1, 2, 3], bySelector);
		}

		[Fact]
		public void Describe_FollowsTheLatestRegistration()
		{
			var mapper = new Mapper()
				.Register(new MappingConfiguration<Product, ProductLabel>().ForMember(d => d.Name, "Category.Name"))
				.Register(new MappingConfiguration<Product, ProductLabel>());

			Assert.Equal(("Name", MemberSource.SameName), mapper.Describe<Product, ProductLabel>().Members.Where(m => m.Name == "Name").Select(m => (m.Selector, m.MappedBy)).Single());
		}

		[Fact]
		public void Describe_AnUnregisteredPair_Throws()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => new Mapper().Describe<Product, ProductLabel>());
			Assert.Contains("No mapping registered", exception.Message);
		}

		// ---- registration

		[Fact]
		public void RegisteringThePairAgain_ReplacesTheMap()
		{
			var mapper = new Mapper()
				.Register(new MappingConfiguration<Product, ProductLabel>().ForMember(d => d.Name, "Category.Name"))
				.Register(new MappingConfiguration<Product, ProductLabel>());

			Assert.Equal(["Hammer", "Shovel", "Wrench", "Rake"], Map<ProductLabel>(mapper).Select(r => r.Name));
		}

		[Fact]
		public void UnregisteredPair_Throws()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => Map<ProductLabel>(new Mapper()));
			Assert.Contains("No mapping registered", exception.Message);
		}

		[Fact]
		public void ImpossibleConversion_FailsWhenRegistering()
		{
			// int → string has no conversion. The map is built eagerly, so this fails at configuration time.
			var exception = Assert.Throws<InvalidOperationException>(() => new Mapper().Register(
				new MappingConfiguration<Product, ProductLabel>().ForMember(d => d.Name, nameof(Product.Quantity))));

			Assert.Equal(
				"Can't map 'ProductLabel.Name' (string) in the map Product -> ProductLabel from its ForMember selector " +
				"'Quantity' (int): there is no conversion between the two types.",
				exception.Message);
		}

		[Fact]
		public void ImpossibleConversion_ByName_NamesTheSourceProperty()
		{
			// Product.Category is an entity; the destination's Category is a string and has no ForMember.
			var exception = Assert.Throws<InvalidOperationException>(() => new Mapper().Register(
				new MappingConfiguration<Product, ProductBaseRow>()));

			Assert.Equal(
				"Can't map 'ProductBaseRow.Category' (string) in the map Product -> ProductBaseRow from 'Product.Category' " +
				"(Category): there is no conversion between the two types.",
				exception.Message);
		}

		[Fact]
		public void NonSimpleDestination_Throws()
		{
			Assert.Throws<ArgumentException>(() =>
				new MappingConfiguration<Product, ProductLabel>().ForMember(d => d.Name.Length, nameof(Product.Quantity)));
		}

		// ---- nullable → non-nullable (decision 010.9)

		[Fact]
		public void NullableSourceIntoNonNullableDestination_FailsWhenRegistering()
		{
			// It used to register fine and then fail on row 2 (NullableQuantity null) when EF materialized it.
			var configuration = new MappingConfiguration<Product, ProductQuantity>().ForMember(d => d.Quantity, nameof(Product.NullableQuantity));

			var exception = Assert.Throws<InvalidOperationException>(() => new Mapper().Register(configuration));
			Assert.Contains("ProductQuantity.Quantity", exception.Message);
			Assert.Contains("int?", exception.Message);
			Assert.Contains("Make the destination nullable", exception.Message);
		}

		[Fact]
		public void NullableSourceIntoNonNullableDestination_ByName_FailsWhenRegistering()
		{
			var exception = Assert.Throws<InvalidOperationException>(() => new Mapper().Register(new MappingConfiguration<Product, ProductNullableQuantityByName>()));
			Assert.Contains("Product.NullableQuantity", exception.Message);
		}

		[Fact]
		public void NullableSourceIntoAWiderNonNullableDestination_FailsWhenRegistering()
		{
			// int? → long is a widening conversion, but a null still has nowhere to go.
			Assert.Throws<InvalidOperationException>(() => new Mapper().Register(
				new MappingConfiguration<Product, ProductWideQuantity>().ForMember(d => d.Quantity, nameof(Product.NullableQuantity))));
		}

		[Fact]
		public void NullableSourceIntoNullableDestination_KeepsTheNulls()
		{
			var mapper = new Mapper().Register(
				new MappingConfiguration<Product, ProductNullableQuantity>().ForMember(d => d.Quantity, nameof(Product.NullableQuantity)));

			Assert.Equal([100, null, 0, 200], Map<ProductNullableQuantity>(mapper).Select(r => r.Quantity));
		}

		[Fact]
		public void NonNullableSourceIntoNullableDestination_IsAllowed()
		{
			var mapper = new Mapper().Register(new MappingConfiguration<Product, ProductNullableQuantity>());

			Assert.Equal([100, 0, 50, 200], Map<ProductNullableQuantity>(mapper).Select(r => r.Quantity));
		}

		[Theory]
		[InlineData(SelectorDefaults.MinAggregateFunction)]
		[InlineData(SelectorDefaults.MaxAggregateFunction)]
		public void MinOrMaxIntoNonNullableDestination_FailsWhenRegistering(string function)
		{
			// It used to register fine and then fail on Wrench (no reviews), where SQL MIN/MAX is NULL.
			Assert.Throws<InvalidOperationException>(() => new Mapper().Register(
				new MappingConfiguration<Product, ProductQuantity>().ForMember(d => d.Quantity, "Reviews.Stars|" + function + "()")));
		}

		[Fact]
		public void AvgIntoNonNullableDestination_FailsWhenRegistering()
		{
			Assert.Throws<InvalidOperationException>(() => new Mapper().Register(
				new MappingConfiguration<Product, ProductNonNullableAverage>().ForMember(d => d.AverageStars, "Reviews.Stars|" + SelectorDefaults.AvgAggregateFunction + "()")));
		}

		[Fact]
		public void MinOrMaxIntoNullableDestination_IsNullForAnEmptyCollection()
		{
			List<int?> MapStars(string function) => Map<ProductNullableQuantity>(new Mapper().Register(
				new MappingConfiguration<Product, ProductNullableQuantity>().ForMember(d => d.Quantity, "Reviews.Stars|" + function + "()")))
				.Select(r => r.Quantity).ToList();

			Assert.Equal([4, 3, null, 2], MapStars(SelectorDefaults.MinAggregateFunction));
			Assert.Equal([5, 3, null, 4], MapStars(SelectorDefaults.MaxAggregateFunction));
		}

		// ---- coalesce (decision 015)

		[Fact]
		public void CoalescedMaxIntoNonNullableDestination_UsesTheDefault()
		{
			var mapper = new Mapper().Register(new MappingConfiguration<Product, ProductQuantity>()
				.ForMember(d => d.Quantity, "Reviews.Stars|" + SelectorDefaults.MaxAggregateFunction + "()|" + SelectorDefaults.Coalesce + "(0)"));

			Assert.Equal([5, 3, 0, 4], Map<ProductQuantity>(mapper).Select(r => r.Quantity));
		}

		[Fact]
		public void CoalescedNullablePropertyIntoNonNullableDestination_UsesTheDefault()
		{
			var mapper = new Mapper().Register(new MappingConfiguration<Product, ProductQuantity>()
				.ForMember(d => d.Quantity, nameof(Product.NullableQuantity) + "|" + SelectorDefaults.Coalesce + "(-1)"));

			Assert.Equal([100, -1, 0, 200], Map<ProductQuantity>(mapper).Select(r => r.Quantity));
		}

		[Fact]
		public void CoalesceWithANullableLastOperand_IsStillRejectedIntoNonNullable()
		{
			Assert.Throws<InvalidOperationException>(() => new Mapper().Register(new MappingConfiguration<Product, ProductQuantity>()
				.ForMember(d => d.Quantity, nameof(Product.NullableQuantity) + "|" + SelectorDefaults.Coalesce + "(NullableQuantity)")));
		}

		// ---- composition

		[Fact]
		public void FilterOrderMapPaginate()
		{
			// active: Hammer, Shovel, Rake. By name desc: Shovel, Rake, Hammer.
			using var context = Database.CreateContext();
			var page = context.Products
				.ApplyLogicsFilter([new ConditionNode { Field = nameof(Product.IsActive), Condition = FilterCondition.Equals, Value = true }])
				.ApplyOrder([new OrderParameters(nameof(Product.Name), OrderDirection.Descending)])
				.ApplySelect<Product, ProductSummary>(SummaryMapper())
				.Paginate(1, 2);

			Assert.Equal(["Shovel", "Rake"], page.Select(r => r.Name));
			Assert.Equal(["Garden", "Garden"], page.Select(r => r.CategoryName));
			Assert.Equal(2, page.TotalPages);
		}
	}
}
