using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper.Linq;
using System.Collections.Concurrent;
using System.Linq.Expressions;
using System.Runtime.CompilerServices;

namespace Steverzag.QueryShaper.Configuration
{
	/// <summary>
	/// The base search configured for each type. <c>AddQueryShaper</c> registers one, filled from
	/// <c>ConfigureSearch&lt;T&gt;</c>, as <see cref="IBaseSearchConfiguration"/>.
	/// </summary>
	public sealed class BaseSearchConfiguration : IBaseSearchConfiguration
	{
		private readonly Dictionary<Type, LambdaExpression> _expressions = [];
		private readonly Dictionary<Type, (string[] Lookups, bool CaseSensitive, bool IgnoreAccents, SelectorPolicy Functions)> _lookups = [];
		private readonly ConditionalWeakTable<SelectorPolicy, ConcurrentDictionary<Type, LambdaExpression?>> _filtered = [];

		/// <summary>Configures the search for <typeparamref name="T"/> as an expression of the row and the search text.</summary>
		/// <remarks>
		/// The expression isn't checked: what it matches is up to its author, and an <c>IQueryShaper</c> doesn't check it
		/// against its selector policy. It replaces any search configured for <typeparamref name="T"/>.
		/// </remarks>
		/// <typeparam name="T">The type to search.</typeparam>
		/// <param name="globalSearchExpression">The search, such as <c>(p, s) => p.Name.Contains(s) || p.Email.StartsWith(s)</c>.</param>
		/// <returns>This configuration, to chain more calls.</returns>
		public BaseSearchConfiguration Configure<T>(Expression<Func<T, string, bool>> globalSearchExpression)
		{
			_expressions[typeof(T)] = globalSearchExpression;
			_lookups.Remove(typeof(T));
			_filtered.Clear();
			return this;
		}

		/// <summary>
		/// Configures the search for <typeparamref name="T"/>: a row matches when any lookup contains the search text,
		/// ignoring case unless <paramref name="caseSensitive"/> is set. It replaces any search configured for <typeparamref name="T"/>.
		/// </summary>
		/// <remarks>
		/// Ignoring case, a lookup matches when it contains the text as written, or when its lowercase form contains the
		/// text's. The database lowercases the column, so which letters fold is the provider's rule; SQLite's
		/// <c>lower()</c> folds ASCII letters only. An <c>IQueryShaper</c> searches only the lookups its selector policy
		/// allows.
		/// </remarks>
		/// <typeparam name="T">The type to search.</typeparam>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>, such as <c>Name</c> or <c>Description|Coalesce("")</c>.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text as written.</param>
		/// <returns>This configuration, to chain more calls.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public BaseSearchConfiguration Configure<T>(IEnumerable<string> searchLookups, bool caseSensitive = false)
			=> Configure<T>(searchLookups, caseSensitive, ignoreAccents: false);

		/// <summary>
		/// Configures the search for <typeparamref name="T"/>, as <see cref="Configure{T}(IEnumerable{string}, bool)"/> does,
		/// optionally ignoring accents. It replaces any search configured for <typeparamref name="T"/>.
		/// </summary>
		/// <remarks>
		/// With <paramref name="ignoreAccents"/>, each lookup and the search text are wrapped in
		/// <see cref="SearchText.FoldAccents"/>, so <c>jose</c> finds <c>José</c>. A shaper folds them as its preset's
		/// <see cref="QueryPreset.FoldAccents"/> says, and fails to start with a preset that can't (SQLite's).
		/// </remarks>
		/// <typeparam name="T">The type to search.</typeparam>
		/// <param name="searchLookups">Selectors whose type is <see cref="string"/>.</param>
		/// <param name="caseSensitive"><see langword="true"/> to match only the text's case as written.</param>
		/// <param name="ignoreAccents"><see langword="true"/> to match letters whatever their accents.</param>
		/// <returns>This configuration, to chain more calls.</returns>
		/// <exception cref="ArgumentException">A lookup isn't a string, or isn't a valid selector for <typeparamref name="T"/>.</exception>
		public BaseSearchConfiguration Configure<T>(IEnumerable<string> searchLookups, bool caseSensitive, bool ignoreAccents)
			=> Configure<T>(searchLookups, caseSensitive, ignoreAccents, SelectorPolicy.All);

