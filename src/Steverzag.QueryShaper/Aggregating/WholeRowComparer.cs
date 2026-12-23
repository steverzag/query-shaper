using System.Linq.Expressions;
using System.Reflection;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal static class WholeRowComparer
	{
		public static object For(Type row)
		{
			if (row == typeof(TextRow))
				return TextRows.Instance;
			if (row == typeof(UnionRow))
				return UnionRows.Instance;
			return WholeRows.Is(row) && Nullable.GetUnderlyingType(row) is null
				? Activator.CreateInstance(typeof(Pairs<,,>).MakeGenericType([row, .. row.GetGenericArguments()]))!
				: typeof(EqualityComparer<>).MakeGenericType(row).GetProperty(nameof(EqualityComparer<object>.Default))!.GetValue(null)!;
		}

		private sealed class TextRows : IEqualityComparer<TextRow>
		{
			public static readonly TextRows Instance = new();

			public bool Equals(TextRow? x, TextRow? y)
			{
				if (x is null || y is null)
					return ReferenceEquals(x, y);
				for (var i = 0; i < TextRow.SlotsPerType; i++)
				{
					if (x.Slot(i) != y.Slot(i))
						return false;
				}
				return true;
			}

			public int GetHashCode(TextRow row)
			{
				var hash = new HashCode();
				for (var i = 0; i < TextRow.SlotsPerType; i++)
					hash.Add(row.Slot(i));
				return hash.ToHashCode();
			}
		}

		private sealed class UnionRows : IEqualityComparer<UnionRow>
		{
			public static readonly UnionRows Instance = new();

			private readonly Func<UnionRow, UnionRow, bool> _equals;
			private readonly Func<UnionRow, int> _hash;

			private UnionRows()
			{
				var (x, y) = (Expression.Parameter(typeof(UnionRow), "x"), Expression.Parameter(typeof(UnionRow), "y"));
				Expression equal = Expression.Constant(true);
				Expression hash = Expression.Constant(17);
				foreach (var slot in typeof(UnionRow).GetProperties(BindingFlags.Public | BindingFlags.Instance)
					.Where(p => p.Name != nameof(UnionRow.Branch) && !p.Name.StartsWith("Key", StringComparison.Ordinal)))
				{
					var type = typeof(EqualityComparer<>).MakeGenericType(slot.PropertyType);
					var comparer = Expression.Constant(type.GetProperty(nameof(EqualityComparer<object>.Default))!.GetValue(null), type);
					equal = Expression.AndAlso(equal, Expression.Call(comparer, type.GetMethod(nameof(Equals), [slot.PropertyType, slot.PropertyType])!, Expression.Property(x, slot), Expression.Property(y, slot)));
					hash = Expression.Add(Expression.Multiply(hash, Expression.Constant(31)),
						Expression.Call(comparer, type.GetMethod(nameof(GetHashCode), [slot.PropertyType])!, Expression.Property(x, slot)));
				}
				_equals = Expression.Lambda<Func<UnionRow, UnionRow, bool>>(equal, x, y).Compile();
				_hash = Expression.Lambda<Func<UnionRow, int>>(hash, x).Compile();
			}

			public bool Equals(UnionRow? x, UnionRow? y) => x is null || y is null ? ReferenceEquals(x, y) : _equals(x, y);

			public int GetHashCode(UnionRow row) => _hash(row);
		}

		private sealed class Pairs<TPair, TLeft, TRight> : IEqualityComparer<TPair>
		{
			private static readonly Func<TPair, TLeft?> Left = Side<TLeft>("Left");
			private static readonly Func<TPair, TRight?> Right = Side<TRight>("Right");
			private readonly IEqualityComparer<TLeft> _left = (IEqualityComparer<TLeft>)For(typeof(TLeft));
			private readonly IEqualityComparer<TRight> _right = (IEqualityComparer<TRight>)For(typeof(TRight));

			private static Func<TPair, TSide?> Side<TSide>(string name)
			{
				var pair = Expression.Parameter(typeof(TPair), "pair");
				return Expression.Lambda<Func<TPair, TSide?>>(Expression.Property(pair, name), pair).Compile();
			}

			public bool Equals(TPair? x, TPair? y) => x is null || y is null ? x is null && y is null : _left.Equals(Left(x), Left(y)) && _right.Equals(Right(x), Right(y));

			public int GetHashCode(TPair pair)
				=> HashCode.Combine(Left(pair) is { } left ? _left.GetHashCode(left) : 0, Right(pair) is { } right ? _right.GetHashCode(right) : 0);
		}
	}
}
