using System.Reflection;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private static readonly MethodInfo DescribeFieldsMethod = typeof(DefaultQueryShaper).GetMethods()
			.Single(m => m.Name == nameof(DescribeFields) && m.IsGenericMethodDefinition);

		public SelectorContinuations Complete(TableDataSource dataSource, string prefix, bool grouped = false) => CompleteOn(dataSource, prefix, grouped, inMemory: false);

		public SelectorContinuations CompleteWithInMemory(TableDataSource dataSource, string prefix, bool grouped = false) => CompleteOn(dataSource, prefix, grouped, inMemory: true);

		public QueryDescription DescribeSource(TableDataSource dataSource, string? from = null, int depth = 2)
		{
			ArgumentNullException.ThrowIfNull(dataSource);
			from ??= string.Empty;
			QueryDescriber.CheckDepth(depth, from, _options);
			var described = DescribeRows(dataSource, from, Math.Max(depth, 1));
			return depth == 0 ? described.With(from, []) : described;
		}

		private QueryDescription DescribeRows(TableDataSource dataSource, string from, int depth)
		{
			if (dataSource is { Blend: null, RowSet: null, Union: not null })
			{
				return DescribeUnion(dataSource, from, depth).Of(DataSourceKind.Union);
			}
			var (source, joined) = RowsOf(dataSource);
			if (joined is null)
			{
				return source.Use(new SourceDescriber(this, from, depth));
			}

			var dot = from.IndexOf('.');
			var head = dot < 0 ? from : from[..dot];
			var side = joined.Sides.Skip(1).FirstOrDefault(s => s.Alias == head);
			if (side is null)
			{
				var description = source.Use(new SourceDescriber(this, from, depth));
				if (from.Length > 0)
				{
					return description;
				}
				var aliases = joined.Sides.Skip(1).Select(s =>
				{
					var fields = depth > 1 ? DescribeFields(s.Type, null, depth - 1).Fields : [];
					var hasMore = depth == 1 && DescribeFields(s.Type, null, 1).Fields.Count > 0;
					return QueryDescriber.JoinField(s.Alias!, s.Type, s.Kind, fields, hasMore, _options);
				});
				return QueryDescriber.Joined(description, [.. aliases]);
			}

			var rest = dot < 0 ? null : from[(dot + 1)..];
			var sideDescription = DescribeFields(side.Type, rest, depth);
			return QueryDescriber.OfSide(source.Use(new SourceType()), from, side.Alias!, side.Type, sideDescription, source.Use(new SourceSearchable(this)), _options);
		}

		private QueryDescription DescribeFields(Type type, string? from, int depth)
		{
			try
			{
				return (QueryDescription)DescribeFieldsMethod.MakeGenericMethod(type).Invoke(this, [from, depth])!;
			}
			catch (TargetInvocationException ex) when (ex.InnerException is not null)
			{
				System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
				throw;
			}
		}

		private (NamedSource Source, JoinedRows? Joined) RowsOf(TableDataSource dataSource)
		{
			if (dataSource.Blend is not null)
			{
				CheckBlend(dataSource, null);
				throw ReadAsync();
			}
			if (dataSource.RowSet is not null)
			{
				CheckRowSet(dataSource);
				throw ReadAsync();
			}
			var source = FindSource(dataSource, DataSourcePath, "The data source needs a 'source', a 'rowSet' or a 'blend'.");
			if (dataSource.Join.Count == 0)
			{
				return (source, null);
			}
			if (_context is null)
			{
				throw new InvalidOperationException("A data source with joins is described and completed on a shaper bound with WithContext, as its table requests are read.");
			}
			return (source, source.Use(_context, new JoinUser(this, source.Name, dataSource.Join)));
		}

		private sealed class JoinUser(DefaultQueryShaper shaper, string sourceName, IReadOnlyList<TableJoin> joins) : ISourceUser<JoinedRows>
		{
			public JoinedRows Use<T>(IQueryable<T> source)
				=> shaper.JoinRows(source, sourceName, joins, DataSourcePath + ".join", DataSourcePath + ".source", fallbackOrder: null);
		}

		private sealed class SourceType : ISourceTypeUser<Type>
		{
			public Type Use<T>() => typeof(T);
		}

		private sealed class SourceSearchable(DefaultQueryShaper shaper) : ISourceTypeUser<bool>
		{
			public bool Use<T>() => shaper.IsSearchable<T>();
		}

		private SelectorContinuations CompleteOn(TableDataSource dataSource, string prefix, bool grouped, bool inMemory)
		{
			ArgumentNullException.ThrowIfNull(dataSource);
			ArgumentNullException.ThrowIfNull(prefix);
			if (dataSource is { Blend: null, RowSet: null, Union: not null })
			{
				return CompleteUnion(dataSource, prefix, grouped, inMemory);
			}
			var (source, joined) = RowsOf(dataSource);
			var sourceType = source.Use(new SourceType());
			if (joined is null)
			{
				var root = grouped ? GroupOf(sourceType) : sourceType;
				return inMemory ? CompleteWithInMemory(root, prefix) : Complete(root, prefix);
			}

			var filter = ForJoins()._memberFilter;
			var rowType = joined.Rows.ElementType;
			var rootType = grouped ? GroupOf(rowType) : rowType;
			var aliases = joined.Aliases;
			SelectorContinuations Run(string text, Type? on = null)
			{
				try
				{
					return AtPrefix(() => inMemory ? filter.CompleteWith(on ?? rootType, text, InMemoryFunctions.Set) : filter.Complete(on ?? rootType, text));
				}
				catch (QueryRequestException ex)
				{
					throw aliases.Unalias(ex);
				}
			}

			var partial = TrailingName().Match(prefix) is { Success: true } name && UnionAliases.IsHead(prefix, name.Index) ? name.Value : null;
			var next = Run(aliases.Rewrite(partial is null ? prefix : prefix[..^partial.Length]));
			if (partial is not null)
			{
				IReadOnlyList<OperatorMatch> operators;
				try
				{
					operators = Run(aliases.Rewrite(prefix)).Operators;
				}
				catch (QueryRequestException)
				{
					operators = [];
				}
				next = next with { Partial = partial, Operators = operators };
			}

			var argument = next.Argument is { ScopeType: { } scope } a && (scope == rowType || scope == rootType)
				? a with { ScopeType = scope == rowType ? sourceType : GroupOf(sourceType) }
				: next.Argument;
			var scopeType = next.Argument is null ? rootType : next.Argument.ScopeType;
			var onRow = scopeType == rowType || (scopeType is not null && scopeType == rootType);
			var top = onRow && (next.Separator == SelectorSeparator.None
				? next.Members.Count > 0
				: next.Separator == SelectorSeparator.Dot && next.Prefix == aliases.SourcePath);
			if (!top)
			{
				return next with { Prefix = aliases.ClientPrefix(next.Prefix), Argument = argument };
			}

			var members = Run(aliases.SourcePath + ".", scopeType).Members
				.Concat(joined.Sides.Skip(1).Select(s => new MemberContinuation(s.Alias!, s.Alias!, s.Type, scopeType == rowType ? s.Type : typeof(IEnumerable<>).MakeGenericType(s.Type))))
				.ToList();
			return new SelectorContinuations(string.Empty, SelectorSeparator.None, next.Partial, null, members, [])
			{
				Argument = argument,
				InStringLiteral = next.InStringLiteral,
				Operators = next.Operators,
			};
		}

		private static Type GroupOf(Type row) => typeof(IGrouping<,>).MakeGenericType(typeof(Linq.GroupByKeys), row);

		[GeneratedRegex(@"(?<![\w@.])@?[A-Za-z_]\w*$")]
		private static partial Regex TrailingName();
	}
}
