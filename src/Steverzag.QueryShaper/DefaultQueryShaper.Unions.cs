using System.Linq.Expressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private TableQuery QueryUnion(TableRequest request, IReadOnlyList<UnionBranch> branches, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool stableOrder)
		{
			var perRow = request.GroupBy.Count == 0;
			var (plans, slots) = PlanUnion(branches, request.Search, perRow, fallbackOrder);
			var keySlots = plans.Select(p => UnionColumns.KeySlots(p)).ToList();
			var usedKeySlots = keySlots.SelectMany(k => k).Distinct().ToList();

			var dates = WithValues(() => UnionDates.Of(plans, slots));
			IQueryable<UnionRow>? rows = null;
			for (var i = 0; i < plans.Count; i++)
			{
				var projected = WithValues(() => plans[i].Project(slots, keySlots[i], usedKeySlots, perRow, dates));
				rows = rows is null ? projected : rows.Concat(projected);
			}

			IReadOnlyList<OrderParameters>? tieBreaker = perRow
				? [new OrderParameters(nameof(UnionRow.Branch)), .. usedKeySlots.Select(s => new OrderParameters(s.Name))]
				: null;
			var rewritten = UnionAliases.Rewrite(request, slots);
			TableQuery table;
			try
			{
				table = ParameterHolder.UsingUnion(dates, () => QueryTable(rows!, rewritten, tieBreaker, stableOrder));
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

		private (List<UnionBranchPlan> Plans, IReadOnlyDictionary<string, UnionSlot> Slots) PlanUnion(IReadOnlyList<UnionBranch> branches, string? search, bool perRow,
			Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder)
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
				plans.Add(UseSource(source, new UnionBranchPlanner(this, source.Name, search, branch, dataSource.Join, i, aliases, perRow, fallbackOrder, first)));
			}

			return (plans, UnionColumns.Settle(plans, aliases));
		}

		private static void CheckUnionKind(TableDataSource dataSource)
		{
			if (dataSource.Source is not null)
			{
				throw new QueryRequestException(DataSourcePath + ".union", "Send a 'source' or a 'union', not both.");
			}
			if (dataSource.Join.Count > 0)
			{
				throw new QueryRequestException(DataSourcePath + ".join", "A union's rows can't be joined. Join inside each branch, with its own 'join', and fill a column from it.");
			}
		}

		private sealed record UnionShape(IReadOnlyDictionary<string, UnionSlot> Slots, Dictionary<string, string> ToSlot, Dictionary<string, string> ToAlias,
			List<string> Aliases, SelectorPolicy Filter, bool Searchable)
		{
			public string Back(string text) => UnionAliases.Rewrite(text, ToAlias, "prefix", keepUnknown: true);

			public int Order(string name) => Aliases.IndexOf(name) is >= 0 and var i ? i : int.MaxValue;
		}

		private UnionShape ShapeOfUnion(TableDataSource dataSource)
		{
			if (_context is null)
			{
				throw new InvalidOperationException("A union is described and completed on a shaper bound with WithContext, as its table requests are read.");
			}
			CheckUnionKind(dataSource);
			var (plans, slots) = PlanUnion(dataSource.Union!, search: null, perRow: false, fallbackOrder: null);
			var toSlot = slots.ToDictionary(s => s.Key, s => s.Value.Name, StringComparer.Ordinal);
			var toAlias = slots.ToDictionary(s => s.Value.Name, s => s.Key, StringComparer.Ordinal);
			var filter = _unboundPolicy.Only((type, property) => type != typeof(UnionRow) || toAlias.ContainsKey(property.Name));
			var searchable = plans.All(p => _sources.Find(p.SourceName)!.Use(new SourceSearchable(this)));
			return new UnionShape(slots, toSlot, toAlias, [.. slots.Keys], filter, searchable);
		}

		private QueryDescription DescribeUnion(TableDataSource dataSource, string from, int depth, bool grouped, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			var shape = ShapeOfUnion(dataSource);
			var variables = VariablesOf(shape, let);
			return variables.Read(() => DescribeUnion(shape, from, depth, grouped, variables.Names));
		}

		private VariableTypes VariablesOf(UnionShape shape, IReadOnlyDictionary<string, QueryVariable>? let)
			=> VariableTypes.Of(typeof(UnionRow), let, shape.Filter, _options, (text, path) => UnionAliases.Rewrite(text, shape.ToSlot, path), ex => UnionAliases.Unslot(ex, shape.Slots));

		private QueryDescription DescribeUnion(UnionShape shape, string from, int depth, bool grouped, SelectorNames names)
		{
			QueryDescription described;
			try
			{
				var rewritten = from.Length == 0 ? from : UnionAliases.Rewrite(from, shape.ToSlot, "from");
				if (grouped)
				{
					return DescribeOn(GroupOf(typeof(UnionRow)), shape.Filter, _options, shape.Searchable, rewritten, depth, names).OnGroup(from, typeof(UnionRow), shape.Back);
				}
				described = QueryDescriber.DescribeFields<UnionRow>(shape.Filter, _options, shape.Searchable, rewritten, depth, names: names);
			}
			catch (QueryRequestException ex)
			{
				throw UnionAliases.Unslot(ex, shape.Slots);
			}
			var fields = described.Fields
				.Select(f => f.Renamed(from.Length == 0 ? shape.ToAlias.GetValueOrDefault(f.Name, f.Name) : f.Name, shape.Back))
				.OrderBy(f => from.Length == 0 ? shape.Order(f.Name) : 0)
				.ToList();
			return described.With(from, fields);
		}

		private SelectorContinuations CompleteUnion(TableDataSource dataSource, string prefix, bool grouped, bool inMemory, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			var shape = ShapeOfUnion(dataSource);
			var variables = VariablesOf(shape, let);
			return variables.Read(() => CompleteUnion(shape, prefix, grouped, inMemory, variables.Names));
		}

		private static SelectorContinuations CompleteUnion(UnionShape shape, string prefix, bool grouped, bool inMemory, SelectorNames names)
		{
			FunctionSet[] sets = inMemory ? [InMemoryFunctions.Set] : [];
			var root = grouped ? GroupOf(typeof(UnionRow)) : typeof(UnionRow);
			SelectorContinuations Run(string text)
			{
				try
				{
					var rewritten = UnionAliases.Rewrite(text, shape.ToSlot, "prefix");
					return AtPrefix(() => shape.Filter.Complete(root, rewritten, names, sets));
				}
				catch (QueryRequestException ex)
				{
					throw UnionAliases.Unslot(ex, shape.Slots);
				}
			}

			var partial = RowNames.Partial(prefix);
			var next = Run(partial is null ? prefix : prefix[..^partial.Length]);
			if (partial is not null)
			{
				IReadOnlyList<OperatorMatch> operators;
				try
				{
					operators = Run(prefix).Operators;
				}
				catch (QueryRequestException)
				{
					operators = [];
				}
				next = next with { Partial = partial, Operators = operators };
			}

			return WithoutRowFunctions(next, typeof(UnionRow)) with
			{
				Prefix = shape.Back(next.Prefix),
				Members = [.. next.Members
					.Select(m => shape.ToAlias.TryGetValue(m.Name, out var alias) ? m with { Name = alias, Text = alias } : m)
					.OrderBy(m => shape.Order(m.Name))],
			};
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
					return RowDispatch.Use(joined.Rows, new JoinedBranch(this, shaper, joined.Aliases, keys, path));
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
					var key = keys.Select(k => SelectorExpressions.CreateMemberAccess(row, shaper.PresetPolicy.Parse<T>(k.Field))).ToList();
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
						selector = shaper._policy.Parse<T>(rewritten);
					}
					catch (SelectorParseException ex)
					{
						throw InMemoryInBranch<T>(shaper._policy, rewritten) is { } inMemory
							? new QueryRequestException(columnPath, inMemory, ex) { SelectorCode = SelectorErrorCode.FunctionNotAvailable }
							: new QueryRequestException(columnPath, ex.Message, ex);
					}
					values[alias] = ConstantValues.Settle(GroupedRequests.BuildColumn(row, selector, rewritten, columnPath, shaper._options), columnPath);
				}

				var key = keyOf(row);
				if (key is null && !values.Values.Any(v => v is not null && ReadsRow(v, row)))
				{
					throw new QueryRequestException(path + ".columns",
						$"Every column of this branch is a literal or empty, and the source '{sourceName}' has no key, so the database can't append its rows. Fill a column from the source.");
				}
				return new UnionBranchPlan<T>(index, sourceName, rows, row, values, texts, key);
			}

			private static string? InMemoryInBranch<T>(SelectorPolicy policy, string text)
			{
				try
				{
					var selector = GroupedRequests.ParseColumn<T>(policy, text, null);
					return InMemoryFunctions.FirstStep(SelectorExpressions.CreateMemberAccess(Expression.Parameter(typeof(T), "x"), selector)) is { } step
						? $"'{step.Name}' is computed after the rows are read, and a branch's rows are read in the database. Use it in the union's columns, which are computed after the branches are stacked and ordered."
						: null;
				}
				catch (Exception ex) when (ex is SelectorParseException or InMemoryColumnException)
				{
					return null;
				}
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
				var fields = fallbackOrder?.Invoke(source) is { Count: > 0 } primaryKey ? shaper.AppOrder<T>(primaryKey, "The fallback order") : shaper.DefaultOrder<T>();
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
