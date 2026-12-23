using System.Reflection;
using System.Text.RegularExpressions;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.PropertySelectors.Registration;
using Steverzag.QueryShaper.Configuration;

namespace Steverzag.QueryShaper
{
	internal sealed partial class DefaultQueryShaper
	{
		private static readonly MethodInfo DescribeFieldsMethod = typeof(DefaultQueryShaper).GetMethods(BindingFlags.NonPublic | BindingFlags.Instance)
			.Single(m => m.Name == nameof(DescribeFields) && m.IsGenericMethodDefinition);

		private QueryDescription DescribeDataSource(TableDataSource dataSource, string from, int depth, bool grouped, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			var described = DescribeRows(dataSource, from, Math.Max(depth, 1), grouped, let);
			return depth == 0 ? described.With(from, []) : described;
		}

		private QueryDescription DescribeRows(TableDataSource dataSource, string from, int depth, bool grouped, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			if (InStoreOf(dataSource) is var inStore && inStore != this)
			{
				return inStore.DescribeRows(dataSource, from, depth, grouped, let);
			}
			if (dataSource is { Blend: null, RowSet: null, Union: not null })
			{
				return DescribeUnion(dataSource, from, depth, grouped, let).Of(DataSourceKind.Union);
			}
			var (source, joined) = RowsOf(dataSource);
			return DescribeNamed(source, joined, from, depth, grouped, let);
		}

		private VariableTypes VariablesOf(NamedSource source, JoinedRows? joined, IReadOnlyDictionary<string, QueryVariable>? let)
			=> joined is null
				? VariableTypes.Of(source.Use(new SourceType()), let, _policy, _options)
				: VariableTypes.Of(joined.Rows.ElementType, let, _policy, _options, (text, _) => joined.Aliases.Rewrite(text), joined.Aliases.Unalias);

		private QueryDescription DescribeNamed(NamedSource source, JoinedRows? joined, string from, int depth, bool grouped, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			var variables = VariablesOf(source, joined, let);
			return variables.Read(() => grouped
				? DescribeGroup(source, joined, from, depth, variables.Names)
				: DescribeNamed(source, joined, from, depth, variables.Names));
		}

		private QueryDescription DescribeNamed(NamedSource source, JoinedRows? joined, string from, int depth, SelectorNames names)
		{
			if (joined is null)
			{
				return source.Use(new SourceDescriber(this, from, depth, names));
			}

			var dot = from.IndexOf('.');
			var head = dot < 0 ? from : from[..dot];
			var side = joined.Sides.Skip(1).FirstOrDefault(s => s.Alias == head);
			if (side is null)
			{
				var description = source.Use(new SourceDescriber(this, from, depth, names));
				if (from.Length > 0)
				{
					return description;
				}
				var aliases = joined.Sides.Skip(1).Select(s =>
				{
					var fields = depth > 1 ? DescribeFields(s.Type, null, depth - 1).Fields : [];
					var hasMore = depth == 1 && DescribeFields(s.Type, null, 1).Fields.Count > 0;
					return QueryDescriber.JoinField(s.Alias!, s.Type, s.Kind, fields, hasMore, _policy, _options);
				});
				return QueryDescriber.Joined(description, [.. aliases]);
			}

			var rest = dot < 0 ? null : from[(dot + 1)..];
			var sideDescription = DescribeFields(side.Type, rest, depth, names);
			return QueryDescriber.OfSide(source.Use(new SourceType()), from, side.Alias!, side.Type, sideDescription, source.Use(new SourceSearchable(this)), _policy, _options);
		}

		private static string GroupedFrom(string? from)
			=> string.IsNullOrWhiteSpace(from)
				? throw new QueryRequestException("from", "Give the selector to describe on the group, such as 'Count()'.")
				: from;

