using System.Globalization;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Linq;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private const string RowSetPath = DataSourcePath + ".rowSet";

		public ValueTask<TableQuery> QueryTableAsync(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder = null, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(request);
			return QueryDataSourceAsync(request, fallbackOrder, readRows: true, cancellationToken);
		}

		private async ValueTask<TableQuery> QueryDataSourceAsync(TableRequest request, Func<IQueryable, IReadOnlyList<OrderParameters>?>? fallbackOrder, bool readRows, CancellationToken cancellationToken)
		{
			var resolved = await ResolveAsync(request.DataSource, cancellationToken).ConfigureAwait(false);
			if (!ReferenceEquals(resolved, this))
			{
				return await resolved.QueryDataSourceAsync(request, fallbackOrder, readRows, cancellationToken).ConfigureAwait(false);
			}
			if (request.DataSource is not { } dataSource || _context is null)
			{
				return QueryNamedTable(request, fallbackOrder, stableOrder: readRows);
			}
			if (dataSource.Blend is not null)
			{
				return await QueryBlendAsync(request, dataSource, fallbackOrder, readRows, cancellationToken).ConfigureAwait(false);
			}
			if (dataSource.RowSet is null)
			{
				return QueryNamedTable(request, fallbackOrder, stableOrder: readRows);
			}
			var key = CheckRowSet(dataSource);
			var rowSet = await LoadRowSet(key, cancellationToken).ConfigureAwait(false);
			return QueryRowSet(request, rowSet.Columns, readRows ? ReadRows(rowSet, key) : []);
		}

		internal async ValueTask CheckTableAsync(TableRequest request, CancellationToken cancellationToken)
		{
			ArgumentNullException.ThrowIfNull(request);
			_ = await QueryDataSourceAsync(request, fallbackOrder: null, readRows: false, cancellationToken).ConfigureAwait(false);
		}

		public async ValueTask<SelectorContinuations> CompleteAsync(TableDataSource dataSource, string prefix, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null, CancellationToken cancellationToken = default)
			=> await CompleteOnAsync(dataSource, prefix, grouped, inMemory: false, let, cancellationToken).ConfigureAwait(false);

		public async ValueTask<SelectorContinuations> CompleteWithInMemoryAsync(TableDataSource dataSource, string prefix, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null, CancellationToken cancellationToken = default)
			=> await CompleteOnAsync(dataSource, prefix, grouped, inMemory: true, let, cancellationToken).ConfigureAwait(false);

		public async ValueTask<QueryDescription> DescribeSourceAsync(TableDataSource dataSource, string? from = null, int depth = 2, bool grouped = false, IReadOnlyDictionary<string, QueryVariable>? let = null, CancellationToken cancellationToken = default)
		{
			ArgumentNullException.ThrowIfNull(dataSource);
			from ??= string.Empty;
			QueryDescriber.CheckDepth(depth, from, _options);
			if (grouped)
			{
				GroupedFrom(from);
			}
			var resolved = await ResolveAsync(dataSource, cancellationToken).ConfigureAwait(false);
			if (!ReferenceEquals(resolved, this))
			{
				return await resolved.DescribeSourceAsync(dataSource, from, depth, grouped, let, cancellationToken).ConfigureAwait(false);
			}
			if (dataSource.Blend is null && dataSource.RowSet is null)
			{
				return DescribeDataSource(dataSource, from, depth, grouped, let);
			}
			var described = (await DescribeInMemoryRows(dataSource, from, Math.Max(depth, 1), grouped, let, cancellationToken).ConfigureAwait(false))
				.Of(dataSource.Blend is null ? DataSourceKind.RowSet : DataSourceKind.Blend);
			return depth == 0 ? described.With(from, []) : described;
		}

		private async ValueTask<QueryDescription> DescribeInMemoryRows(TableDataSource dataSource, string from, int depth, bool grouped, IReadOnlyDictionary<string, QueryVariable>? let, CancellationToken cancellationToken)
		{
			if (dataSource.Blend is not null)
			{
				RequireRowSetContext();
				return await DescribeBlend(dataSource, from, depth, grouped, let, cancellationToken).ConfigureAwait(false);
			}
			var key = CheckRowSet(dataSource);
			RequireRowSetContext();
			var columns = (await LoadRowSet(key, cancellationToken).ConfigureAwait(false)).Columns;
			if (from.Length == 0)
			{
				return QueryDescriber.OfRowSet(columns, from, _options.InMemory(_appPolicy));
			}
			var variables = RowSetVariables(columns, let);
			return variables.Read(() => DescribeRowSetSelector(columns, from, depth, grouped, variables.Names));
		}

		private QueryDescription DescribeRowSetSelector(IReadOnlyList<string> columns, string from, int depth, bool grouped, SelectorNames names)
		{
			var slots = Slots(columns);
			var columnOf = slots.ToDictionary(s => s.Value, s => s.Key, StringComparer.Ordinal);
			QueryDescription described;
			try
			{
				var rewritten = UnionAliases.Rewrite(from, slots, "from", UnknownRowSetColumn);
				described = DescribeOn(grouped ? GroupOf(typeof(TextRow)) : typeof(TextRow), _appPolicy.And(RowSetFilter(slots, index: false)), _options.InMemory(_appPolicy),
					searchable: true, rewritten, depth, names, InMemoryFunctions.RowFunctions);
			}
			catch (QueryRequestException ex)
			{
				throw Unslot(ex, columns);
			}
			string Back(string selector) => SlotName().Replace(selector, m => columnOf.GetValueOrDefault(m.Value, m.Value));
			if (grouped)
			{
				return described.OnGroup(from, typeof(TextRow), Back);
			}
			return described.With(from, [.. described.Fields.Select(f => f.Renamed(f.Name, Back))]);
		}

		private async ValueTask<SelectorContinuations> CompleteOnAsync(TableDataSource dataSource, string prefix, bool grouped, bool inMemory, IReadOnlyDictionary<string, QueryVariable>? let, CancellationToken cancellationToken)
		{
			ArgumentNullException.ThrowIfNull(dataSource);
			ArgumentNullException.ThrowIfNull(prefix);
			var resolved = await ResolveAsync(dataSource, cancellationToken).ConfigureAwait(false);
			if (!ReferenceEquals(resolved, this))
			{
				return await resolved.CompleteOnAsync(dataSource, prefix, grouped, inMemory, let, cancellationToken).ConfigureAwait(false);
			}
			if (dataSource.Blend is not null)
			{
				RequireRowSetContext();
				return await CompleteBlend(dataSource, prefix, grouped, inMemory, let, cancellationToken).ConfigureAwait(false);
			}
			if (dataSource.RowSet is null)
			{
				return CompleteOn(dataSource, prefix, grouped, inMemory, let);
			}
			var key = CheckRowSet(dataSource);
			RequireRowSetContext();
			var columns = (await LoadRowSet(key, cancellationToken).ConfigureAwait(false)).Columns;
			var variables = RowSetVariables(columns, let);
			return variables.Read(() => CompleteRowSet(columns, prefix, grouped, inMemory, variables.Names));
		}

		private VariableTypes RowSetVariables(IReadOnlyList<string> columns, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			var slots = Slots(columns);
			using (InMemoryFunctions.EverythingInMemory())
			{
				return VariableTypes.Of(typeof(TextRow), let, _appPolicy.And(RowSetFilter(slots, index: false)), _options,
					(text, path) => UnionAliases.Rewrite(text, slots, path, UnknownRowSetColumn), ex => Unslot(ex, columns));
			}
		}

		private void RequireRowSetContext()
		{
			if (_context is null)
			{
				throw new InvalidOperationException("A row set or a blend is described and completed on a shaper bound with WithContext, as its table requests are read.");
			}
		}

		private static string CheckRowSet(TableDataSource dataSource)
		{
			CheckKinds(dataSource, DataSourcePath);
			if (dataSource.Join.Count > 0)
			{
				throw new QueryRequestException(DataSourcePath + ".join", "A row set has no relations to join.");
			}
			if (string.IsNullOrWhiteSpace(dataSource.RowSet))
			{
				throw new QueryRequestException(RowSetPath, "The row set needs a key.");
			}
			return dataSource.RowSet;
		}

		private async ValueTask<RowSet> LoadRowSet(string key, CancellationToken cancellationToken)
		{
			var resolver = _sources.RowSets ?? throw new QueryRequestException(RowSetPath, NoRowSet(key));
			var rowSet = await resolver.Resolve(_context!, key, cancellationToken).ConfigureAwait(false) ?? throw new QueryRequestException(RowSetPath, NoRowSet(key));
			CheckColumns(rowSet, key);
			return rowSet;
		}

		private static string NoRowSet(string key) => $"There's no row set '{key}'.";

		private void CheckColumns(RowSet rowSet, string key)
		{
			var columns = rowSet.Columns ?? throw new InvalidOperationException($"The row set '{key}' has no column list.");
			if (columns.Count == 0)
			{
				throw new InvalidOperationException($"The row set '{key}' has no columns.");
			}
			if (columns.Count > _options.MaxRowSetColumns)
			{
				throw new InvalidOperationException($"The row set '{key}' has {columns.Count} columns, and a row set can have at most {_options.MaxRowSetColumns} ({nameof(QueryShaperOptions.MaxRowSetColumns)}).");
			}
			var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
			for (var i = 0; i < columns.Count; i++)
			{
				var name = columns[i];
				if (name is null || !ColumnName().IsMatch(name) || name is "true" or "false" or "null")
				{
					throw new InvalidOperationException(
						$"The row set '{key}' has a column {i} named '{name}', which isn't a valid name: use a letter or '_', then letters, digits or '_'.");
				}
				if (!seen.Add(name))
				{
					throw new InvalidOperationException($"The row set '{key}' has two columns named '{name}'; names are compared ignoring case.");
				}
			}
		}

		private List<TextRow> ReadRows(RowSet rowSet, string key)
		{
			var rows = new List<TextRow>(rowSet.Rows is ICollection<string?[]> known ? Math.Min(known.Count, _options.MaxRowSetRows) : 0);
			var width = rowSet.Columns.Count;
			foreach (var values in rowSet.Rows ?? throw new InvalidOperationException($"The row set '{key}' has no rows list."))
			{
				if (rows.Count == _options.MaxRowSetRows)
				{
					throw new QueryRequestException(RowSetPath,
						$"The row set '{key}' has more than {_options.MaxRowSetRows.ToString("N0", CultureInfo.InvariantCulture)} rows.");
				}
				if (values is null || values.Length != width)
				{
					throw new InvalidOperationException(
						$"The row set '{key}' has {width} columns, and its row {rows.Count} has {(values is null ? "no values" : $"{values.Length} values")}.");
				}
				rows.Add(new TextRow(rows.Count, values));
			}
			return rows;
		}

		private TableQuery QueryRowSet(TableRequest request, IReadOnlyList<string> columns, List<TextRow> rows)
		{
			if (!string.IsNullOrWhiteSpace(request.Search))
			{
				if (request.Search.Length > _options.MaxSearchLength)
				{
					throw new QueryRequestException("search", $"The search can be at most {_options.MaxSearchLength} characters long, not {request.Search.Length}.");
				}
				var term = request.Search.Trim();
				rows = [.. rows.Where(row => Enumerable.Range(0, columns.Count).Any(i => row.Slot(i)?.Contains(term, StringComparison.OrdinalIgnoreCase) == true))];
			}

			var slots = Slots(columns);
			var rewritten = UnionAliases.Rewrite(request, slots, UnknownRowSetColumn);
			var shaper = new DefaultQueryShaper(this, _appPolicy.And(RowSetFilter(slots, index: true)), null, _options.InMemory(_appPolicy));
			TableQuery table;
			using (InMemoryFunctions.EverythingInMemory())
			{
				try
				{
					table = shaper.QueryTable(rows.AsQueryable(), rewritten, [new OrderParameters(nameof(TextRow.Index))], stableOrder: true).ForInMemoryRead();
				}
				catch (QueryRequestException ex)
				{
					throw Unslot(ex, columns);
				}
			}

			string[] names = [.. request.GroupBy, .. request.Columns];
			return names.Length == table.Columns.Count
				? table.WithColumns([.. table.Columns.Select((c, i) => c with { Selector = names[i] })])
				: table;
		}

		private SelectorContinuations CompleteRowSet(IReadOnlyList<string> columns, string prefix, bool grouped, bool inMemory, SelectorNames names)
		{
			var slots = Slots(columns);
			var columnOf = slots.ToDictionary(s => s.Value, s => s.Key, StringComparer.Ordinal);
			var filter = _appPolicy.And(RowSetFilter(slots, index: false));
			var root = grouped ? GroupOf(typeof(TextRow)) : typeof(TextRow);
			var set = inMemory ? InMemoryFunctions.Set : InMemoryFunctions.RowFunctions;
			SelectorContinuations Run(string text) => AtPrefix(() => filter.Complete(root, UnionAliases.Rewrite(text, slots, "prefix", UnknownRowSetColumn), names, set));

			var partial = TrailingName().Match(prefix) is { Success: true } name && UnionAliases.IsHead(prefix, name.Index) ? name.Value : null;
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

			return WithoutRowFunctions(next, typeof(TextRow)) with
			{
				Prefix = SlotName().Replace(next.Prefix, m => columnOf.GetValueOrDefault(m.Value, m.Value)),
				Members = [.. next.Members.Select(m => columnOf.TryGetValue(m.Name, out var column) ? m with { Name = column, Text = column } : m)],
			};
		}

		private static Dictionary<string, string> Slots(IReadOnlyList<string> columns)
			=> columns.Select((name, i) => (name, i)).ToDictionary(c => c.name, c => "S" + c.i.ToString(CultureInfo.InvariantCulture), StringComparer.Ordinal);

		private static SelectorPolicy RowSetFilter(IReadOnlyDictionary<string, string> slots, bool index)
		{
			var allowed = slots.Values.ToHashSet(StringComparer.Ordinal);
			if (index)
			{
				allowed.Add(nameof(TextRow.Index));
			}
			return SelectorPolicy.All.Only((type, property) => type != typeof(TextRow) || allowed.Contains(property.Name));
		}

		private static string UnknownRowSetColumn(string name) => $"'{name}' isn't a column of the row set.";

		private static QueryRequestException Unslot(QueryRequestException ex, IReadOnlyList<string> columns)
		{
			var detail = SlotName().Replace(ex.Detail, m => int.TryParse(m.Value.AsSpan(1), NumberStyles.None, CultureInfo.InvariantCulture, out var i) && i < columns.Count ? columns[i] : m.Value);
			detail = detail.Replace(nameof(TextRow), "row set", StringComparison.Ordinal);
			return new QueryRequestException(ex.Path, detail, ex.InnerException);
		}

		[GeneratedRegex(@"^[A-Za-z_][A-Za-z0-9_]*$")]
		private static partial Regex ColumnName();

		[GeneratedRegex(@"\bS\d{1,2}\b")]
		private static partial Regex SlotName();
	}
}
