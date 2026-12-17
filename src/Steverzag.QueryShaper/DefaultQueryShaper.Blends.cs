using System.Collections.Concurrent;
using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private const string BlendPath = DataSourcePath + ".blend";

		private sealed record BlendColumn(string Name, Type Type, UnionSlotFamily Family, string Slot);

		private sealed class BlendSidePlan(string alias, JoinKind kind, IReadOnlyList<BlendColumn> columns, string path)
		{
			public string Alias { get; } = alias;
			public JoinKind Kind { get; } = kind;
			public IReadOnlyList<BlendColumn> Columns { get; } = columns;
			public string Path { get; set; } = path;
			public List<UnionRow> Rows { get; } = [];

			public BlendColumn? Find(string name) => Columns.FirstOrDefault(c => c.Name == name);
		}

		private static void CheckKinds(TableDataSource dataSource, string path)
		{
			var kinds = (dataSource.Source is null ? 0 : 1) + (dataSource.Union is null ? 0 : 1) + (dataSource.RowSet is null ? 0 : 1) + (dataSource.Blend is null ? 0 : 1);
			if (kinds > 1 && (dataSource.RowSet is not null || dataSource.Blend is not null))
			{
				throw new QueryRequestException(path, "Send one of 'source', 'union', 'rowSet' or 'blend', not more.");
			}
		}

		private void CheckBlend(TableDataSource dataSource, TableRequest? request)
		{
			CheckKinds(dataSource, DataSourcePath);
			if (dataSource.Join.Count > 0)
			{
				throw new QueryRequestException(DataSourcePath + ".join", "A blend's rows can't be joined. Join inside a side, with its own 'join', or add a side.");
			}
			if (_options.MaxBlendSides == 0)
			{
				throw new QueryRequestException(BlendPath, "This endpoint doesn't blend data sources. Send no 'blend'.");
			}
			var sides = dataSource.Blend!;
			if (sides.Count == 0)
			{
				throw new QueryRequestException(BlendPath, "A blend needs at least one side.");
			}
			if (sides.Count > _options.MaxBlendSides)
			{
				throw new QueryRequestException($"{BlendPath}[{_options.MaxBlendSides}]", $"A blend can have at most {_options.MaxBlendSides} sides, not {sides.Count}.");
			}
			if (request is not null && !string.IsNullOrWhiteSpace(request.Search))
			{
				throw new QueryRequestException("search", "A blend has no search of its own. Search each side with its own 'search'.");
			}
		}

		private async ValueTask<TableQuery> QueryBlendAsync(TableRequest request, TableDataSource dataSource, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool readRows, CancellationToken cancellationToken)
		{
			CheckBlend(dataSource, request);
			var sides = await PlanBlend(dataSource.Blend!, fallbackOrder, readRows, cancellationToken).ConfigureAwait(false);
			var joined = Join(dataSource.Blend!, sides);
			var rows = BlendRows.Build(sides.Count, joined);

			var shaper = new DefaultQueryShaper(this, _appPolicy, null, _options.InMemory(_appPolicy), inMemory: true);
			var rewritten = UnionAliases.Rewrite(request, (text, path) => RewriteBlend(text, path, sides, partialAt: null).Text);
			TableQuery table;
			using (InMemoryFunctions.EverythingInMemory())
			{
				try
				{
					table = RowDispatch.Use(rows, new BlendTable(shaper, rewritten)).ForInMemoryRead();
				}
				catch (QueryRequestException ex)
				{
					throw Unpath(ex, sides);
				}
			}

			string[] names = [.. request.GroupBy, .. request.Columns];
			return names.Length == table.Columns.Count
				? table.WithColumns([.. table.Columns.Select((c, i) => c with { Selector = names[i] })])
				: table;
		}

		private sealed class BlendTable(DefaultQueryShaper shaper, TableRequest request) : ISourceUser<TableQuery>
		{
			public TableQuery Use<T>(IQueryable<T> source) => shaper.QueryTable(source, request, null, stableOrder: false);
		}

		private async ValueTask<List<BlendSidePlan>> PlanBlend(IReadOnlyList<BlendSide> sides, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool readRows, CancellationToken cancellationToken)
		{
			var plans = new List<BlendSidePlan>(sides.Count);
			var aliases = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (var i = 0; i < sides.Count; i++)
			{
				var path = $"{BlendPath}[{i}]";
				var side = sides[i] ?? throw new QueryRequestException(path, "A side can't be null.");
				if (side.As is null || !Identifier().IsMatch(side.As))
				{
					throw new QueryRequestException(path + ".as", "A side needs an alias in 'as': a letter or '_', then letters, digits or '_'.");
				}
				if (!aliases.Add(side.As))
				{
					throw new QueryRequestException(path + ".as", $"Two sides are named '{side.As}'; aliases are compared ignoring case.");
				}
				RejectOtherFields(side.OtherFields, path, SideAdvice,
					"A side has no '{0}'. Its fields are 'as', 'dataSource', 'columns', 'search', 'filters', 'groupBy', 'having', 'kind' and 'on'.");
				if (i == 0 && (side.On.Count > 0 || side.Kind != JoinKind.Inner))
				{
					throw new QueryRequestException(path + (side.On.Count > 0 ? ".on" : ".kind"), "The first side joins nothing: 'kind' and 'on' start on the second side.");
				}
				if (i > 0 && side.On.Count == 0)
				{
					throw new QueryRequestException(path + ".on", "A side after the first needs 'on': pairs of an earlier side's column and this side's.");
				}
				var dataSource = side.DataSource ?? throw new QueryRequestException(path + ".dataSource", "A side needs a 'dataSource'.");
				if (dataSource.Blend is not null)
				{
					throw new QueryRequestException(path + ".dataSource.blend", "A side can't be a blend. Add its sides to this blend.");
				}
				if (string.IsNullOrWhiteSpace(dataSource.Source) && dataSource.Union is null && dataSource.RowSet is null)
				{
					throw new QueryRequestException(path + ".dataSource.source", "A side's data source needs a 'source', a 'union' or a 'rowSet'.");
				}

				var (request, names) = SideRequest(side, path);
				TableQuery query;
				try
				{
					query = await QueryDataSourceAsync(request, fallbackOrder, readRows, cancellationToken).ConfigureAwait(false);
				}
				catch (QueryRequestException ex)
				{
					throw SidePath(ex, path, names, side.GroupBy.Count);
				}
				if (query.NeighborColumn is { } neighbor)
				{
					throw new QueryRequestException($"{path}.columns.{names[neighbor]}",
						$"'{side.Columns[names[neighbor]]}' reads neighbor rows (Previous or Next), and a side has no order of its own. Use it in the blend's columns, which follow the request's order.");
				}
				var plan = new BlendSidePlan(side.As, side.Kind, Columns(names, query.Columns, path), string.Empty);
				if (readRows)
				{
					try
					{
						await ReadSide(query, plan, path, cancellationToken).ConfigureAwait(false);
					}
					catch (QueryRequestException ex) when (!ex.Path.StartsWith(path, StringComparison.Ordinal))
					{
						throw SidePath(ex, path, names, side.GroupBy.Count);
					}
				}
				plans.Add(plan);
			}

			for (var k = 0; k < plans.Count; k++)
			{
				var lefts = k == 0 ? plans.Count - 1 : plans.Count - 1 - k;
				plans[k].Path = string.Join('.', Enumerable.Repeat("Left", lefts).Concat(k == 0 ? [] : ["Right"]));
			}
			return plans;
		}

		private static (TableRequest Request, List<string> Names) SideRequest(BlendSide side, string path)
		{
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			foreach (var (name, text) in side.Columns)
			{
				if (!Identifier().IsMatch(name) || name is "true" or "false" or "null")
				{
					throw new QueryRequestException($"{path}.columns", $"'{name}' isn't a valid column name: use a letter or '_', then letters, digits or '_'.");
				}
				if (!seen.Add(name))
				{
					throw new QueryRequestException($"{path}.columns.{name}", $"Two columns are named '{name}'; names are compared ignoring case.");
				}
				if (text is null)
				{
					throw new QueryRequestException($"{path}.columns.{name}", "A column needs a selector.");
				}
			}
			var keys = new List<string>(side.GroupBy.Count);
			for (var j = 0; j < side.GroupBy.Count; j++)
			{
				var key = side.GroupBy[j];
				if (key is null || !side.Columns.ContainsKey(key))
				{
					throw new QueryRequestException($"{path}.groupBy[{j}]", $"'{key}' isn't a column of this side. List the names of the columns that are its keys.");
				}
				if (keys.Contains(key))
				{
					throw new QueryRequestException($"{path}.groupBy[{j}]", $"'{key}' is already a key.");
				}
				keys.Add(key);
			}
			var others = side.Columns.Keys.Where(name => !keys.Contains(name)).ToList();
			var request = new TableRequest
			{
				DataSource = side.DataSource,
				Search = side.Search,
				Filters = side.Filters,
				GroupBy = [.. keys.Select(k => side.Columns[k]!)],
				Columns = [.. others.Select(c => side.Columns[c]!)],
				Having = side.Having,
			};
			return (request, [.. keys, .. others]);
		}

		private static QueryRequestException SidePath(QueryRequestException ex, string path, List<string> names, int keys)
		{
			var match = IndexedPath().Match(ex.Path);
			string mapped;
			if (match.Success)
			{
				var index = int.Parse(match.Groups[2].Value, CultureInfo.InvariantCulture) + (match.Groups[1].Value == "columns" ? keys : 0);
				mapped = index < names.Count ? $"{path}.columns.{names[index]}{match.Groups[3].Value}" : $"{path}.{ex.Path}";
			}
			else
			{
				mapped = ex.Path.Length == 0 ? path : $"{path}.{ex.Path}";
			}
			return new QueryRequestException(mapped, ex.Detail, ex.InnerException);
		}

		private List<BlendColumn> Columns(List<string> names, IReadOnlyList<TableColumn> columns, string path)
		{
			var counts = new Dictionary<UnionSlotFamily, int>();
			var result = new List<BlendColumn>(names.Count);
			for (var i = 0; i < names.Count; i++)
			{
				var type = columns[i].Type;
				var family = UnionSlotFamily.Of(type)
					?? throw new QueryRequestException($"{path}.columns.{names[i]}", $"'{names[i]}' is {TypeDisplay.Name(type)}, which a blend can't hold. Pick a value of a simple type.");
				var count = counts.GetValueOrDefault(family);
				if (count >= _options.MaxUnionColumns)
				{
					throw new QueryRequestException($"{path}.columns",
						$"This side has more than {_options.MaxUnionColumns} columns of {family.Description} values, the most a side holds of one type.");
				}
				counts[family] = count + 1;
				result.Add(new BlendColumn(names[i], family.SlotType, family, family.Prefix + count.ToString(CultureInfo.InvariantCulture)));
			}
			return result;
		}

		private async ValueTask ReadSide(TableQuery query, BlendSidePlan plan, string path, CancellationToken cancellationToken)
		{
			var cap = _options.MaxBlendSideRows;
			var read = query.ForPage(new PageRequest(1, cap + 1));
			var rows = new List<object?[]>();
			if (read.Rows is IAsyncEnumerable<object?[]> stream)
			{
				await foreach (var row in stream.WithCancellation(cancellationToken).ConfigureAwait(false))
				{
					rows.Add(row);
				}
			}
			else
			{
				rows.AddRange(read.Rows);
			}
			if (rows.Count > cap)
			{
				throw new QueryRequestException(path,
					$"The side '{plan.Alias}' has more than {cap.ToString("N0", CultureInfo.InvariantCulture)} rows; group or filter it.");
			}
			var setters = plan.Columns.Select(c => BlendRows.Setter(c.Slot)).ToList();
			foreach (var values in read.ToPage(rows, rows.Count).Rows)
			{
				var row = new UnionRow();
				for (var i = 0; i < setters.Count; i++)
				{
					setters[i](row, plan.Columns[i].Family.ConvertValue(values[i]));
				}
				plan.Rows.Add(row);
			}
		}

		private List<UnionRow?[]> Join(IReadOnlyList<BlendSide> sides, List<BlendSidePlan> plans)
		{
			var width = plans.Count;
			var current = plans[0].Rows.Select(row =>
			{
				var joined = new UnionRow?[width];
				joined[0] = row;
				return joined;
			}).ToList();

			for (var k = 1; k < width; k++)
			{
				var path = $"{BlendPath}[{k}].on";
				var plan = plans[k];
				var pairs = Pairs(sides[k].On, k, plans, path);
				var rightGetters = pairs.Select(p => BlendRows.Getter(p.Right.Slot)).ToList();
				var leftGetters = pairs.Select(p => (p.LeftSide, Get: BlendRows.Getter(p.Left.Slot))).ToList();

				var index = new Dictionary<object?[], List<int>>(KeyComparer.Instance);
				for (var j = 0; j < plan.Rows.Count; j++)
				{
					var key = rightGetters.Select(get => get(plan.Rows[j])).ToArray();
					if (key.Any(v => v is null))
					{
						continue;
					}
					if (!index.TryGetValue(key, out var list))
					{
						index[key] = list = [];
					}
					list.Add(j);
				}

				var matched = new bool[plan.Rows.Count];
				var next = new List<UnionRow?[]>();
				void Add(UnionRow?[] row)
				{
					if (next.Count >= _options.MaxBlendRows)
					{
						throw new QueryRequestException(path,
							$"Joining '{plan.Alias}' gives more than {_options.MaxBlendRows.ToString("N0", CultureInfo.InvariantCulture)} rows; check that its keys are unique.");
					}
					next.Add(row);
				}

				var keepLeft = plan.Kind is JoinKind.Left or JoinKind.Full;
				var keepRight = plan.Kind is JoinKind.Right or JoinKind.Full;
				foreach (var row in current)
				{
					var key = leftGetters.Select(g => row[g.LeftSide] is { } side ? g.Get(side) : null).ToArray();
					if (!key.Any(v => v is null) && index.TryGetValue(key, out var matches))
					{
						foreach (var j in matches)
						{
							matched[j] = true;
							var copy = (UnionRow?[])row.Clone();
							copy[k] = plan.Rows[j];
							Add(copy);
						}
					}
					else if (keepLeft)
					{
						Add(row);
					}
				}
				if (keepRight)
				{
					for (var j = 0; j < matched.Length; j++)
					{
						if (!matched[j])
						{
							var alone = new UnionRow?[width];
							alone[k] = plan.Rows[j];
							Add(alone);
						}
					}
				}
				current = next;
			}
			return current;
		}

		private sealed record BlendPair(int LeftSide, BlendColumn Left, BlendColumn Right);

		private static List<BlendPair> Pairs(IReadOnlyList<IReadOnlyList<string>> on, int k, List<BlendSidePlan> plans, string path)
		{
			var pairs = new List<BlendPair>(on.Count);
			for (var m = 0; m < on.Count; m++)
			{
				var at = $"{path}[{m}]";
				if (on[m] is not { Count: 2 } pair)
				{
					throw new QueryRequestException(at, "A key is a pair: an earlier side's column, then this side's, such as [\"sales.Month\", \"s.Month\"].");
				}
				var (leftSide, left) = PairColumn(pair[0], at + "[0]", plans, 0, k);
				var (_, right) = PairColumn(pair[1], at + "[1]", plans, k, k + 1);
				if (left.Family != right.Family)
				{
					throw new QueryRequestException(at,
						$"'{pair[0]}' is {left.Family.Description} and '{pair[1]}' is {right.Family.Description}, so they never match. Convert one on its side, such as with ParseDate or Format.");
				}
				pairs.Add(new BlendPair(leftSide, left, right));
			}
			return pairs;
		}

		private static (int Side, BlendColumn Column) PairColumn(string? text, string path, List<BlendSidePlan> plans, int from, int to)
		{
			var dot = text?.IndexOf('.') ?? -1;
			var alias = dot < 0 ? null : text![..dot];
			var name = dot < 0 ? null : text![(dot + 1)..];
			var which = from == to - 1 ? $"this side's ('{plans[from].Alias}')" : "an earlier side's";
			var side = alias is null ? -1 : plans.FindIndex(from, to - from, p => p.Alias == alias);
			if (side < 0)
			{
				throw new QueryRequestException(path, $"'{text}' isn't one of {which} columns. Write it as 'alias.Column'.");
			}
			var column = plans[side].Find(name!) ?? throw new QueryRequestException(path, $"The side '{alias}' has no column '{name}'.");
			return (side, column);
		}

		private sealed class KeyComparer : IEqualityComparer<object?[]>
		{
			public static readonly KeyComparer Instance = new();

			public bool Equals(object?[]? x, object?[]? y) => x!.Length == y!.Length && x.Zip(y).All(p => Equals(p.First, p.Second));

			public int GetHashCode(object?[] key)
			{
				var hash = new HashCode();
				foreach (var value in key)
				{
					hash.Add(value);
				}
				return hash.ToHashCode();
			}
		}

		private static class BlendRows
		{
			private static readonly UnionRow Empty = new();
			private static readonly ConcurrentDictionary<string, Action<UnionRow, object?>> Setters = new();
			private static readonly ConcurrentDictionary<string, Func<UnionRow, object?>> Getters = new();
			private static readonly ConcurrentDictionary<int, (Type Type, Func<UnionRow[], object> Build)> Shapes = new();
			private static readonly MethodInfo TypedMethod = typeof(BlendRows).GetMethod(nameof(Typed), BindingFlags.NonPublic | BindingFlags.Static)!;

			public static Action<UnionRow, object?> Setter(string slot) => Setters.GetOrAdd(slot, name =>
			{
				var row = Expression.Parameter(typeof(UnionRow), "row");
				var value = Expression.Parameter(typeof(object), "value");
				var property = typeof(UnionRow).GetProperty(name)!;
				return Expression.Lambda<Action<UnionRow, object?>>(
					Expression.Call(row, property.SetMethod!, Expression.Convert(value, property.PropertyType)), row, value).Compile();
			});

			public static Func<UnionRow, object?> Getter(string slot) => Getters.GetOrAdd(slot, name =>
			{
				var row = Expression.Parameter(typeof(UnionRow), "row");
				return Expression.Lambda<Func<UnionRow, object?>>(Expression.Convert(Expression.Property(row, name), typeof(object)), row).Compile();
			});

			public static IQueryable Build(int width, List<UnionRow?[]> joined)
			{
				var (type, build) = Shapes.GetOrAdd(width, Shape);
				var rows = joined.Select(row => build([.. row.Select(r => r ?? Empty)]));
				return (IQueryable)TypedMethod.MakeGenericMethod(type).Invoke(null, [rows])!;
			}

			public static Type RowType(int width) => Shapes.GetOrAdd(width, Shape).Type;

			private static (Type, Func<UnionRow[], object>) Shape(int width)
			{
				var sides = Expression.Parameter(typeof(UnionRow[]), "sides");
				Expression row = Expression.ArrayIndex(sides, Expression.Constant(0));
				for (var k = 1; k < width; k++)
				{
					var type = typeof(JoinRow<,>).MakeGenericType(row.Type, typeof(UnionRow));
					row = Expression.MemberInit(Expression.New(type),
						Expression.Bind(type.GetProperty(nameof(JoinRow<int, int>.Left))!, row),
						Expression.Bind(type.GetProperty(nameof(JoinRow<int, int>.Right))!, Expression.ArrayIndex(sides, Expression.Constant(k))));
				}
				return (row.Type, Expression.Lambda<Func<UnionRow[], object>>(Expression.Convert(row, typeof(object)), sides).Compile());
			}

			private static IQueryable<T> Typed<T>(IEnumerable<object> rows) => rows.Cast<T>().ToList().AsQueryable();
		}

		private sealed record BlendRewrite(string Text, int? Side, string? Partial);

		private static BlendRewrite RewriteBlend(string text, string path, IReadOnlyList<BlendSidePlan> sides, int? partialAt)
		{
			var result = new StringBuilder(text.Length);
			var i = 0;
			while (i < text.Length)
			{
				var c = text[i];
				if (c == '"')
				{
					var end = i + 1;
					while (end < text.Length)
					{
						if (text[end] == '"')
						{
							if (end + 1 < text.Length && text[end + 1] == '"')
							{
								end += 2;
								continue;
							}
							end++;
							break;
						}
						end++;
					}
					result.Append(text, i, end - i);
					i = end;
					continue;
				}
				if (char.IsDigit(c))
				{
					var end = i;
					while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] is '_' or '.'))
						end++;
					result.Append(text, i, end - i);
					i = end;
					continue;
				}
				var nameStart = c == '@' ? i + 1 : i;
				if (nameStart < text.Length && (char.IsLetter(text[nameStart]) || text[nameStart] == '_'))
				{
					var end = Word(text, nameStart);
					var name = text[nameStart..end];
					if (!UnionAliases.IsHead(text, i) || (end < text.Length && text[end] == '(') || (c != '@' && name is "true" or "false" or "null"))
					{
						result.Append(text, i, end - i);
						i = end;
						continue;
					}
					if (partialAt == i && end == text.Length)
					{
						return new BlendRewrite(result.ToString(), null, name);
					}
					var side = sides.ToList().FindIndex(s => s.Alias == name);
					if (side < 0)
					{
						var owner = sides.FirstOrDefault(s => s.Find(name) is not null);
						throw new QueryRequestException(path, owner is null
							? $"'{name}' isn't a side of the blend. Write a column as 'alias.Column'."
							: $"'{name}' needs its side: write '{owner.Alias}.{name}'.");
					}
					if (end >= text.Length || text[end] != '.')
					{
						throw new QueryRequestException(path, $"'{name}' is a side of the blend. Pick one of its columns: '{name}.Column'.");
					}
					var columnStart = end + 1;
					var columnEnd = Word(text, columnStart);
					var columnName = text[columnStart..columnEnd];
					if (partialAt == i && columnEnd == text.Length)
					{
						return new BlendRewrite(result.ToString(), side, columnName);
					}
					var column = sides[side].Find(columnName)
						?? throw new QueryRequestException(path, $"The side '{name}' has no column '{columnName}'.");
					result.Append(sides[side].Path.Length == 0 ? column.Slot : $"{sides[side].Path}.{column.Slot}");
					i = columnEnd;
					continue;
				}
				result.Append(c);
				i++;
			}
			return new BlendRewrite(result.ToString(), null, null);
		}

		private static int Word(string text, int start)
		{
			var end = start;
			while (end < text.Length && (char.IsLetterOrDigit(text[end]) || text[end] == '_'))
				end++;
			return end;
		}

		private static QueryRequestException Unpath(QueryRequestException ex, IReadOnlyList<BlendSidePlan> sides)
			=> new(ex.Path, Unpath(ex.Detail, sides), ex.InnerException);

		private static string Unpath(string text, IReadOnlyList<BlendSidePlan> sides)
		{
			var names = new Dictionary<string, string>(StringComparer.Ordinal);
			foreach (var side in sides)
			{
				foreach (var column in side.Columns)
				{
					names[side.Path.Length == 0 ? column.Slot : $"{side.Path}.{column.Slot}"] = $"{side.Alias}.{column.Name}";
				}
				if (side.Path.Length > 0)
				{
					names[side.Path] = side.Alias;
				}
			}
			if (names.Count == 0)
			{
				return text;
			}
			var pattern = string.Join('|', names.Keys.OrderByDescending(k => k.Length).Select(Regex.Escape));
			var replaced = Regex.Replace(text, $@"(?<![\w.])(?:{pattern})(?![\w])", m => names[m.Value]);
			return replaced.Replace(nameof(UnionRow), "side", StringComparison.Ordinal);
		}

		private async ValueTask<SelectorContinuations> CompleteBlend(TableDataSource dataSource, string prefix, bool grouped, bool inMemory, IReadOnlyDictionary<string, QueryVariable>? let, CancellationToken cancellationToken)
		{
			CheckBlend(dataSource, null);
			var sides = await PlanBlend(dataSource.Blend!, null, readRows: false, cancellationToken).ConfigureAwait(false);
			var variables = BlendVariables(sides, let);
			return variables.Read(() => CompleteBlend(sides, prefix, grouped, inMemory, variables.Names));
		}

		private VariableTypes BlendVariables(IReadOnlyList<BlendSidePlan> sides, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			using (InMemoryFunctions.EverythingInMemory())
			{
				return VariableTypes.Of(BlendRows.RowType(sides.Count), let, _appPolicy, _options, (text, path) => RewriteBlend(text, path, sides, partialAt: null).Text, ex => Unpath(ex, sides));
			}
		}

		private SelectorContinuations CompleteBlend(IReadOnlyList<BlendSidePlan> sides, string prefix, bool grouped, bool inMemory, SelectorNames names)
		{
			var rowType = BlendRows.RowType(sides.Count);
			var root = grouped ? GroupOf(rowType) : rowType;
			var set = inMemory ? InMemoryFunctions.Set : InMemoryFunctions.RowFunctions;
			SelectorContinuations Run(string text) => AtPrefix(() => _appPolicy.Complete(root, text, names, set));

			var trailing = TrailingReference().Match(prefix);
			var partialAt = trailing.Success && UnionAliases.IsHead(prefix, trailing.Index) ? trailing.Index : (int?)null;
			var rewrite = RewriteBlend(prefix, "prefix", sides, partialAt);
			SelectorContinuations next;
			if (rewrite.Side is { } index)
			{
				var side = sides[index];
				var text = side.Path.Length == 0 ? rewrite.Text : $"{rewrite.Text}{side.Path}.";
				next = Run(text) with { Partial = rewrite.Partial ?? string.Empty };
				var slots = side.Columns.ToDictionary(c => c.Slot, c => c.Name, StringComparer.Ordinal);
				next = next with
				{
					Functions = [],
					Names = [],
					Members = [.. next.Members.Where(m => slots.ContainsKey(m.Name)).Select(m => m with { Name = slots[m.Name], Text = slots[m.Name] })],
				};
			}
			else
			{
				next = Run(rewrite.Text);
				if (rewrite.Partial is not null)
				{
					next = next with { Partial = rewrite.Partial, Operators = [] };
				}
				var top = next.Members.Where(m => m.Name is nameof(JoinRow<int, int>.Left) or nameof(JoinRow<int, int>.Right)).ToList();
				if (top.Count > 0 || (sides.Count == 1 && next.Members.Any(m => m.Name == nameof(UnionRow.Branch))))
				{
					var collection = top.Concat(next.Members).Any(m => m.ChainType != m.MemberType && FieldDescription.ElementOf(m.ChainType) is not null);
					next = next with
					{
						Members = [.. next.Members.Where(m => !top.Contains(m) && !IsSlotOrBranch(m.Name)),
							.. sides.Select(s => new MemberContinuation(s.Alias, s.Alias, typeof(UnionRow), collection ? typeof(IEnumerable<UnionRow>) : typeof(UnionRow)))],
					};
				}
			}
			return WithoutRowFunctions(next, rowType) with { Prefix = Unpath(next.Prefix, sides), Argument = next.Argument };
		}

		private static bool IsSlotOrBranch(string name) => name == nameof(UnionRow.Branch) || SlotMember().IsMatch(name);

		private async ValueTask<QueryDescription> DescribeBlend(TableDataSource dataSource, string from, int depth, bool grouped, IReadOnlyDictionary<string, QueryVariable>? let, CancellationToken cancellationToken)
		{
			CheckBlend(dataSource, null);
			var sides = await PlanBlend(dataSource.Blend!, null, readRows: false, cancellationToken).ConfigureAwait(false);
			var described = sides.Select(s => (s.Alias, s.Kind, (IReadOnlyList<(string, Type)>)[.. s.Columns.Select(c => (c.Name, c.Type))])).ToList();
			var dot = from.IndexOf('.');
			var side = sides.FirstOrDefault(s => s.Alias == (dot < 0 ? from : from[..dot]));
			if (!grouped && (from.Length == 0 || (side is not null && (dot < 0 || side.Find(from[(dot + 1)..]) is not null))))
			{
				return QueryDescriber.OfBlend(described, from, _options.InMemory(_appPolicy));
			}

			var variables = BlendVariables(sides, let);
			return variables.Read(() => DescribeBlendSelector(sides, from, depth, grouped, variables.Names));
		}

		private QueryDescription DescribeBlendSelector(IReadOnlyList<BlendSidePlan> sides, string from, int depth, bool grouped, SelectorNames names)
		{
			QueryDescription expression;
			try
			{
				var rewritten = RewriteBlend(from, "from", sides, partialAt: null).Text;
				var rowType = BlendRows.RowType(sides.Count);
				expression = DescribeOn(grouped ? GroupOf(rowType) : rowType, _appPolicy, _options.InMemory(_appPolicy), searchable: false, rewritten, depth, names, InMemoryFunctions.RowFunctions);
			}
			catch (QueryRequestException ex)
			{
				throw Unpath(ex, sides);
			}
			if (grouped)
			{
				return expression.OnGroup(from, typeof(UnionRow), selector => Unpath(selector, sides));
			}
			return expression.With(from, [.. expression.Fields.Select(f => f.Renamed(f.Name, selector => Unpath(selector, sides)))], typeof(UnionRow));
		}

		[GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
		private static partial Regex Identifier();

		[GeneratedRegex(@"^(columns|groupBy)\[(\d+)\](.*)$")]
		private static partial Regex IndexedPath();

		[GeneratedRegex(@"(?<![\w@.])@?[A-Za-z_]\w*(?:\.\w*)?$")]
		private static partial Regex TrailingReference();

		[GeneratedRegex(@"^(?:S|L|M|F|B|D|O|Day|Time|Dur|G)\d{1,2}$")]
		private static partial Regex SlotMember();
	}
}
