using System.Linq.Expressions;
using BenchmarkDotNet.Attributes;
using Steverzag.PropertySelectors;

namespace ExpDataWorker.Benchmark.Baseline
{
	[MemoryDiagnoser]
	public class SelectorBenchmarks
	{
		private static readonly ParameterExpression Root = Expression.Parameter(typeof(Order), "o");

		[Params(
			"Total",
			"Customer.Country",
			"Total|Round(2)",
			"(Total - Discount|Coalesce(0)) * 1.21",
			"Lines.Quantity|Sum()",
			"Lines|OrderBy(UnitPrice)|First()|Sku",
			"Total > 100 && Tags|Count() > 0 || Customer.Email == null",
			"Today()|DiffDays(CreatedAt)")]
		public string Selector { get; set; } = "";

		[Benchmark]
		public PropertySelector<Order> Parse() => Selector;

		[Benchmark]
		public Expression ParseAndBuild()
		{
			PropertySelector<Order> selector = Selector;
			return selector.PropertyAccess(Root);
		}
	}
}
