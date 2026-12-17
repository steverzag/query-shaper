using System.Linq.Expressions;
using System.Reflection;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Steverzag.QueryShaper.EntityFrameworkCore
{
	// Npgsql compares a timestamptz only with a UTC DateTime, and a timestamp only with one of no kind.
	internal sealed class TimestampKinds : IDateTimeKinds
	{
		public static readonly TimestampKinds NoModel = new([]);

		private readonly Dictionary<(Type, string), DateTimeKind> _columns;

		private TimestampKinds(Dictionary<(Type, string), DateTimeKind> columns) => _columns = columns;

		public IDateTimeKinds With(IModel model)
		{
			var columns = new Dictionary<(Type, string), DateTimeKind>(_columns);
			foreach (var entityType in model.GetEntityTypes())
				Add(entityType, columns);
			return new TimestampKinds(columns);
		}

		private static void Add(ITypeBase type, Dictionary<(Type, string), DateTimeKind> columns)
		{
			foreach (var property in type.GetProperties())
			{
				if ((Nullable.GetUnderlyingType(property.ClrType) ?? property.ClrType) == typeof(DateTime) && property.GetValueConverter() is null
					&& KindOf(property.GetColumnType()) is { } kind)
					columns[(type.ClrType, property.Name)] = kind;
			}
			foreach (var complex in type.GetComplexProperties())
				Add(complex.ComplexType, columns);
		}

		private static DateTimeKind? KindOf(string storeType)
			=> !storeType.StartsWith("timestamp", StringComparison.OrdinalIgnoreCase) ? null
				: storeType.StartsWith("timestamptz", StringComparison.OrdinalIgnoreCase) || storeType.EndsWith(" with time zone", StringComparison.OrdinalIgnoreCase)
					? DateTimeKind.Utc
					: DateTimeKind.Unspecified;

		public DateTimeKind? Of(Expression field) => field switch
		{
			UnaryExpression { NodeType: ExpressionType.Convert } convert => Of(convert.Operand),
			ConditionalExpression choice => Of(choice.IfTrue) ?? Of(choice.IfFalse),
			BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => Of(coalesce.Left) ?? Of(coalesce.Right),
			MemberExpression member => OfMember(member),
			MethodCallExpression { Object: { } date } call when call.Method.DeclaringType == typeof(DateTime) => Of(date),
			MethodCallExpression { Object: null } call when call.Method.DeclaringType == typeof(Enumerable) => OfElements(call),
			_ => null,
		};

		private DateTimeKind? OfMember(MemberExpression member)
		{
			if (member.Member.DeclaringType is not { } declaring)
				return null;
			if (declaring == typeof(DateTimeOffset))
				return member.Member.Name == nameof(DateTimeOffset.UtcDateTime) ? DateTimeKind.Utc : DateTimeKind.Unspecified;
			if (declaring == typeof(DateTime))
				return member.Expression is { } date ? Of(date)
					: member.Member.Name == nameof(DateTime.UtcNow) ? DateTimeKind.Utc : DateTimeKind.Unspecified;
			if (member.Expression is not { } owner)
				return null;
			if (Nullable.GetUnderlyingType(declaring) is not null)
				return Of(owner);
			return _columns.TryGetValue((owner.Type, member.Member.Name), out var kind) || _columns.TryGetValue((declaring, member.Member.Name), out kind) ? kind : null;
		}

		// Max, First and the like give a date of the rows they read: the kind of the selector that picked it.
		private DateTimeKind? OfElements(MethodCallExpression call)
		{
			foreach (var argument in call.Arguments.Skip(1))
			{
				if (argument is LambdaExpression lambda && (Nullable.GetUnderlyingType(lambda.ReturnType) ?? lambda.ReturnType) == typeof(DateTime)
					&& call.Method.Name is nameof(Enumerable.Select) or nameof(Enumerable.Min) or nameof(Enumerable.Max))
					return Of(lambda.Body);
			}
			return call.Arguments[0] is MethodCallExpression source ? Of(source) : null;
		}
	}
}
