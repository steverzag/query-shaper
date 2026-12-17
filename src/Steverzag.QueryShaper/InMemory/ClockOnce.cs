using System.Linq.Expressions;

namespace Steverzag.QueryShaper
{
	// Rows in memory would read the clock once per row: this reads it once for the whole query.
	internal sealed class ClockOnce : ExpressionVisitor
	{
		private readonly DateTimeOffset _now = DateTimeOffset.Now;

		internal static IQueryable<object?[]> Read(IQueryable<object?[]> rows)
		{
			if (rows.Provider is not EnumerableQuery)
				return rows;

			var expression = new ClockOnce().Visit(rows.Expression);
			return expression == rows.Expression ? rows : rows.Provider.CreateQuery<object?[]>(expression);
		}

		internal static bool IsClock(MemberExpression node)
			=> node.Expression is null
				&& (node.Member.DeclaringType == typeof(DateTime) || node.Member.DeclaringType == typeof(DateTimeOffset))
				&& node.Member.Name is nameof(DateTime.Now) or nameof(DateTime.UtcNow) or nameof(DateTime.Today);

		protected override Expression VisitMember(MemberExpression node)
		{
			if (!IsClock(node))
				return base.VisitMember(node);

			var offset = node.Type == typeof(DateTimeOffset);
			object value = node.Member.Name switch
			{
				nameof(DateTime.UtcNow) => offset ? (object)_now.ToUniversalTime() : _now.UtcDateTime,
				nameof(DateTime.Today) => _now.LocalDateTime.Date,
				_ => offset ? (object)_now : _now.LocalDateTime,
			};
			return Expression.Constant(value, node.Type);
		}
	}
}
