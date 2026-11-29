using System.Reflection;
using Steverzag.QueryShaper.Configuration.Mapping;
using Steverzag.QueryShaper.Exceptions;
using Steverzag.QueryShaper.Filtering;
using Steverzag.QueryShaper.Tests.Infrastructure;
using Steverzag.QueryShaper.Tests.Mapping;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	public class Holder<T>
	{
		public T Value { get; set; } = default!;
	}

	/// <summary><see cref="FilterConditions"/> agrees with what the filter builder accepts, for every type and condition.</summary>
	public class FilterConditionsTests
	{
		private static readonly Type[] ValueTypes =
		[
			typeof(bool), typeof(byte), typeof(sbyte), typeof(short), typeof(ushort), typeof(int), typeof(uint), typeof(long), typeof(ulong),
			typeof(float), typeof(double), typeof(decimal), typeof(char), typeof(Guid),
			typeof(DateTime), typeof(DateOnly), typeof(TimeOnly), typeof(TimeSpan), typeof(DateTimeOffset),
			typeof(ProductStatus), typeof(ProductFeatures), typeof(ProductBatch),
		];

		private static readonly Type[] OtherTypes =
		[
			typeof(string), typeof(Category), typeof(object),
			typeof(List<string>), typeof(List<int>), typeof(List<int?>), typeof(List<ProductStatus>), typeof(int[]), typeof(byte[]),
			typeof(IEnumerable<DateTime>), typeof(HashSet<Guid>), typeof(List<Review>), typeof(List<List<int>>),
		];

		public static TheoryData<Type> AllTypes()
		{
			var data = new TheoryData<Type>();
			foreach (var type in ValueTypes)
			{
				data.Add(type);
				data.Add(typeof(Nullable<>).MakeGenericType(type));
			}
			foreach (var type in OtherTypes)
			{
				data.Add(type);
			}
			return data;
		}

		[Theory]
		[MemberData(nameof(AllTypes))]
		public void TheListedConditions_AreExactlyTheOnesThatBuild(Type type)
		{
			var builds = Enum.GetValues<FilterCondition>().Where(c => Builds(type, c)).ToList();

			Assert.Equal(builds, FilterConditions.For(type));
		}

		[Fact]
		public void DateTimeOffset_Nullable()
		{
			Assert.Equal(
				[
					FilterCondition.Equals, FilterCondition.NotEquals,
					FilterCondition.GreaterThan, FilterCondition.GreaterThanOrEqual, FilterCondition.LessThan, FilterCondition.LessThanOrEqual,
					FilterCondition.IsEmpty, FilterCondition.IsNotEmpty, FilterCondition.In, FilterCondition.NotIn,
				],
				FilterConditions.For(typeof(DateTimeOffset?)));
		}

		[Fact]
		public void ANonNullableGuid_HasNoEmptiness()
		{
			Assert.Equal([FilterCondition.Equals, FilterCondition.NotEquals, FilterCondition.In, FilterCondition.NotIn], FilterConditions.For(typeof(Guid)));
		}

		[Fact]
		public void AnEntity_AndACollectionOfEntities_OnlyHaveEmptiness()
		{
			Assert.Equal([FilterCondition.IsEmpty, FilterCondition.IsNotEmpty], FilterConditions.For(typeof(Category)));
			Assert.Equal([FilterCondition.IsEmpty, FilterCondition.IsNotEmpty], FilterConditions.For(typeof(List<Review>)));
		}

		[Fact]
		public void ATypeWithNoBranch_OnlyHasLists()
		{
			Assert.Equal([FilterCondition.In, FilterCondition.NotIn], FilterConditions.For(typeof(TimeSpan)));
			Assert.Equal([FilterCondition.In, FilterCondition.NotIn], FilterConditions.For(typeof(ulong?)));
		}

		[Fact]
		public void ANullType_Throws()
		{
			Assert.Throws<ArgumentNullException>(() => FilterConditions.For(null!));
		}

		[Fact]
		public void AMappedMember_HasTheConditionsOfItsSelectorsType()
		{
			var description = new Mapper().Register(
				new MappingConfiguration<Product, ProductSummary>()
					.ForMember(d => d.AverageStars, "Reviews.Stars|$FN_AGGR_AVG")
					.ForMember(d => d.CategoryName, "Category.Name")).Describe<Product, ProductSummary>();

			Assert.All(description.Members, m => Assert.Equal(FilterConditions.For(m.SourceValueType), m.Conditions));
			// Quantity is an int on Product, mapped into a long: filters compare the int.
			Assert.Same(FilterConditions.For(typeof(int)), description.Members.Single(m => m.Name == "Quantity").Conditions);
			Assert.Contains(FilterCondition.StartsWith, description.Members.Single(m => m.Name == "CategoryName").Conditions);
		}

		// ---- the probe

		private static readonly MethodInfo BuildsOf = typeof(FilterConditionsTests).GetMethod(nameof(BuildsFor), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static bool Builds(Type type, FilterCondition condition)
		{
			try
			{
				BuildsOf.MakeGenericMethod(type).Invoke(null, [condition, ValueFor(type, condition)]);
				return true;
			}
			catch (TargetInvocationException ex) when (ex.InnerException is FilterNotSupportedException or FilterConditionAndValueNotSupportedException)
			{
				return false;
			}
		}

		private static void BuildsFor<T>(FilterCondition condition, FilterValue? value)
			=> _ = new List<Holder<T>>().AsQueryable()
				.ApplyLogicsFilter([new ConditionNode { Field = nameof(Holder<T>.Value), Condition = condition, Value = value }]);

		// A valid value for the condition, so a rejection can only mean the condition isn't supported.
		private static FilterValue? ValueFor(Type type, FilterCondition condition)
		{
			var underlying = Nullable.GetUnderlyingType(type) ?? type;
			var element = type != typeof(string) && Steverzag.PropertySelectors.SelectorExpressions.TryGetEnumerableElementType(type, out var e)
				? Nullable.GetUnderlyingType(e!) ?? e!
				: underlying;

			return condition switch
			{
				FilterCondition.IsEmpty or FilterCondition.IsNotEmpty => (FilterValue?)null,
				FilterCondition.In or FilterCondition.NotIn
					or FilterCondition.ContainsAny or FilterCondition.DoesNotContainAny
					or FilterCondition.ContainsAll or FilterCondition.DoesNotContainAll => new List<object> { RawSample(element) },
				_ => Sample(element),
			};
		}

		private static object RawSample(Type type) => type switch
		{
			_ when type.IsEnum => Enum.GetNames(type)[0],
			_ when type == typeof(bool) => true,
			_ when type == typeof(char) => "a",
			_ when type == typeof(string) => "x",
			_ when type == typeof(Guid) => SeedData.Code1,
			_ when type == typeof(DateTime) => new DateTime(2024, 1, 1),
			_ when type == typeof(DateOnly) => new DateOnly(2024, 1, 1),
			_ when type == typeof(TimeOnly) => new TimeOnly(9, 30),
			_ when type == typeof(TimeSpan) => TimeSpan.FromHours(1),
			_ when type == typeof(DateTimeOffset) => new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
			_ when type.IsPrimitive || type == typeof(decimal) => Convert.ChangeType(1, type),
			_ => 1,
		};

		private static FilterValue Sample(Type type) => type switch
		{
			_ when type.IsEnum => Enum.GetNames(type)[0],
			_ when type == typeof(bool) => true,
			_ when type == typeof(char) => 'a',
			_ when type == typeof(string) => "x",
			_ when type == typeof(Guid) => SeedData.Code1,
			_ when type == typeof(DateTime) => new DateTime(2024, 1, 1),
			_ when type == typeof(DateOnly) => new DateOnly(2024, 1, 1),
			_ when type == typeof(TimeOnly) => new TimeOnly(9, 30),
			_ when type == typeof(TimeSpan) => TimeSpan.FromHours(1),
			_ when type == typeof(DateTimeOffset) => new DateTimeOffset(2024, 1, 1, 0, 0, 0, TimeSpan.Zero),
			_ when type == typeof(float) => 1f,
			_ when type == typeof(double) => 1d,
			_ when type == typeof(decimal) => 1m,
			_ => 1L,
		};
	}
}
