using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Tests.Configuration;
using Steverzag.QueryShaper.Linq;
using Steverzag.QueryShaper.Tests.Infrastructure;

namespace Steverzag.QueryShaper.Tests.Filtering
{
	public abstract class FilterTestBase(SqliteDatabaseFixture database) : DatabaseTestBase(database)
	{
		/// <summary>
		/// Applies a single <see cref="FilterNode"/> to the products and runs it on SQLite.
		/// Returns the matching ids in ascending order.
		/// </summary>
		protected int[] FilterIds(string field, FilterCondition condition, FilterValue? value = null)
			=> FilterIds([Node(field, condition, value)]);

		protected int[] FilterIds(IEnumerable<FilterNode> filters)
		{
			using var context = Database.CreateContext();
			return context.Products
				.Where(filters)
				.OrderBy(p => p.Id)
				.Select(p => p.Id)
				.ToArray();
		}

		private static readonly IQueryShaper SqliteShaper = new ServiceCollection()
			.AddQueryShaper<ProductSearchAndMapConfiguration>(o => o.QueryPreset = SqlitePresets.Default)
			.BuildServiceProvider()
			.GetRequiredService<IQueryShaper>();

		/// <summary>As <see cref="FilterIds(string, FilterCondition, FilterValue?)"/>, through a shaper with the SQLite preset.</summary>
		protected int[] PresetFilterIds(string field, FilterCondition condition, FilterValue? value = null)
		{
			using var context = Database.CreateContext();
			return SqliteShaper.Filter(context.Products, [Node(field, condition, value)])
				.OrderBy(p => p.Id)
				.Select(p => p.Id)
				.ToArray();
		}

		/// <summary>The SQL of one filter, through a shaper with the SQLite preset.</summary>
		protected string PresetSql(string field, FilterCondition condition, FilterValue? value = null)
		{
			using var context = Database.CreateContext();
			return SqliteShaper.Filter(context.Products, [Node(field, condition, value)]).ToQueryString();
		}

		protected static ConditionNode Node(string field, FilterCondition condition, FilterValue? value = null) => new()
		{
			Field = field,
			Condition = condition,
			Value = value,
		};

		/// <summary>
		/// Converts a theory-data value into a <see cref="FilterValue"/>. Theory data must stay
		/// serializable, so the conversion happens here and not in the data.
		/// </summary>
		protected static FilterValue ToValue(object value) => value switch
		{
			bool v => v,
			byte v => v,
			short v => v,
			int v => v,
			long v => v,
			float v => v,
			double v => v,
			decimal v => v,
			string v => v,
			Guid v => v,
			DateTime v => v,
			DateOnly v => v,
			TimeOnly v => v,
			List<object> v => v,
			_ => throw new ArgumentException($"No FilterValue conversion for {value.GetType().Name}", nameof(value)),
		};
	}
}
