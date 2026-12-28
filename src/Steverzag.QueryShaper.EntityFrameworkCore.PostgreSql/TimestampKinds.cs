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

		// EF sends DateTimeOffset.DateTime as a timestamp in some places and as a timestamptz in others, and casts the timestamp
		// back in the session's time zone, so no kind of value fits them all and some values move. UtcDateTime is the same moment,
		// always a timestamptz. Npgsql refuses to mix the two, so it stays next to a timestamp. EF reads UtcDateTime back as the
		// DateTimeOffset, unless it passes through a DateTime?.
		public Expression Comparable(Expression field) => new ClockTimes(this).Rewrite(field);

		private sealed class ClockTimes(TimestampKinds kinds) : ExpressionVisitor
		{
			private bool _found;
			private bool _mixed;

			public Expression Rewrite(Expression field)
			{
				var rewritten = Visit(field);
				if (!_found || _mixed)
					return field;
				return rewritten.Type == typeof(DateTime) ? Expression.Convert(Expression.Convert(rewritten, typeof(DateTime?)), typeof(DateTime)) : Expression.Convert(rewritten, typeof(DateTime?));
			}

			protected override Expression VisitMember(MemberExpression node)
			{
				if (node.Member.DeclaringType == typeof(DateTimeOffset) && node.Member.Name is nameof(DateTimeOffset.DateTime) or nameof(DateTimeOffset.UtcDateTime))
				{
					_found = true;
					return Expression.Property(Visit(node.Expression)!, nameof(DateTimeOffset.UtcDateTime));
				}
				if (SpecifiedKind.Sent(node) is { } sent)
				{
					_mixed |= sent.Kind != DateTimeKind.Utc;
					return node;
				}
				if (IsDateTime(node.Type) && Nullable.GetUnderlyingType(node.Member.DeclaringType!) is null)
					_mixed |= kinds.OfMember(node) is not DateTimeKind.Utc;
				return base.VisitMember(node);
			}

			protected override Expression VisitMethodCall(MethodCallExpression node)
			{
				if (SpecifiedKind.Of(node) is { } kind)
				{
					_found = true;
					return kind == DateTimeKind.Utc ? node : Visit(node.Arguments[0]);
				}
				// Adding months to a timestamptz depends on the session's time zone: only the result is made UTC.
				if (node.Object is { } date && node.Method.DeclaringType == typeof(DateTime) && node.Type == typeof(DateTime) && kinds.Of(date) is DateTimeKind.Unspecified)
				{
					Visit(date);
					return SpecifiedKind.As(DateTimeKind.Utc, node);
				}
				return base.VisitMethodCall(node);
			}

			protected override Expression VisitConstant(ConstantExpression node)
			{
				_mixed |= node.Value is DateTime { Kind: not DateTimeKind.Utc };
				return node;
			}
		}

		private static bool IsDateTime(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(DateTime);

		public DateTimeKind? Of(Expression field) => field switch
		{
			UnaryExpression { NodeType: ExpressionType.Convert } convert => Of(convert.Operand),
			ConditionalExpression choice => Of(choice.IfTrue) ?? Of(choice.IfFalse),
			BinaryExpression { NodeType: ExpressionType.Coalesce } coalesce => Of(coalesce.Left) ?? Of(coalesce.Right),
			MemberExpression member => OfMember(member),
			MethodCallExpression call when SpecifiedKind.Of(call) is { } kind => kind,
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
				{
					// Max over the dates of a Select: its own lambda only passes them on.
					if (Of(lambda.Body) is { } kind)
						return kind;
				}
			}
			return call.Arguments[0] is MethodCallExpression source ? Of(source) : null;
		}
	}
}
