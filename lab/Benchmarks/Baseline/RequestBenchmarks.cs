using System.Linq.Expressions;
using BenchmarkDotNet.Attributes;
using Steverzag.QueryShaper;

namespace ExpDataWorker.Benchmark.Baseline
{
	[MemoryDiagnoser]
	public class BindingBenchmarks
	{
		[Benchmark]
		public QueryRequest BindSimpleQuery() => BenchData.Query(BenchRequests.SimpleQuery);

		[Benchmark]
		public QueryRequest BindFullQuery() => BenchData.Query(BenchRequests.FullQuery);

		[Benchmark]
		public TableRequest BindGroupedTable() => BenchData.Table(BenchRequests.GroupedTable);

		[Benchmark]
		public TableRequest BindBlendTable() => BenchData.Table(BenchRequests.BlendTable);
	}

	[MemoryDiagnoser]
	public class BuildingBenchmarks
	{
		private IQueryShaper _shaper = null!;
		private IQueryable<Order> _source = null!;
		private QueryRequest _simple = null!;
		private QueryRequest _full = null!;
		private TableRequest _grouped = null!;
		private TableRequest _computed = null!;

		[GlobalSetup]
		public void Setup()
		{
			_shaper = BenchData.Shaper();
			_source = BenchData.Orders(100).AsQueryable();
			_simple = BenchData.Query(BenchRequests.SimpleQuery);
			_full = BenchData.Query(BenchRequests.FullQuery);
			_grouped = BenchData.Table(BenchRequests.GroupedTable);
			_computed = BenchData.Table(BenchRequests.ComputedTable);
		}

		[Benchmark]
		public Expression QuerySimple() => _shaper.Query(_source, _simple).Expression;

		[Benchmark]
		public Expression QueryFull() => _shaper.Query(_source, _full).Expression;

		[Benchmark]
		public object TableGrouped() => _shaper.QueryTable(_source, _grouped);

		[Benchmark]
		public object TableComputed() => _shaper.QueryTable(_source, _computed);

		[Benchmark]
		public void ValidateFull() => _shaper.Validate(_source, _full);

		[Benchmark]
		public void ValidateGrouped() => _shaper.Validate(_source, _grouped);
	}

	[MemoryDiagnoser]
	public class DescribeBenchmarks
	{
		private IQueryShaper _shaper = null!;

		[GlobalSetup]
		public void Setup() => _shaper = BenchData.Shaper();

		[Benchmark]
		public object DescribeFields() => _shaper.DescribeFields<Order>();

		[Benchmark]
		public object DescribeSources() => _shaper.DescribeSources();

		[Benchmark]
		public object CompleteMember() => _shaper.Complete<Order>("Customer.Co");

		[Benchmark]
		public object CompleteFunction() => _shaper.Complete<Order>("Total|Ro");

		[Benchmark]
		public object CompleteAll() => _shaper.Complete<Order>("");
	}
}