		private QueryDescription DescribeGroup(NamedSource source, JoinedRows? joined, string from, int depth, SelectorNames names)
		{
			var type = source.Use(new SourceType());
			var searchable = source.Use(new SourceSearchable(this));
			if (joined is null)
			{
				return DescribeOn(GroupOf(type), _policy, _options, searchable, from, depth, names).OnGroup(from, type);
			}
			try
			{
				return DescribeOn(GroupOf(joined.Rows.ElementType), _policy, _options, searchable, joined.Aliases.Rewrite(from), depth, names)
					.OnGroup(from, type, joined.Aliases.ClientPrefix);
			}
			catch (QueryRequestException ex)
			{
				throw joined.Aliases.Unalias(ex);
			}
		}

		private static readonly MethodInfo DescribeOnMethod = typeof(DefaultQueryShaper).GetMethod(nameof(DescribeOnType), BindingFlags.NonPublic | BindingFlags.Static)!;

		private static QueryDescription DescribeOn(Type root, SelectorPolicy policy, QueryShaperOptions options, bool searchable, string from, int depth, SelectorNames names, params FunctionSet[]? sets)
		{
			try
			{
				return (QueryDescription)DescribeOnMethod.MakeGenericMethod(root).Invoke(null, [policy, options, searchable, from, depth, names, sets is { Length: > 0 } ? sets : null])!;
			}
			catch (TargetInvocationException ex) when (ex.InnerException is not null)
			{
				System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
				throw;
			}
		}

		private static QueryDescription DescribeOnType<T>(SelectorPolicy policy, QueryShaperOptions options, bool searchable, string from, int depth, SelectorNames names, FunctionSet[]? sets)
			=> QueryDescriber.DescribeFields<T>(policy, options, searchable, from, depth, sets: sets, names: names);

		private static SelectorContinuations WithoutRowFunctions(SelectorContinuations next, Type rowType)
		{
			bool GivesRows(Type? type) => type is not null && (type == rowType || type.GenericTypeArguments.Any(GivesRows));
			// CountDistinct() on whole rows doesn't translate over a join or a union; it's for a value, as in Price|CountDistinct().
			return next.Separator != SelectorSeparator.None ? next
				: next with { Functions = [.. next.Functions.Where(f => !GivesRows(f.ResultType) && !(f.Function.IsBuiltIn && f.Function.Name == SelectorDefaults.CountDistinctAggregateFunction))] };
		}

		private QueryDescription DescribeFields(Type type, string? from, int depth, SelectorNames? names = null)
		{
			try
			{
				return (QueryDescription)DescribeFieldsMethod.MakeGenericMethod(type).Invoke(this, [from, depth, names])!;
			}
			catch (TargetInvocationException ex) when (ex.InnerException is not null)
			{
				System.Runtime.ExceptionServices.ExceptionDispatchInfo.Throw(ex.InnerException);
				throw;
			}
		}

