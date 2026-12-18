using System.Buffers.Text;
using System.Linq.Expressions;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper
{
	internal sealed class Keyset<T>
	{
		private const string InvalidCursor = "This isn't a cursor this endpoint returned. Send a page's 'nextCursor' as it came, or leave 'after' out for the first page.";

		private static readonly System.Reflection.MethodInfo StringCompare = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;

		private readonly ParameterExpression _parameter = Expression.Parameter(typeof(T), "p");
		private readonly IReadOnlyList<(Expression Value, OrderDirection Direction)> _order;

		public Keyset(IReadOnlyList<OrderParameters<T>> order, NullsPosition nulls, string? variables = null)
			: this(null, order.Select(o => (o.Field.ToString(), o.Direction)).ToList(), nulls, variables)
		{
			var parameter = _parameter;
			_order = [.. order.Select(o => (ParameterHolder.Comparable(SelectorExpressions.CreateMemberAccess(parameter, o.Field)), o.Direction))];
			Types = [.. Keys(_parameter).Select(k => k.Key.Type)];
		}

		public Keyset(ParameterExpression parameter, IReadOnlyList<(Expression Value, OrderDirection Direction, string Name)> order, NullsPosition nulls, string? variables = null)
			: this(parameter, order.Select(o => (o.Name, o.Direction)).ToList(), nulls, variables)
		{
			_order = [.. order.Select(o => (ParameterHolder.Comparable(o.Value), o.Direction))];
			Types = [.. Keys(_parameter).Select(k => k.Key.Type)];
		}

		private Keyset(ParameterExpression? parameter, IReadOnlyList<(string Name, OrderDirection Direction)> names, NullsPosition nulls, string? variables)
		{
			_parameter = parameter ?? _parameter;
			_order = [];
			Types = [];
			Nulls = nulls;
			Fingerprint = Hash(string.Join("\n", names.Select(o => $"{o.Name}:{o.Direction}")) + "\n" + nulls + (variables is null ? "" : "\n" + variables));
		}

		public NullsPosition Nulls { get; }

		public IReadOnlyList<Type> Types { get; }

		public string Fingerprint { get; }

		public List<(Expression Key, bool Descending)> Keys(ParameterExpression parameter)
		{
			var swap = new InMemorySplit.Replacer(new Dictionary<ParameterExpression, Expression> { [_parameter] = parameter });
			return [.. _order.SelectMany(o => OrderKeys.For(swap.Visit(o.Value), o.Direction, Nulls))];
		}

		public IQueryable<T> Sort(IQueryable<T> query)
		{
			var keys = Keys(_parameter);
			for (var i = 0; i < keys.Count; i++)
			{
				var (key, descending) = keys[i];
				var method = (i == 0 ? "OrderBy" : "ThenBy") + (descending ? "Descending" : "");
				var call = Expression.Call(typeof(Queryable), method, [typeof(T), key.Type], query.Expression, Expression.Quote(Expression.Lambda(key, _parameter)));
				query = query.Provider.CreateQuery<T>(call);
			}
			return query;
		}

		public Expression<Func<T, bool>> After(IReadOnlyList<object?> values)
		{
			var parameter = Expression.Parameter(typeof(T), "p");
			var keys = Keys(parameter);
			Expression? any = null;
			Expression? equalSoFar = null;
			for (var i = 0; i < keys.Count; i++)
			{
				var (key, descending) = keys[i];
				var beyond = Beyond(key, descending, values[i], orEqual: false);
				if (beyond is not ConstantExpression { Value: false })
				{
					var term = equalSoFar is null ? beyond : Expression.AndAlso(equalSoFar, beyond);
					any = any is null ? term : Expression.OrElse(any, term);
				}
				var equal = Expression.Equal(key, Value(values[i], key));
				equalSoFar = equalSoFar is null ? equal : Expression.AndAlso(equalSoFar, equal);
			}

			var body = any ?? Expression.Constant(false);
			if (keys.Count > 1 && values[0] is not null && !IsBool(keys[0].Key.Type))
			{
				body = Expression.AndAlso(Beyond(keys[0].Key, keys[0].Descending, values[0], orEqual: true), body);
			}
			return Expression.Lambda<Func<T, bool>>(body, parameter);
		}

		public string Write(IReadOnlyList<object?> values)
		{
			using var stream = new MemoryStream();
			using (var writer = new Utf8JsonWriter(stream))
			{
				writer.WriteStartObject();
				writer.WriteString("o", Fingerprint);
				writer.WriteStartArray("k");
				for (var i = 0; i < Types.Count; i++)
				{
					JsonSerializer.Serialize(writer, Written(values[i], Types[i]), Types[i]);
				}
				writer.WriteEndArray();
				writer.WriteEndObject();
			}
			return Base64Url.EncodeToString(stream.ToArray());
		}

		// A provider can read a DateTime computed from a DateTimeOffset as the DateTimeOffset it comes from.
		private static object? Written(object? value, Type type)
			=> value is DateTimeOffset moment && (Nullable.GetUnderlyingType(type) ?? type) == typeof(DateTime) ? moment.UtcDateTime : value;

		public IReadOnlyList<object?> Read(string cursor)
		{
			JsonDocument document;
			try
			{
				document = JsonDocument.Parse(Base64Url.DecodeFromChars(cursor));
			}
			catch (Exception ex) when (ex is FormatException or JsonException)
			{
				throw new QueryRequestException("", InvalidCursor, ex);
			}

			using (document)
			{
				var root = document.RootElement;
				if (root.ValueKind != JsonValueKind.Object
					|| !root.TryGetProperty("o", out var fingerprint) || fingerprint.ValueKind != JsonValueKind.String
					|| !root.TryGetProperty("k", out var keys) || keys.ValueKind != JsonValueKind.Array)
				{
					throw new QueryRequestException("", InvalidCursor);
				}
				if (fingerprint.GetString() != Fingerprint)
				{
					throw new QueryRequestException("", "The cursor was made for a different order. Send the order it was made with, or leave 'after' out to start again.");
				}
				if (keys.GetArrayLength() != Types.Count)
				{
					throw new QueryRequestException("", InvalidCursor);
				}

				var values = new object?[Types.Count];
				var index = 0;
				foreach (var key in keys.EnumerateArray())
				{
					try
					{
						values[index] = key.Deserialize(Types[index]);
					}
					catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException or FormatException)
					{
						throw new QueryRequestException("", InvalidCursor, ex);
					}
					if (values[index] is null && Types[index].IsValueType && Nullable.GetUnderlyingType(Types[index]) is null)
					{
						throw new QueryRequestException("", InvalidCursor);
					}
					index++;
				}
				return values;
			}
		}

		public static string? Problem(Type type)
			=> (Nullable.GetUnderlyingType(type) ?? type) == typeof(byte[]) ? "binary values can't be compared to find where the next page starts." : null;

		private static Expression Beyond(Expression key, bool descending, object? value, bool orEqual)
		{
			if (value is null)
			{
				return orEqual ? Expression.Equal(key, Expression.Constant(null, key.Type)) : Expression.Constant(false);
			}
			if (IsBool(key.Type))
			{
				var flag = (bool)value;
				var later = Expression.Equal(key, Expression.Constant(!descending, key.Type));
				var after = flag == descending ? later : (Expression)Expression.Constant(false);
				return orEqual ? Expression.OrElse(after, Expression.Equal(key, Expression.Constant(flag, key.Type))) : after;
			}

			var kind = (descending, orEqual) switch
			{
				(false, false) => ExpressionType.GreaterThan,
				(false, true) => ExpressionType.GreaterThanOrEqual,
				(true, false) => ExpressionType.LessThan,
				(true, true) => ExpressionType.LessThanOrEqual,
			};
			return Compare(key, Value(value, key), kind);
		}

		private static Expression Compare(Expression key, Expression value, ExpressionType kind)
		{
			var type = Nullable.GetUnderlyingType(key.Type) ?? key.Type;
			if (type == typeof(string))
			{
				return Expression.MakeBinary(kind, Expression.Call(StringCompare, key, value), Expression.Constant(0));
			}
			if (type.IsEnum)
			{
				var number = Enum.GetUnderlyingType(type);
				var target = key.Type == type ? number : typeof(Nullable<>).MakeGenericType(number);
				return Expression.MakeBinary(kind, Expression.Convert(key, target), Expression.Convert(value, target));
			}
			if (HasOperators(type))
			{
				return Expression.MakeBinary(kind, key, value);
			}

			var compareTo = type.GetMethod(nameof(IComparable.CompareTo), [type])
				?? throw new InvalidOperationException($"{TypeDisplay.Name(type)} values can't be compared to page by cursor.");
			var left = key.Type == type ? key : Expression.Convert(key, type);
			var right = value.Type == type ? value : Expression.Convert(value, type);
			return Expression.MakeBinary(kind, Expression.Call(left, compareTo, right), Expression.Constant(0));
		}

		private static bool HasOperators(Type type)
			=> (type.IsPrimitive && type != typeof(char) && type != typeof(bool) && type != typeof(IntPtr) && type != typeof(UIntPtr))
				|| type.GetMethod("op_GreaterThan", [type, type]) is not null;

		private static bool IsBool(Type type) => (Nullable.GetUnderlyingType(type) ?? type) == typeof(bool);

		private static Expression Value(object? value, Expression key)
			=> value is null || IsBool(key.Type) ? Expression.Constant(value, key.Type)
				: ParameterHolder.Parameter(value is DateTime { Kind: DateTimeKind.Unspecified } date ? ParameterHolder.For(key, date) : value, key.Type);

		private static string Hash(string text)
			=> Base64Url.EncodeToString(SHA256.HashData(Encoding.UTF8.GetBytes(text)).AsSpan(0, 9));
	}
}
