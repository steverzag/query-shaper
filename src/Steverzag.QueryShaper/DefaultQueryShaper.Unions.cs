using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private TableQuery QueryUnion(TableRequest request, IReadOnlyList<UnionBranch> branches, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool stableOrder)
		{
			const string unionPath = DataSourcePath + ".union";
			if (branches.Count == 0)
			{
				throw new QueryRequestException(unionPath, "A union needs at least one branch.");
			}
			if (branches.Count > _options.MaxUnionBranches)
			{
				throw new QueryRequestException(unionPath, $"A union can have at most {_options.MaxUnionBranches} branches, not {branches.Count}.");
			}

			for (var i = 0; i < branches.Count; i++)
			{
				RejectOtherFields(branches[i]?.OtherFields, $"{unionPath}[{i}]", BranchAdvice,
					"A branch has no '{0}'. Its fields are 'dataSource', 'columns' and 'filters'.");
			}

			var aliases = UnionColumns.Aliases(branches, _options.MaxUnionColumns);
			var perRow = request.GroupBy.Count == 0;
			var plans = new List<UnionBranchPlan>(branches.Count);
			var first = new FirstBranch();
			for (var i = 0; i < branches.Count; i++)
			{
				var branch = branches[i];
				var path = $"{unionPath}[{i}].dataSource";
				var dataSource = branch.DataSource ?? throw new QueryRequestException(path, "A branch needs a 'dataSource' with a 'source'.");
				if (dataSource.Union is not null)
				{
					throw new QueryRequestException(path + ".union", "A branch can't be a union. List its sources as branches of this union.");
				}
				if (dataSource.RowSet is not null)
				{
					throw new QueryRequestException(path + ".rowSet", "A branch can't be a row set. Read the row set on its own.");
				}
				if (dataSource.Blend is not null)
				{
					throw new QueryRequestException(path + ".blend", "A branch can't be a blend.");
				}
				var source = FindSource(dataSource, path, "A branch's data source needs a 'source'.");
				plans.Add(source.Use(_context!, new UnionBranchPlanner(this, source.Name, request.Search, branch, dataSource.Join, i, aliases, perRow, fallbackOrder, first)));
			}

			var slots = UnionColumns.Settle(plans, aliases);
			var keySlots = plans.Select(p => UnionColumns.KeySlots(p)).ToList();
			var usedKeySlots = keySlots.SelectMany(k => k).Distinct().ToList();

			IQueryable<UnionRow>? rows = null;
			for (var i = 0; i < plans.Count; i++)
			{
				var projected = plans[i].Project(slots, keySlots[i], usedKeySlots, perRow);
				rows = rows is null ? projected : rows.Concat(projected);
			}

			IReadOnlyList<OrderParameters>? tieBreaker = perRow
				? [new OrderParameters(nameof(UnionRow.Branch)), .. usedKeySlots.Select(s => new OrderParameters(s.Name))]
				: null;
			var rewritten = UnionAliases.Rewrite(request, slots);
			TableQuery table;
			try
			{
				table = QueryTable(rows!, rewritten, tieBreaker, stableOrder);
			}
			catch (QueryRequestException ex)
			{
				throw UnionAliases.Unslot(ex, slots);
			}

			string[] names = [.. request.GroupBy, .. request.Columns];
			return names.Length == table.Columns.Count
				? table.WithColumns([.. table.Columns.Select((c, i) => c with { Selector = names[i] })])
				: table;
		}

		private sealed class FirstBranch
		{
			public IQueryProvider? Provider { get; set; }

			public string? Name { get; set; }
		}

		private sealed class UnionBranchPlanner(
			DefaultQueryShaper shaper,
			string sourceName,
			string? search,
			UnionBranch branch,
			IReadOnlyList<TableJoin> joins,
			int index,
			IReadOnlyList<string> aliases,
			bool perRow,
			Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder,
			FirstBranch first) : ISourceUser<UnionBranchPlan>
		{
			public UnionBranchPlan Use<T>(IQueryable<T> source)
			{
				var path = $"{DataSourcePath}.union[{index}]";
				if (first.Provider is null)
				{
					(first.Provider, first.Name) = (source.Provider, sourceName);
				}
				else if (!SourceCatalog.SameQuery(source.Provider, first.Provider))
				{
					throw new QueryRequestException(path + ".dataSource.source",
						$"The source '{sourceName}' is read from another context than '{first.Name}', and a union is one query on one context. Read them side by side in a blend.");
				}
				var rows = source;
				if (!string.IsNullOrWhiteSpace(search))
				{
					if (!shaper._search.HasConfiguration<T>())
					{
						throw new QueryRequestException("search",
							$"The source '{sourceName}' in union[{index}] can't be searched, so this union can't be. Filter its branches instead.");
					}
					rows = Within("search", () => shaper.Search(rows, search));
				}
				if (joins.Count == 0)
				{
					return Plan(rows, shaper, filters => filters, text => text, row =>
					{
						var key = Key(source, row);
						if (key is null && perRow)
						{
							throw new QueryRequestException(path + ".dataSource.source",
								$"The source '{sourceName}' has no key the union can order its rows by, so this union can't be read row by row. Group its rows with 'groupBy'.");
						}
						return key;
					});
				}

				var joined = shaper.JoinRows(rows, sourceName, joins, path + ".dataSource.join", path + ".dataSource.source", fallbackOrder);
				var keys = joined.Keys(required: perRow);
				try
				{
					return RowDispatch.Use(joined.Rows, new JoinedBranch(this, shaper.ForJoins(), joined.Aliases, keys, path));
				}
				catch (QueryRequestException ex)
				{
					throw joined.Aliases.Unalias(ex);
				}
			}

			private sealed class JoinedBranch(UnionBranchPlanner planner, DefaultQueryShaper shaper, JoinAliases aliases, IReadOnlyList<OrderParameters>? keys, string path)
				: ISourceUser<UnionBranchPlan>
			{
				public UnionBranchPlan Use<T>(IQueryable<T> source) => planner.Plan(source, shaper, aliases.Rewrite, aliases.Rewrite, row =>
				{
					if (keys is null)
					{
						return null;
					}
					var key = keys.Select(k => SelectorExpressions.CreateMemberAccess(row, (PropertySelector<T>)k.Field)).ToList();
					foreach (var family in key.GroupBy(k => UnionSlotFamily.Of(k.Type)))
					{
						if (family.Key is not null && family.Count() > UnionRow.KeySlotsPerType)
						{
							throw new QueryRequestException(path + ".dataSource.join",
								$"This branch's sides have {family.Count()} key parts of type {TypeDisplay.Name(family.Key.SlotType)}, and a union holds at most {UnionRow.KeySlotsPerType}. Join fewer sources in this branch, or group the union's rows.");
						}
					}
					return key;
				});
			}

			private UnionBranchPlan Plan<T>(IQueryable<T> rows, DefaultQueryShaper shaper, Func<IReadOnlyList<FilterNode>, IReadOnlyList<FilterNode>> rewriteFilters,
				Func<string, string> rewrite, Func<ParameterExpression, IReadOnlyList<Expression>?> keyOf)
			{
				var path = $"{DataSourcePath}.union[{index}]";
				rows = Within(path + ".filters", () => shaper.Filter(rows, rewriteFilters(branch.Filters)));

				var row = Expression.Parameter(typeof(T), "x");
				var values = new Dictionary<string, Expression?>(StringComparer.Ordinal);
				var texts = new Dictionary<string, string?>(StringComparer.Ordinal);
				foreach (var alias in aliases)
				{
					var text = branch.Columns[alias];
					texts[alias] = text;
					if (text is null)
					{
						values[alias] = null;
						continue;
					}
					var columnPath = $"{path}.columns.{alias}";
					var rewritten = rewrite(text);
					PropertySelector<T> selector;
					try
					{
						selector = shaper._memberFilter.Parse<T>(rewritten);
					}
					catch (SelectorParseException ex)
					{
						throw new QueryRequestException(columnPath, ex.Message, ex);
					}
					values[alias] = GroupedRequests.BuildColumn(row, selector, rewritten, columnPath);
				}

				var key = keyOf(row);
				if (key is null && !values.Values.Any(v => v is not null && ReadsRow(v, row)))
				{
					throw new QueryRequestException(path + ".columns",
						$"Every column of this branch is a literal or empty, and the source '{sourceName}' has no key, so the database can't append its rows. Fill a column from the source.");
				}
				return new UnionBranchPlan<T>(index, sourceName, rows, row, values, texts, key);
			}

			private static bool ReadsRow(Expression value, ParameterExpression row)
			{
				var finder = new RowFinder(row);
				finder.Visit(value);
				return finder.Found;
			}

			private sealed class RowFinder(ParameterExpression row) : ExpressionVisitor
			{
				public bool Found { get; private set; }

				protected override Expression VisitParameter(ParameterExpression node)
				{
					Found |= node == row;
					return node;
				}
			}

			private IReadOnlyList<Expression>? Key<T>(IQueryable<T> source, ParameterExpression row)
			{
				var fields = fallbackOrder?.Invoke(source) is { Count: > 0 } primaryKey ? primaryKey : shaper._defaultOrders.For<T>();
				if (fields is null)
				{
					return null;
				}
				return [.. fields.Select(f =>
				{
					PropertySelector<T> selector = f is OrderParameters<T> typed ? typed.Field : f.Field;
					return SelectorExpressions.CreateMemberAccess(row, selector);
				})];
			}
		}
	}
}
