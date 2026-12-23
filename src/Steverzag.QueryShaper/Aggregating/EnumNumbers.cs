using System.Linq.Expressions;
using System.Reflection;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// Reads a number computed from an enum's (<c>Status|ToInt() * 10</c>) as a number. EF Core gives the arithmetic the enum's own
	/// mapping, so boxed in a table's row it would be read as the enum: <c>Won</c> for 3.
	/// </summary>
	internal static class EnumNumbers
	{
		private static readonly MethodInfo KeepMethod = typeof(EnumNumbers).GetMethod(nameof(Keep), BindingFlags.NonPublic | BindingFlags.Static)!;

		// Runs after the read, so the provider reads its argument as a T. The SQL doesn't change.
		private static T Keep<T>(T value) => value;

		/// <param name="value">A value of the table's last projection, before it's boxed.</param>
		/// <param name="keys">The group's keys, by index, that are such numbers.</param>
		public static Expression Read(Expression value, IReadOnlySet<int>? keys = null)
			=> IsFromEnum(value, keys) ? Expression.Call(KeepMethod.MakeGenericMethod(value.Type), value) : value;

		public static bool IsFromEnum(Expression value, IReadOnlySet<int>? keys = null)
		{
			if (!IsNumber(value.Type))
				return false;

			var finder = new Finder(keys);
			finder.Visit(value);
			return finder.Found;
		}

		private static bool IsNumber(Type type)
			=> (Nullable.GetUnderlyingType(type) ?? type) is { IsEnum: false } underlying && Type.GetTypeCode(underlying) is >= TypeCode.SByte and <= TypeCode.Decimal;

		private static bool IsEnum(Type type) => (Nullable.GetUnderlyingType(type) ?? type).IsEnum;

		private sealed class Finder(IReadOnlySet<int>? keys) : ExpressionVisitor
		{
			public bool Found { get; private set; }

			protected override Expression VisitUnary(UnaryExpression node)
			{
				Found |= node.NodeType is ExpressionType.Convert or ExpressionType.ConvertChecked && IsEnum(node.Operand.Type) && IsNumber(node.Type);
				return base.VisitUnary(node);
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				Found |= keys is { Count: > 0 } && node.Member.DeclaringType == typeof(GroupByKeys) && keys.Any(k => node.Member.Name == "GroupKey" + k);
				return base.VisitMember(node);
			}
		}
	}
}
