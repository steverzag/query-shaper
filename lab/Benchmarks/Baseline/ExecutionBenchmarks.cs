using BenchmarkDotNet.Attributes;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;

namespace ExpDataWorker.Benchmark.Baseline
{
	[MemoryDiagnoser]
	public class ExecutionBenchmarks
	{
		private IQueryShaper _shaper = null!;
		private IQueryShaper _blending = null!;
		private IQueryable<Order> _source = null!;
		private QueryRequest _full = null!;
		private TableRequest _grouped = null!;
		private TableRequest _computed = null!;
		private TableRequest _inMemory = null!;
		private TableRequest _rowSet = null!;
		private TableRequest _blend = null!;

		[Params(1_000, 10_000)]
		public int Rows { get; set; }

		[GlobalSetup]
		public void Setup()
		{
			var orders = BenchData.Orders(Rows);
			_source = orders.AsQueryable();
			var context = new BenchContext(_source, new Dictionary<string, RowSet> { ["budgets"] = BenchData.Budgets(Rows) });
			_shaper = BenchData.Shaper().WithContext(context);
			_blending = BenchData.Shaper(o => o.MaxBlendSides = 2).WithContext(context);
			_full = BenchData.Query(BenchRequests.FullQuery);
			_grouped = BenchData.Table(BenchRequests.GroupedTable);
			_computed = BenchData.Table(BenchRequests.ComputedTable);
			_inMemory = BenchData.Table(BenchRequests.InMemoryTable);
			_rowSet = BenchData.Table(BenchRequests.RowSetTable);
			_blend = BenchData.Table(BenchRequests.BlendTable);
		}

		[Benchmark]
		public object PageFull() => _shaper.Page(_source, _full);

		[Benchmark]
		public object TableGrouped() => _shaper.Table(_source, _grouped);

		[Benchmark]
		public object TableComputed() => _shaper.Table(_source, _computed);

		[Benchmark]
		public object TableInMemory() => _shaper.Table(_source, _inMemory);

		[Benchmark]
		public Task<TablePage> TableRowSet() => _shaper.TableAsync(_rowSet);

		[Benchmark]
		public Task<TablePage> TableBlend() => _blending.TableAsync(_blend);
	}
}
