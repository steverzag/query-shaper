using System.Collections.Frozen;
using System.Collections.Immutable;
using System.Linq.Expressions;
using System.Reflection;
using Steverzag.PropertySelectors;

namespace Steverzag.QueryShaper
{
	/// <summary>
	/// What the engine that runs the queries can't run, or runs differently: the members and functions it can't
	/// translate, its versions of built-in functions, how it folds accents, the types it can't sort and the filter
	/// conditions it gets wrong. Set it on <see cref="QueryShaperOptions.QueryPreset"/>, and a request that needs any of
	/// them is a request error instead of a failure when the query runs, or the wrong rows.
	/// </summary>
	/// <remarks>
	/// The EF Core provider packages hold one per database, such as <c>SqlitePresets.Default</c>. Adjust one with
	/// <see langword="with"/>: <c>SqlitePresets.Default with { UnsortableTypes = … }</c>. The app's own rules go on
	/// <see cref="QueryShaperOptions.SelectorPolicy"/>; a member is allowed only if both allow it.
	/// </remarks>
	public sealed record QueryPreset
	{
		private readonly SelectorPolicy _policy = SelectorPolicy.All;
		private readonly IReadOnlySet<Type> _unsortableTypes = FrozenSet<Type>.Empty;
		private readonly IReadOnlySet<UnsupportedCondition> _unsupportedConditions = FrozenSet<UnsupportedCondition>.Empty;

		/// <summary>
		/// The members, functions and operators the engine runs, and its versions of the built-in functions it runs another way
		/// (<see cref="SelectorPolicy.RewriteBuiltIn"/>). <see cref="SelectorPolicy.All"/> by default.
		/// </summary>
		/// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
		public SelectorPolicy Policy
		{
			get => _policy;
			init => _policy = value ?? throw new ArgumentNullException(nameof(Policy));
		}

		internal ImmutableArray<SelectorFunction> OverriddenFunctions { get; private init; } = [];

		/// <summary>
		/// Returns a preset that runs <paramref name="body"/> on this database instead of one overload of a function added with
		/// <see cref="Configuration.QueryShaperConfigurationBuilder.AddFunction"/>. Only for a database that can't run the
		/// function's own lambda, or runs it differently: with no override, the lambda is used.
		/// </summary>
		/// <remarks>
		/// In memory (lists, row sets, blends), and in a call that reads no row, the function's own lambda always runs. The
		/// lambda can use what EF Core translates, <c>EF.Functions</c> included.
		/// </remarks>
		/// <param name="function">The function.</param>
		/// <param name="body">A lambda with the parameter types and the result type of the overload it replaces.</param>
		/// <returns>A new preset; this one is unchanged.</returns>
		/// <exception cref="ArgumentException">
		/// The function has no overload with these parameter types, the result type is another, or the overload has no parameters.
		/// </exception>
		/// <example><code>SqlServerPresets.Default.OverrideFunction(RoundAway, (decimal value, int digits) => Math.Round(value, digits))</code></example>
		public QueryPreset OverrideFunction(SelectorFunction function, LambdaExpression body)
			=> this with { Policy = Policy.OverrideFunction(function, body), OverriddenFunctions = OverriddenFunctions.Add(function) };

		/// <summary>The types the engine can't sort. An order on one is a request error. Empty by default.</summary>
		/// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
		public IReadOnlySet<Type> UnsortableTypes
		{
			get => _unsortableTypes;
			init => _unsortableTypes = value?.ToFrozenSet() ?? throw new ArgumentNullException(nameof(UnsortableTypes));
		}

		/// <summary>The filter conditions the engine can't run correctly on a type. A filter that uses one is a request error. Empty by default.</summary>
		/// <exception cref="ArgumentNullException">The value is <see langword="null"/>.</exception>
		public IReadOnlySet<UnsupportedCondition> UnsupportedConditions
		{
			get => _unsupportedConditions;
			init => _unsupportedConditions = value?.ToFrozenSet() ?? throw new ArgumentNullException(nameof(UnsupportedConditions));
		}

		/// <summary>
		/// How the engine folds a text's accents for a search configured with <c>ignoreAccents</c>: receives the text
		/// expression (a column, or the search text) and returns the folded one. <see langword="null"/> when the engine
		/// can't, and then a shaper with such a search configured fails to start. By default,
		/// <see cref="SearchText.FoldAccents"/>, which runs in memory.
		/// </summary>
		public Func<Expression, Expression>? FoldAccents { get; init; } = InMemoryFold;

		private static readonly MethodInfo FoldAccentsMethod = typeof(SearchText).GetMethod(nameof(SearchText.FoldAccents))!;

		private static Expression InMemoryFold(Expression text) => Expression.Call(FoldAccentsMethod, text);