		private (NamedSource Source, JoinedRows? Joined) RowsOf(TableDataSource dataSource)
		{
			var source = FindSource(dataSource, DataSourcePath, "The data source needs a 'source', a 'rowSet' or a 'blend'.");
			if (dataSource.Join.Count == 0)
			{
				return (source, null);
			}
			if (_context is null)
			{
				throw new InvalidOperationException("A data source with joins is described and completed on a shaper bound with WithContext, as its table requests are read.");
			}
			return (source, UseSource(source, new JoinUser(this, source.Name, dataSource.Join)));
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

		private SelectorContinuations CompleteOn(TableDataSource dataSource, string prefix, bool grouped, bool inMemory, IReadOnlyDictionary<string, QueryVariable>? let)
		{
			ArgumentNullException.ThrowIfNull(dataSource);
			ArgumentNullException.ThrowIfNull(prefix);
			if (InStoreOf(dataSource) is var inStore && inStore != this)
			{
				return inStore.CompleteOn(dataSource, prefix, grouped, inMemory, let);
			}
			if (dataSource is { Blend: null, RowSet: null, Union: not null })
			{
				return CompleteUnion(dataSource, prefix, grouped, inMemory, let);
			}
			var (source, joined) = RowsOf(dataSource);
			var variables = VariablesOf(source, joined, let);
			return variables.Read(() => CompleteNamed(source, joined, prefix, grouped, inMemory, variables.Names));
		}

		private SelectorContinuations CompleteNamed(NamedSource source, JoinedRows? joined, string prefix, bool grouped, bool inMemory, SelectorNames names)
		{
			FunctionSet[] sets = inMemory ? [InMemoryFunctions.Set] : [];
			var sourceType = source.Use(new SourceType());
			if (joined is null)
			{
				var root = grouped ? GroupOf(sourceType) : sourceType;
				return WithoutRowFunctions(AtPrefix(() => _policy.Complete(root, prefix, names, sets)), sourceType);
			}

			var filter = _policy;
			var rowType = joined.Rows.ElementType;
			var rootType = grouped ? GroupOf(rowType) : rowType;
			var aliases = joined.Aliases;
			SelectorContinuations Run(string text, Type? on = null)
			{
				try
				{
					return AtPrefix(() => filter.Complete(on ?? rootType, text, names, sets));
				}
				catch (QueryRequestException ex)
				{
					throw aliases.Unalias(ex);
				}
			}

			Type? InClientTerms(Type? type) => type == rowType ? sourceType : type == rootType ? GroupOf(sourceType) : type;

			// After a joined row, as in $root. or Where(…)|, the members are the source's fields and the aliases, not the pair's.
			if (RowMemberStart().Match(prefix) is { Success: true } start)
			{
				var typed = start.Groups[1].Value;
				var text = aliases.Rewrite(prefix[..^typed.Length]);
				var after = Run(text);
				if (!after.InStringLiteral && after.Separator != SelectorSeparator.None && (after.ChainType == rowType || after.ElementType == rowType))
				{
					return after with
					{
						Prefix = aliases.ClientPrefix(after.Prefix),
						Partial = typed,
						ChainType = InClientTerms(after.ChainType) is { } chain && chain != after.ChainType ? chain : typeof(IEnumerable<>).MakeGenericType(sourceType),
						Members = [.. Run(text + aliases.SourcePath + ".").Members,
							.. joined.Sides.Skip(1).Select(s => new MemberContinuation(s.Alias!, s.Alias!, s.Type, after.ChainType == rowType ? s.Type : typeof(IEnumerable<>).MakeGenericType(s.Type)))],
						Argument = after.Argument is { } within ? within with { ScopeType = InClientTerms(within.ScopeType) } : null,
						Operators = typed.Length == 0 ? after.Operators : OperatorsAfter(prefix),
					};
				}
			}

			IReadOnlyList<OperatorMatch> OperatorsAfter(string text)
			{
				try
				{
					return Run(aliases.Rewrite(text)).Operators;
				}
				catch (QueryRequestException)
				{
					return [];
				}
			}

			var partial = TrailingName().Match(prefix) is { Success: true } name && RowNames.IsHead(prefix, name.Index) ? name.Value : null;
			var next = Run(aliases.Rewrite(partial is null ? prefix : prefix[..^partial.Length]));
			if (partial is not null)
			{
				next = next with { Partial = partial, Operators = OperatorsAfter(prefix) };
			}
			next = next with { ElementReferenceType = InClientTerms(next.ElementReferenceType), RootReferenceType = InClientTerms(next.RootReferenceType) };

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
			return new SelectorContinuations(string.Empty, SelectorSeparator.None, next.Partial, null, members, next.Separator == SelectorSeparator.None ? WithoutRowFunctions(next, rowType).Functions : [])
			{
				Argument = argument,
				InStringLiteral = next.InStringLiteral,
				Operators = next.Operators,
				Names = next.Names,
				ElementReferenceType = next.ElementReferenceType,
				RootReferenceType = next.RootReferenceType,
			};
		}

		private static Type GroupOf(Type row) => typeof(IGrouping<,>).MakeGenericType(typeof(Linq.GroupByKeys), row);

		[GeneratedRegex(@"(?<![\w@.])@?[A-Za-z_]\w*$")]
		private static partial Regex TrailingName();

		[GeneratedRegex(@"(?:\||\$(?:root)?\.)\s*(@?\w*)$")]
		private static partial Regex RowMemberStart();
	}
}
