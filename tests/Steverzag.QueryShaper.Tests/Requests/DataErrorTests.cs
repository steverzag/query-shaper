using System.Data.Common;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.Extensibility;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Requests
{
	public sealed class VendorStoreConfiguration : Steverzag.QueryShaper.Configuration.QueryShaperConfiguration
	{
		protected override void OnConfiguring(Steverzag.QueryShaper.Configuration.QueryShaperConfigurationBuilder builder) => builder
			.Store("Vendor", (TestDbContext db) => db, new QueryPreset { RecognizeDataError = e => e.Message == "vendor" ? DataError.DateOutOfRange : null },
				s => s.AddSource("VendorProducts", db => db.Products));
	}

	/// <summary>Failures caused by the data are recognized, as decision 119 sets out, and become request errors.</summary>
	public class DataErrorTests
	{
		private sealed class StateError(string state) : DbException("failed")
		{
			public override string SqlState => state;
		}

		private sealed class VendorError(int number) : Exception("vendor")
		{
			public int Number { get; } = number;
		}

		private static readonly QueryPreset Vendor = new()
		{
			RecognizeDataError = e => e is VendorError { Number: 517 } ? DataError.DateOutOfRange : null,
		};

		private static IQueryShaperPipeline Pipeline(Action<QueryShaperOptions>? configure = null)
			=> (IQueryShaperPipeline)new ServiceCollection().AddQueryShaper<TablesConfiguration>(configure)
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

		private static Exception DateOverflow()
		{
			try
			{
				DateTime.MaxValue.AddDays(1);
				throw new InvalidOperationException();
			}
			catch (ArgumentOutOfRangeException e)
			{
				return e;
			}
		}

		private static Exception Digits(Func<object> round) => Assert.Throws<ArgumentOutOfRangeException>(() => round());

		public static TheoryData<Exception, DataError?> Generic() => new()
		{
			{ new OverflowException(), DataError.Overflow },
			{ new StateError("22003"), DataError.Overflow },
			{ new StateError("22008"), DataError.DateOutOfRange },
			{ new StateError("23505"), null },
			{ DateOverflow(), DataError.DateOutOfRange },
			{ new ArgumentOutOfRangeException("index"), null },
			{ Digits(() => Math.Round(1m, 29)), DataError.DigitsOutOfRange },
			{ Digits(() => Math.Round(1d, 16)), DataError.DigitsOutOfRange },
			{ new InvalidOperationException("wrapped", new OverflowException()), DataError.Overflow },
			{ new QueryRequestException("", "ours", new OverflowException()), null },
			{ new TimeoutException(), null },
		};

		[Theory]
		[MemberData(nameof(Generic))]
		public void TheSqlStandardsCodes_AndDotNetsExceptions_AreRecognized(Exception exception, DataError? expected)
		{
			Assert.Equal(expected, Pipeline().DataErrorOf(exception));
		}

		[Fact]
		public void APresetsHook_RecognizesItsEnginesErrors()
		{
			Assert.Null(Pipeline().DataErrorOf(new VendorError(517)));
			Assert.Equal(DataError.DateOutOfRange, Pipeline(o => o.QueryPreset = Vendor).DataErrorOf(new VendorError(517)));
			Assert.Null(Pipeline(o => o.QueryPreset = Vendor).DataErrorOf(new VendorError(1)));
			Assert.Equal(DataError.Overflow, Pipeline(o => o.QueryPreset = Vendor).DataErrorOf(new OverflowException()));
		}

		[Fact]
		public void AStoresPresetsHook_IsAskedToo()
		{
			var pipeline = (IQueryShaperPipeline)new ServiceCollection()
				.AddQueryShaper<VendorStoreConfiguration>()
				.BuildServiceProvider().GetRequiredService<IQueryShaper>();

			Assert.Equal(DataError.DateOutOfRange, pipeline.DataErrorOf(new VendorError(517)));
		}

		[Fact]
		public void AVariablesComputedDigitsOutOfRange_AreARequestError()
		{
			var shaper = new ServiceCollection().AddQueryShaper<TablesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			var request = new TableRequest { Let = new Dictionary<string, QueryVariable> { ["r"] = new("Round(2.5, 50 + 49)") }, Columns = ["Name"] };

			var ex = Assert.Throws<QueryRequestException>(() => shaper.QueryTable(SeedData.Products().AsQueryable(), request));

			Assert.Equal("let.r", ex.Path);
			Assert.Equal("The digits to round to must be from 0 to 15 for a double, not 99.", ex.Detail);
		}

		[Fact]
		public void AVariablePastADatesRange_InMemory_IsARequestError()
		{
			var shaper = new ServiceCollection().AddQueryShaper<TablesConfiguration>().BuildServiceProvider().GetRequiredService<IQueryShaper>();
			var request = JsonSerializer.Deserialize<TableRequest>("""
				{ "let": { "far": "DateTime(\"9999-01-01\")|AddYears(1)" }, "columns": ["Name"] }
				""", new JsonSerializerOptions(JsonSerializerDefaults.Web))!;

			var ex = Assert.Throws<QueryRequestException>(() => shaper.QueryTable(SeedData.Products().AsQueryable(), request));

			Assert.Equal("let.far", ex.Path);
			Assert.Equal("A date is out of range: a date function (AddDays(), AddMonths(), …) gives a date its type can't hold.", ex.Detail);
		}
	}
}