		/// <summary>
		/// Which members of a row type are navigations a join may follow: <see langword="true"/> for a navigation,
		/// <see langword="false"/> for a member that isn't one, such as a complex type, and <see langword="null"/> for a type
		/// it doesn't know, which is judged by its shape (a class, or a collection of classes). A join of a member it
		/// rejects is a request error that says to read its members instead, and <see cref="FieldDescription.Joinable"/>
		/// follows it. <see langword="null"/> (the default) judges every member by its shape. The EF Core add-on's
		/// <c>MappedOnly</c> sets it from a model.
		/// </summary>
		public Func<Type, PropertyInfo, bool?>? Navigations { get; init; }

		/// <summary>
		/// Recognizes the engine's own errors for a failure caused by the data, such as SQL Server's error numbers: returns
		/// what the data ran into, or <see langword="null"/> for an error that isn't the data's. A read that fails with
		/// a recognized error is a request error that names it and the parts of the request that can cause it, instead of
		/// a server error. It's asked about the exception and each inner one. Without it, or when it returns
		/// <see langword="null"/>, the SQL standard's codes (SQLSTATE <c>22003</c>, <c>22008</c>) and .NET's
		/// <see cref="OverflowException"/>, date arithmetic errors and <see cref="Math.Round(decimal, int)"/>'s digits out of
		/// range are recognized. <see langword="null"/> by default.
		/// </summary>
		public Func<Exception, DataError?>? RecognizeDataError { get; init; }

		/// <summary>
		/// The kind of <see cref="DateTime"/> the engine compares a field with, for an engine that refuses the other one:
		/// receives the field's expression, and returns <see cref="DateTimeKind.Utc"/>, <see cref="DateTimeKind.Unspecified"/>, or
		/// <see langword="null"/> when either works or the field isn't known. A client's filter value is given that kind: one with
		/// <c>Z</c> or an offset is converted to UTC, and one without is read as UTC. A <c>DateTime("…")</c> literal beside the field in a selector is given it
		/// too, and of two fields of different kinds the <see cref="DateTimeKind.Unspecified"/> one goes through <see cref="DateTime.SpecifyKind"/>, as UTC. <see langword="null"/> (the default) sends every value as it was read.
		/// </summary>
		public Func<Expression, DateTimeKind?>? DateTimeKindOf { get; init; }

		/// <summary>
		/// The form of a <see cref="DateTime"/> field the engine can compare with a client's value and read back right, for an engine
		/// that can't do either with some fields as they're written: receives the field's expression, and returns one of the same type
		/// that gives the same moment, or the field itself. Filters, cursors, columns, group keys and union columns read it, and
		/// <see cref="DateTimeKindOf"/> is asked about its result; other orders keep the field as written. <see langword="null"/>
		/// (the default) reads every field as it's written.
		/// </summary>
		public Func<Expression, Expression>? ComparableDateTime { get; init; }

		/// <summary>
		/// The form of a <see cref="DateTime"/> that keeps its time, for an engine that gives <c>OrderedAt.Date</c> a narrower type, such as <c>date</c>.
		/// Receives what a union's branch fills a column with, whose type the column takes, and a <c>DateTime("…")</c> literal with a time beside a <c>.Date</c>,
		/// which would lose it. Returns an expression of the same type that gives the same moment, or the value itself. <see langword="null"/> (the default)
		/// reads every value as it's written.
		/// </summary>
		public Func<Expression, Expression>? FullDateTime { get; init; }

		private ImmutableArray<Func<IServiceProvider, QueryPreset, QueryPreset>> StartupSteps { get; init; } = [];

		/// <summary>
		/// Returns a preset that runs <paramref name="step"/> once, with the app's services, before the shaper first uses
		/// it: for what only the container has, such as an EF Core model. <c>AddQueryShaper</c> runs the steps; the app
		/// writes no call.
		/// </summary>
		/// <param name="step">Receives the app's services and the preset so far, and returns the preset to use.</param>
		/// <returns>A new preset; this one is unchanged.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="step"/> is <see langword="null"/>.</exception>
		public QueryPreset AtStartup(Func<IServiceProvider, QueryPreset, QueryPreset> step)
		{
			ArgumentNullException.ThrowIfNull(step);
			return this with { StartupSteps = StartupSteps.Add(step) };
		}

		internal bool IsStarted => StartupSteps.IsEmpty;

		internal QueryPreset Start(IServiceProvider services)
		{
			var preset = this with { StartupSteps = [] };
			foreach (var step in StartupSteps)
			{
				preset = step(services, preset) ?? throw new InvalidOperationException($"A {nameof(QueryPreset)} startup step returned null.");
				if (!preset.IsStarted)
					preset = preset.Start(services);
			}
			return preset;
		}
	}
}