		internal BaseSearchConfiguration Configure<T>(IEnumerable<string> searchLookups, bool caseSensitive, bool ignoreAccents, SelectorPolicy functions)
		{
			ArgumentNullException.ThrowIfNull(searchLookups);
			string[] lookups = [.. searchLookups];
			_expressions[typeof(T)] = Build<T>(lookups, caseSensitive, ignoreAccents, functions);
			_lookups[typeof(T)] = (lookups, caseSensitive, ignoreAccents, functions);
			_filtered.Clear();
			return this;
		}

		/// <inheritdoc/>
		public bool HasConfiguration<T>() => _expressions.ContainsKey(typeof(T));

		/// <inheritdoc/>
		public Expression<Func<T, bool>> GetSearchPredicate<T>(string searchValue) => Bind(GetSearchExpression<T>(), searchValue);

		/// <inheritdoc/>
		public bool TryGetSearchPredicate<T>(string searchValue, out Expression<Func<T, bool>>? predicate)
		{
			if (!HasConfiguration<T>())
			{
				predicate = null;
				return false;
			}

			predicate = GetSearchPredicate<T>(searchValue);
			return true;
		}

		internal bool IgnoresAccents => _lookups.Values.Any(lookup => lookup.IgnoreAccents);

		internal bool IgnoresAccentsOn(Type type) => _lookups.TryGetValue(type, out var lookup) && lookup.IgnoreAccents;

		internal bool IsSearchable<T>(SelectorPolicy policy) => HasConfiguration<T>() && SearchExpression<T>(policy) is not null;

		internal Expression<Func<T, bool>>? GetSearchPredicate<T>(string searchValue, SelectorPolicy policy)
			=> SearchExpression<T>(policy) is { } expression ? Bind(expression, searchValue) : null;

		private Expression<Func<T, string, bool>>? SearchExpression<T>(SelectorPolicy policy)
		{
			if (policy.IsAll || !_lookups.ContainsKey(typeof(T)))
				return GetSearchExpression<T>();

			var byType = _filtered.GetValue(policy, _ => new ConcurrentDictionary<Type, LambdaExpression?>());
			return (Expression<Func<T, string, bool>>?)byType.GetOrAdd(typeof(T), _ => VisibleSearch<T>(policy));
		}

		private Expression<Func<T, string, bool>>? VisibleSearch<T>(SelectorPolicy policy)
		{
			var (lookups, caseSensitive, ignoreAccents, functions) = _lookups[typeof(T)];
			string[] visible = [.. lookups.Where(lookup => IsVisible<T>(policy, lookup))];
			return visible.Length == 0 ? null
				: !functions.IsAll ? Build<T>(visible, caseSensitive, ignoreAccents, policy)
				: visible.Length == lookups.Length ? GetSearchExpression<T>()
				: Build<T>(visible, caseSensitive, ignoreAccents, functions);
		}

		private static bool IsVisible<T>(SelectorPolicy policy, string lookup)
		{
			try
			{
				policy.Parse<T>(lookup);
				return true;
			}
			catch (SelectorParseException)
			{
				return false;
			}
		}

		private static Expression<Func<T, string, bool>> Build<T>(IEnumerable<string> lookups, bool caseSensitive, bool ignoreAccents, SelectorPolicy functions)
		{
			var entityParameter = Expression.Parameter(typeof(T), "x");
			var searchParameter = Expression.Parameter(typeof(string), "_search_");
			var body = FilteringExtensions.CreateBaseSearchBody(entityParameter, lookups, searchParameter, caseSensitive, ignoreAccents,
				functions.IsAll ? null : functions.Parse<T>);
			return Expression.Lambda<Func<T, string, bool>>(body, entityParameter, searchParameter);
		}

		private static Expression<Func<T, bool>> Bind<T>(Expression<Func<T, string, bool>> expression, string searchValue)
		{
			var body = new ParameterReplacer(expression.Parameters[1], ParameterHolder.Parameter(searchValue, typeof(string))).Visit(expression.Body);
			return Expression.Lambda<Func<T, bool>>(body, expression.Parameters[0]);
		}

		private Expression<Func<T, string, bool>> GetSearchExpression<T>()
		{
			if (!_expressions.TryGetValue(typeof(T), out var expression))
				throw new InvalidOperationException(
					$"No base search registered for '{TypeDisplay.Name(typeof(T))}'.");

			return (Expression<Func<T, string, bool>>)expression;
		}

		private sealed class ParameterReplacer(ParameterExpression target, Expression replacement) : ExpressionVisitor
		{
			protected override Expression VisitParameter(ParameterExpression node)
				=> node == target ? replacement : base.VisitParameter(node);
		}
	}
}
