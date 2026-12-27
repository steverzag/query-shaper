using System.Globalization;
using System.Reflection;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper.EntityFrameworkCore.Specification.Tests.Infrastructure
{
	/// <summary>
	/// Filters one column with one value condition through the library's filter builder, once per distinct seeded value, and
	/// checks the database returns the rows the same filter returns in memory.
	/// </summary>
	public static class ConditionProbe
	{
		public static readonly FilterCondition[] ValueConditions =
		[
			FilterCondition.Equals, FilterCondition.NotEquals,
			FilterCondition.GreaterThan, FilterCondition.GreaterThanOrEqual, FilterCondition.LessThan, FilterCondition.LessThanOrEqual,
			FilterCondition.In, FilterCondition.NotIn,
		];

		public sealed record Column(Type Entity, PropertyInfo Property)
		{
			public Type Type => Nullable.GetUnderlyingType(Property.PropertyType) ?? Property.PropertyType;

			public override string ToString() => $"{Entity.Name}.{Property.Name}";
		}

		public static IEnumerable<Column> Columns()
			=> new[] { typeof(Scalar), typeof(Moment) }
				.SelectMany(e => e.GetProperties().Where(p => p.Name != "Id").Select(p => new Column(e, p)));

		public static IEnumerable<FilterCondition> ConditionsFor(Column column)
			=> FilterConditions.For(column.Property.PropertyType).Intersect(ValueConditions);

		/// <summary>Filters <paramref name="column"/> with <paramref name="condition"/> on <paramref name="fixture"/>'s database and in memory, and compares the rows.</summary>
		/// <param name="fixture">The database.</param>
		/// <param name="column">The column filtered.</param>
		/// <param name="condition">The condition.</param>
		/// <param name="shaper">Filters the database query through <see cref="IQueryShaper.Filter{T}"/>; <see langword="null"/> for the plain extension.</param>
		public static ProbeResult Run(ProviderFixture fixture, Column column, FilterCondition condition, IQueryShaper? shaper = null)
			=> column.Entity == typeof(Scalar)
				? Run(fixture.Scalars, c => c.Scalars, s => s.Id, fixture, column, condition, shaper)
				: Run(fixture.Rows, c => c.Moments, m => m.Id, fixture, column, condition, shaper);

		private static ProbeResult Run<T>(
			List<T> rows, Func<MomentContext, IQueryable<T>> set, Func<T, int> id,
			ProviderFixture fixture, Column column, FilterCondition condition, IQueryShaper? shaper)
			where T : class
		{
			var label = $"{column} {condition}";
			var values = rows.Select(r => column.Property.GetValue(r)).Where(v => v is not null).Distinct().Take(4).ToList();
			try
			{
				using var context = fixture.CreateContext();
				for (var i = 0; i < values.Count; i++)
				{
					var value = condition is FilterCondition.In or FilterCondition.NotIn
						? (FilterValue)new List<object>([ListValue(values[i]!), ListValue(values[(i + 1) % values.Count]!)])
						: ToFilterValue(values[i]!, column.Type);
					IReadOnlyList<FilterNode> filters = [new ConditionNode { Field = column.Property.Name, Condition = condition, Value = value }];

					var expected = rows.AsQueryable().Where(filters).Select(id).Order().ToList();
					var query = shaper is null ? set(context).Where(filters) : shaper.Filter(set(context), filters);
					var actual = query.AsEnumerable().Select(id).Order().ToList();
					if (!actual.SequenceEqual(expected))
						return new(label, ProbeOutcome.WrongRows, $"vs {values[i]}: expected [{string.Join(",", expected)}], got [{string.Join(",", actual)}]");
				}

				return new(label, ProbeOutcome.Ok);
			}
			catch (InvalidOperationException ex) when (ex.Message.Contains("could not be translated"))
			{
				return new(label, ProbeOutcome.NotTranslated);
			}
			catch (Exception ex)
			{
				var end = ex.Message.IndexOfAny(['\r', '\n']);
				return new(label, ProbeOutcome.Error, $"{ex.GetType().Name}: {(end < 0 ? ex.Message : ex.Message[..end])}");
			}
		}

		// The same instant, but not at the offset it's stored at: a client doesn't know that one, and a database that compares the text misses it.
		private static object ListValue(object value) => value is DateTimeOffset at ? at.ToUniversalTime() : value;

		private static FilterValue ToFilterValue(object value, Type type)
		{
			var conversion = typeof(FilterValue).GetMethods(BindingFlags.Public | BindingFlags.Static)
				.SingleOrDefault(m => m.Name == "op_Implicit" && m.ReturnType == typeof(FilterValue) && m.GetParameters()[0].ParameterType == type);
			return conversion is null
				? Convert.ToString(value, CultureInfo.InvariantCulture)!
				: (FilterValue)conversion.Invoke(null, [value])!;
		}
	}
}
