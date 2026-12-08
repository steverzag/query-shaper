using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;
using MemberFilter = Steverzag.PropertySelectors.MemberFilter;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private static readonly HashSet<string> AliasKeywords = new(StringComparer.OrdinalIgnoreCase) { "true", "false", "null" };

		private sealed record JoinSide(string? Alias, string Relation, IReadOnlyList<string> Path, Type Type, IReadOnlyList<OrderParameters>? Key, string KeyPath, JoinKind Kind = JoinKind.Inner)
		{
			public string PathText => string.Join('.', Path);
		}

		private sealed class JoinedRows(IQueryable rows, IReadOnlyList<JoinSide> sides, JoinAliases aliases)
		{
			public IQueryable Rows { get; } = rows;

			public JoinAliases Aliases { get; } = aliases;

			public IReadOnlyList<JoinSide> Sides { get; } = sides;

			public IReadOnlyList<OrderParameters>? Keys(bool required)
			{
				var keys = new List<OrderParameters>();
				foreach (var side in Sides)
				{
					if (side.Key is null)
					{
						if (!required)
							return null;
						throw new QueryRequestException(side.KeyPath, side.Alias is null
							? $"The source '{side.Relation}' has no key to order its joined rows by, so they can't be read row by row. Group them with 'groupBy'."
							: $"'{side.Relation}' has no key to order the joined rows by, so they can't be read row by row. Group them with 'groupBy'.");
					}
					keys.AddRange(side.Key.Select(k => new OrderParameters(JoinAliases.Prefix(k.Field, side.PathText), k.Direction)));
				}
				return keys;
			}
		}

		private TableQuery QueryJoined<T>(IQueryable<T> source, string sourceName, TableRequest request, IReadOnlyList<TableJoin> joins, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool stableOrder)
		{
			var rows = Within("search", () => Search(source, request.Search));
			var joined = JoinRows(rows, sourceName, joins, DataSourcePath + ".join", DataSourcePath + ".source", fallbackOrder);
			var tieBreaker = joined.Keys(required: stableOrder && request.GroupBy.Count == 0);
			var rewritten = joined.Aliases.Rewrite(request);

			TableQuery table;
			try
			{
				table = RowDispatch.Use(joined.Rows, new JoinedTable(ForJoins(), rewritten, tieBreaker, stableOrder));
			}
			catch (QueryRequestException ex)
			{
				throw joined.Aliases.Unalias(ex);
			}

			string[] names = [.. request.GroupBy, .. request.Columns];
			return names.Length == table.Columns.Count
				? table.WithColumns([.. table.Columns.Select((c, i) => c with { Selector = names[i] })])
				: table;
		}

		private sealed class JoinedTable(DefaultQueryShaper shaper, TableRequest request, IReadOnlyList<OrderParameters>? tieBreaker, bool stableOrder) : ISourceUser<TableQuery>
		{
			public TableQuery Use<T>(IQueryable<T> source) => shaper.QueryTable(source, request, tieBreaker, stableOrder);
		}

		private DefaultQueryShaper ForJoins()
		{
			if (_unboundFilter.IsAll)
			{
				return this;
			}
			var filter = _unboundFilter;
			return new DefaultQueryShaper(this, MemberFilter.All.Only(context => IsJoinRow(context.Type) || filter.Allows(context)), _context);
		}

		private static bool IsJoinRow(Type type) => type.IsGenericType && type.GetGenericTypeDefinition() is var definition && (definition == typeof(JoinRow<,>) || definition == typeof(LeftJoinRow<,>));

		private JoinedRows JoinRows<T>(IQueryable<T> source, string sourceName, IReadOnlyList<TableJoin> joins, string path, string sourcePath,
			Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder)
		{
			if (joins.Count > _options.MaxJoins)
			{
				throw new QueryRequestException($"{path}[{_options.MaxJoins}]", _options.MaxJoins == 0
					? "This endpoint doesn't join sources. Send no 'join'."
					: $"A source can have at most {_options.MaxJoins} joins, not {joins.Count}.");
			}

			var memory = source.Provider is EnumerableQuery;
			IQueryable rows = source;
			var sides = new List<JoinSide> { new(null, sourceName, [], typeof(T), KeyOf(source, typeof(T), fallbackOrder), sourcePath) };
			var aliases = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
			for (var i = 0; i < joins.Count; i++)
			{
				var at = $"{path}[{i}]";
				var join = joins[i] ?? throw new QueryRequestException(at, "A join can't be null.");
				if (join.Kind is not (JoinKind.Inner or JoinKind.Left))
				{
					throw new QueryRequestException(at + ".kind", "A join is 'inner' or 'left'. 'right' and 'full' join the sides of a blend.");
				}
				var alias = CheckAlias(join.As, at + ".as", typeof(T), aliases);
				var (from, name) = FromSide(join.Relation, at + ".relation", sides, aliases);
				var step = Within(at + ".relation", () => Step(from.Type, name, join.Relation!, source.Provider, sourceName));
				rows = Apply(rows, from, step, join.Kind == JoinKind.Left, memory);

				for (var k = 0; k < sides.Count; k++)
				{
					sides[k] = sides[k] with { Path = ["Left", .. sides[k].Path] };
				}
				var right = RowDispatch.Right(rows);
				sides.Add(new JoinSide(alias, join.Relation!, ["Right"], step.Type, KeyOf(right, step.Type, fallbackOrder), at + ".relation", join.Kind));
				aliases[alias] = sides.Count - 1;
			}

			var paths = sides.Where(s => s.Alias is not null).ToDictionary(s => s.Alias!, s => s.PathText, StringComparer.Ordinal);
			return new JoinedRows(rows, sides, new JoinAliases(sides[0].PathText, paths));
		}

		private IReadOnlyList<OrderParameters>? KeyOf(IQueryable rows, Type type, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder)
			=> fallbackOrder?.Invoke(rows) is { Count: > 0 } primaryKey ? primaryKey : _defaultOrders.For(type);

		private string CheckAlias(string? alias, string path, Type sourceType, Dictionary<string, int> aliases)
		{
			if (string.IsNullOrWhiteSpace(alias))
			{
				throw new QueryRequestException(path, "A join needs an alias, 'as', that the request's other parts use as a prefix, such as 'v' for 'v.Page'.");
			}
			if (!SelectorNames.IsValidName(alias) || AliasKeywords.Contains(alias))
			{
				throw new QueryRequestException(path, $"'{alias}' isn't a valid alias: use a letter or '_', then letters, digits or '_', and not true, false or null.");
			}
			if (aliases.Keys.FirstOrDefault(a => string.Equals(a, alias, StringComparison.OrdinalIgnoreCase)) is { } taken)
			{
				throw new QueryRequestException(path, $"The alias '{alias}' is already used by another join, as '{taken}'; aliases are compared ignoring case.");
			}
			var member = sourceType.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p => string.Equals(p.Name, alias, StringComparison.OrdinalIgnoreCase))?.Name
				?? (_context is null ? null : _sources.FindRelation(sourceType, alias, StringComparison.OrdinalIgnoreCase)?.Name);
			if (member is not null)
			{
				throw new QueryRequestException(path, $"The alias '{alias}' reads like the source's member '{member}'; pick another, so '{alias}.' reads one way only.");
			}
			return alias;
		}

		private static (JoinSide From, string Name) FromSide(string? relation, string path, List<JoinSide> sides, Dictionary<string, int> aliases)
		{
			if (string.IsNullOrWhiteSpace(relation))
			{
				throw new QueryRequestException(path, "A join needs a 'relation': a relation or navigation of the source, such as 'Visits', or of an earlier join, such as 'v.Campaign'.");
			}
			var dot = relation.IndexOf('.');
			var name = dot < 0 ? relation : relation[(dot + 1)..];
			if (!SelectorNames.IsValidName(name))
			{
				throw new QueryRequestException(path,
					$"'{relation}' isn't a relation to join: write one relation or navigation by name, from the source ('Visits') or from an earlier join's alias ('v.Campaign').");
			}
			if (dot < 0)
			{
				return (sides[0], name);
			}
			var alias = relation[..dot];
			if (!aliases.TryGetValue(alias, out var index) || sides[index].Alias != alias)
			{
				throw new QueryRequestException(path, $"'{alias}' isn't the alias of an earlier join. A join starts from the source or from a join before it.");
			}
			return (sides[index], name);
		}

		private sealed record JoinStep(Type Type, bool Many, Func<Expression, Expression> Read);

		private JoinStep Step(Type from, string name, string relationText, IQueryProvider rootProvider, string rootName)
		{
			try
			{
				RowDispatch.CheckMember(from, _memberFilter, name);
			}
			catch (SelectorParseException ex)
			{
				throw new QueryRequestException("", ex.Detail, ex);
			}

			if (_context is { } context && _sources.FindRelation(from, name, StringComparison.Ordinal) is { } relation && _sources.Find(relation.Target) is { } target && target.Accepts(context))
			{
				var targetRows = target.Create(context);
				if (!SourceCatalog.SameQuery(targetRows.Provider, rootProvider))
				{
					throw new QueryRequestException("", SourceCatalog.CrossingReason(relation.Name, target.Name, rootName));
				}
				var matches = relation.Matches(() => targetRows);
				return new JoinStep(relation.ToType, Many: true, side =>
					new ParameterSwap(matches.Parameters[0], side.Type == relation.FromType ? side : Expression.Convert(side, relation.FromType)).Visit(matches.Body));
			}

			var property = from.GetProperty(name, BindingFlags.Public | BindingFlags.Instance)
				?? throw new QueryRequestException("", $"'{relationText}' isn't a relation or navigation of {TypeDisplay.Name(from)}.");
			var type = property.PropertyType;
			if (type != typeof(string) && type != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(type, out var element) && element is not null)
			{
				if (!IsRowType(element))
				{
					throw new QueryRequestException("", $"'{relationText}' is a collection of {TypeDisplay.Name(element)} values, not of rows. Join a relation or a navigation to other rows.");
				}
				RejectNonNavigation(from, property, relationText, $"'{relationText}|Count()'");
				return new JoinStep(element, Many: true, side => Expression.Property(side, property));
			}
			if (!IsRowType(type))
			{
				throw new QueryRequestException("", $"'{relationText}' is a value ({TypeDisplay.Name(type)}), not a relation or navigation. Join a relation or a navigation to other rows.");
			}
			RejectNonNavigation(from, property, relationText,
				type.GetProperties(BindingFlags.Public | BindingFlags.Instance).FirstOrDefault(p => _memberFilter.Allows(new MemberContext(type, p, property, from))) is { } first ? $"'{relationText}.{first.Name}'" : $"'{relationText}.'");
			return new JoinStep(type, Many: false, side => Expression.Property(side, property));
		}

		private void RejectNonNavigation(Type from, PropertyInfo property, string relationText, string example)
		{
			if (_options.Navigations?.Invoke(from, property) == false)
			{
				throw new QueryRequestException("",
					$"'{relationText}' isn't a navigation or a relation of {TypeDisplay.Name(from)}, so it can't be joined. Read it on its row instead, as {example}.");
			}
		}

		private static bool IsRowType(Type type) => type.IsClass && type != typeof(string) && type != typeof(byte[]);

		internal bool IsJoinable(Type owner, string name, Type memberType)
		{
			if (_context is not null && _sources.FindRelation(owner, name, StringComparison.Ordinal) is not null)
			{
				return true;
			}
			if (owner.GetProperty(name, BindingFlags.Public | BindingFlags.Instance) is not { } property)
			{
				return false;
			}
			var rows = memberType != typeof(string) && memberType != typeof(byte[]) && SelectorExpressions.TryGetEnumerableElementType(memberType, out var element) && element is not null
				? IsRowType(element)
				: IsRowType(memberType);
			return rows && _options.Navigations?.Invoke(owner, property) != false;
		}

		private static IQueryable Apply(IQueryable rows, JoinSide from, JoinStep step, bool left, bool memory)
		{
			var leftType = rows.ElementType;
			var rightType = step.Type;
			var pair = (left ? typeof(LeftJoinRow<,>) : typeof(JoinRow<,>)).MakeGenericType(leftType, rightType);
			var row = Expression.Parameter(leftType, "row");
			Expression side = row;
			foreach (var segment in from.Path)
			{
				side = Expression.Property(side, segment);
			}
			var guard = memory && from.Path.Count > 0 && !side.Type.IsValueType;
			var read = step.Read(side);

			Expression Pair(Expression l, Expression r) => Expression.MemberInit(Expression.New(pair),
				Expression.Bind(pair.GetProperty(nameof(JoinRow<object, object>.Left))!, l),
				Expression.Bind(pair.GetProperty(nameof(JoinRow<object, object>.Right))!, r));

			if (!step.Many)
			{
				if (guard)
				{
					read = Expression.Condition(Expression.Equal(side, Expression.Constant(null, side.Type)), Expression.Constant(null, rightType), read);
				}
				if (!left)
				{
					var where = Expression.Lambda(Expression.NotEqual(read, Expression.Constant(null, rightType)), row);
					rows = rows.Provider.CreateQuery(Expression.Call(typeof(Queryable), nameof(Queryable.Where), [leftType], rows.Expression, Expression.Quote(where)));
				}
				var select = Expression.Lambda(Pair(row, read), row);
				return rows.Provider.CreateQuery(Expression.Call(typeof(Queryable), nameof(Queryable.Select), [leftType, pair], rows.Expression, Expression.Quote(select)));
			}

			var sequence = typeof(IEnumerable<>).MakeGenericType(rightType);
			if (guard)
			{
				read = Expression.Condition(Expression.Equal(side, Expression.Constant(null, side.Type)),
					Expression.Constant(Array.CreateInstance(rightType, 0), sequence), Expression.Convert(read, sequence));
			}
			if (left)
			{
				read = typeof(IQueryable).IsAssignableFrom(read.Type)
					? Expression.Call(typeof(Queryable), nameof(Queryable.DefaultIfEmpty), [rightType], read)
					: Expression.Call(typeof(Enumerable), nameof(Enumerable.DefaultIfEmpty), [rightType], read);
			}
			var collection = Expression.Lambda(typeof(Func<,>).MakeGenericType(leftType, sequence), read, row);
			var l = Expression.Parameter(leftType, "l");
			var r = Expression.Parameter(rightType, "r");
			var result = Expression.Lambda(Pair(l, r), l, r);
			return rows.Provider.CreateQuery(Expression.Call(typeof(Queryable), nameof(Queryable.SelectMany), [leftType, rightType, pair],
				rows.Expression, Expression.Quote(collection), Expression.Quote(result)));
		}

		private static class RowDispatch
		{
			private static readonly MethodInfo UseMethod = typeof(RowDispatch).GetMethod(nameof(UseTyped), BindingFlags.NonPublic | BindingFlags.Static)!;
			private static readonly MethodInfo CheckMethod = typeof(RowDispatch).GetMethod(nameof(CheckTyped), BindingFlags.NonPublic | BindingFlags.Static)!;

			public static TResult Use<TResult>(IQueryable rows, ISourceUser<TResult> user)
				=> UseMethod.MakeGenericMethod(typeof(TResult), rows.ElementType).CreateDelegate<Func<IQueryable, ISourceUser<TResult>, TResult>>()(rows, user);

			public static void CheckMember(Type type, MemberFilter filter, string name)
				=> CheckMethod.MakeGenericMethod(type).CreateDelegate<Action<MemberFilter, string>>()(filter, name);

			public static IQueryable Right(IQueryable pairs)
			{
				var pair = Expression.Parameter(pairs.ElementType, "p");
				var right = Expression.Property(pair, nameof(JoinRow<object, object>.Right));
				var select = Expression.Lambda(right, pair);
				return pairs.Provider.CreateQuery(Expression.Call(typeof(Queryable), nameof(Queryable.Select), [pairs.ElementType, right.Type], pairs.Expression, Expression.Quote(select)));
			}

			private static TResult UseTyped<TResult, T>(IQueryable rows, ISourceUser<TResult> user) => user.Use((IQueryable<T>)rows);

			private static void CheckTyped<T>(MemberFilter filter, string name) => filter.Parse<T>(name);

		}
	}
}
