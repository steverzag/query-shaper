using System.Diagnostics;
using System.Diagnostics.Metrics;
using System.Reflection;
using Steverzag.PropertySelectors.Metadata;

namespace Steverzag.QueryShaper.Extensibility
{
	/// <summary>What a reader reads, as its telemetry names it.</summary>
	public enum QueryReadKind
	{
		/// <summary>A page by number: <c>page</c>.</summary>
		Page,
		/// <summary>A page by cursor: <c>cursor_page</c>.</summary>
		CursorPage,
		/// <summary>A page of a table: <c>table</c>.</summary>
		Table,
		/// <summary>A page of a table by cursor: <c>cursor_table</c>.</summary>
		CursorTable
	}

	/// <summary>
	/// The trace and the metric of the readers (<c>PageAsync</c>, <c>TableAsync</c>, …): one span and one duration per read, from
	/// .NET's own <see cref="ActivitySource"/> and <see cref="Meter"/>. An app that wants them listens to <see cref="Name"/>.
	/// </summary>
	/// <remarks>
	/// They never hold a value, a selector or a name the client wrote: only counts, and names the app configured. See
	/// <c>docs/query-shaper/guides/observability.md</c>.
	/// </remarks>
	/// <example>
	/// In ASP.NET Core, record its own span too: it's the read's parent, and OpenTelemetry drops a span whose parent isn't recorded.
	/// <code>
	/// builder.Services.AddOpenTelemetry()
	///     .WithTracing(t => t.AddSource("Microsoft.AspNetCore", QueryTelemetry.Name))
	///     .WithMetrics(m => m.AddMeter(QueryTelemetry.Name));
	/// </code>
	/// </example>
	public static class QueryTelemetry
	{
		/// <summary>The name of the <see cref="ActivitySource"/> and of the <see cref="Meter"/>: <c>Steverzag.QueryShaper</c>.</summary>
		public const string Name = "Steverzag.QueryShaper";

		private static readonly string? Version = typeof(QueryTelemetry).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0];

		private static readonly ActivitySource Source = new(Name, Version);

		private static readonly Meter Meter = new(Name, Version);

		internal static readonly Histogram<double> Duration = Meter.CreateHistogram("queryshaper.read.duration", "s",
			"How long a read took, from the request's checks to the page.", tags: null,
			new InstrumentAdvice<double> { HistogramBucketBoundaries = [0.005, 0.01, 0.025, 0.05, 0.075, 0.1, 0.25, 0.5, 0.75, 1, 2.5, 5, 7.5, 10] });

		/// <summary>Whether anything listens. When nothing does, a reader has nothing to record.</summary>
		public static bool IsEnabled => Source.HasListeners() || Duration.Enabled;

		/// <summary>Starts the telemetry of a page read from a query, for a reader for another provider.</summary>
		/// <param name="shaper">The shaper that reads.</param>
		/// <param name="kind">What is read.</param>
		/// <param name="rowType">The type of the query's rows.</param>
		/// <param name="request">The request.</param>
		/// <returns>The read to complete and dispose, or <see langword="null"/> when nothing listens.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="shaper"/> or <paramref name="rowType"/> is <see langword="null"/>.</exception>
		public static QueryRead? Start(IQueryShaper shaper, QueryReadKind kind, Type rowType, QueryRequest? request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			ArgumentNullException.ThrowIfNull(rowType);
			return IsEnabled ? Start(kind, OfRows(shaper, rowType), () => new(0, Conditions(request?.Filters), 0)) : null;
		}

		/// <summary>Starts the telemetry of a table, read from a query or from the request's data source, for a reader for another provider.</summary>
		/// <param name="shaper">The shaper that reads.</param>
		/// <param name="kind">What is read.</param>
		/// <param name="rowType">The type of the query's rows, or <see langword="null"/> when the request names its data source.</param>
		/// <param name="request">The request.</param>
		/// <returns>The read to complete and dispose, or <see langword="null"/> when nothing listens.</returns>
		/// <exception cref="ArgumentNullException"><paramref name="shaper"/> is <see langword="null"/>.</exception>
		public static QueryRead? Start(IQueryShaper shaper, QueryReadKind kind, Type? rowType, TableRequest? request)
		{
			ArgumentNullException.ThrowIfNull(shaper);
			if (!IsEnabled)
			{
				return null;
			}
			var dataSource = rowType is null ? request?.DataSource : null;
			var origin = rowType is not null ? OfRows(shaper, rowType) : (shaper as DefaultQueryShaper)?.OriginOf(dataSource) ?? new ReadOrigin(DefaultQueryShaper.KindOf(dataSource), null, null);
			return Start(kind, origin, () =>
			{
				var size = SizeOf(dataSource);
				return size with { Filters = size.Filters + Conditions(request?.Filters), Keys = size.Keys + (request?.GroupBy.Count ?? 0) };
			});
		}

		private static ReadOrigin OfRows(IQueryShaper shaper, Type rowType)
			=> new(DataSourceKind.Source, (shaper as DefaultQueryShaper)?.StoreName, null, TypeDisplay.Name(rowType));

		private static QueryRead Start(QueryReadKind kind, ReadOrigin origin, Func<RequestSize> size)
		{
			var operation = kind switch
			{
				QueryReadKind.Page => "page",
				QueryReadKind.CursorPage => "cursor_page",
				QueryReadKind.Table => "table",
				_ => "cursor_table",
			};
			var dataSource = origin.Kind switch
			{
				DataSourceKind.Union => "union",
				DataSourceKind.RowSet => "row_set",
				DataSourceKind.Blend => "blend",
				_ => "source",
			};
			var tags = new TagList
			{
				{ "queryshaper.operation", operation },
				{ "queryshaper.data_source", dataSource },
			};
			if (origin.Store is not null)
				tags.Add("queryshaper.store", origin.Store);
			if (origin.Source is not null)
				tags.Add("queryshaper.source", origin.Source);
			if (origin.RowType is not null)
				tags.Add("queryshaper.row_type", origin.RowType);

			// "queryshaper table source" would read as a source named so.
			var named = origin.Source ?? origin.RowType ?? (origin.Kind == DataSourceKind.Source ? null : dataSource);
			var activity = Source.StartActivity(named is null ? $"queryshaper {operation}" : $"queryshaper {operation} {named}");
			if (activity is { IsAllDataRequested: true })
			{
				foreach (var (name, value) in tags)
					activity.SetTag(name, value);
				var (joins, filters, keys) = size();
				activity.SetTag("queryshaper.joins", joins);
				activity.SetTag("queryshaper.filters", filters);
				activity.SetTag("queryshaper.group_keys", keys);
			}
			return new QueryRead(activity, tags);
		}

		// What the data source has, with the parts of its union or blend.
		private static RequestSize SizeOf(TableDataSource? dataSource)
		{
			var size = new RequestSize(dataSource?.Join.Count ?? 0, 0, 0);
			foreach (var branch in dataSource?.Union ?? [])
				size += SizeOf(branch?.DataSource) + new RequestSize(0, Conditions(branch?.Filters), 0);
			foreach (var side in dataSource?.Blend ?? [])
				size += SizeOf(side?.DataSource) + new RequestSize(0, Conditions(side?.Filters), side?.GroupBy.Count ?? 0);
			return size;
		}

		private readonly record struct RequestSize(int Joins, int Filters, int Keys)
		{
			public static RequestSize operator +(RequestSize left, RequestSize right)
				=> new(left.Joins + right.Joins, left.Filters + right.Filters, left.Keys + right.Keys);
		}

		private static int Conditions(IReadOnlyList<FilterNode>? filters)
			=> filters?.Sum(f => f is GroupNode group ? Conditions(group.Filters) : 1) ?? 0;
	}

	/// <summary>Where a read's rows come from, with names the app configured: never the text of the request.</summary>
	internal readonly record struct ReadOrigin(DataSourceKind Kind, string? Store, string? Source, string? RowType = null);

	/// <summary>
	/// The telemetry of one read, started with <see cref="QueryTelemetry"/>. Say how it ended with <see cref="Completed"/> or
	/// <see cref="Failed"/>, then dispose it, in the method that started it.
	/// </summary>
	public sealed class QueryRead : IDisposable
	{
		// The parts of a request: its JSON names, so none of them is the client's.
		private static readonly string[] Parts = ["search", "filters", "order", "page", "let", "dataSource", "groupBy", "columns", "having"];

		private readonly Activity? _activity;
		private readonly long _started = Stopwatch.GetTimestamp();
		private TagList _tags;
		private bool _counted;
		private bool _ended;

		internal QueryRead(Activity? activity, TagList tags)
		{
			_activity = activity;
			_tags = tags;
		}

		/// <summary>The rows were counted, with a query of its own.</summary>
		public void Counted() => _counted = true;

		/// <summary>The page was read.</summary>
		/// <param name="rows">The rows on the page.</param>
		public void Completed(int rows)
		{
			_activity?.SetTag("queryshaper.counted", _counted);
			_activity?.SetTag("queryshaper.rows", rows);
			End("ok");
		}

		/// <summary>
		/// The read threw. A <see cref="QueryRequestException"/> is a <c>rejected</c> request, not a failure: the span has no error
		/// status, as an HTTP server's has none for a 400. The exception's message isn't recorded, since it can hold values.
		/// </summary>
		/// <param name="exception">The exception.</param>
		/// <exception cref="ArgumentNullException"><paramref name="exception"/> is <see langword="null"/>.</exception>
		public void Failed(Exception exception)
		{
			ArgumentNullException.ThrowIfNull(exception);
			switch (exception)
			{
				case QueryRequestException rejected:
					if (Array.Find(Parts, p => IsIn(rejected.Path, p)) is { } part)
						_activity?.SetTag("queryshaper.error.part", part);
					End("rejected", rejected.SelectorCode?.ToString() ?? rejected.DataError?.ToString() ?? "InvalidRequest");
					break;
				case OperationCanceledException:
					End("canceled");
					break;
				default:
					_activity?.SetStatus(ActivityStatusCode.Error);
					End("failed", exception.GetType().FullName);
					break;
			}
		}

		private static bool IsIn(string path, string part)
			=> path.StartsWith(part, StringComparison.Ordinal) && (path.Length == part.Length || path[part.Length] is '.' or '[');

		private void End(string outcome, string? error = null)
		{
			if (_ended)
			{
				return;
			}
			_ended = true;
			Tag("queryshaper.outcome", outcome);
			if (error is not null)
				Tag("error.type", error);
			QueryTelemetry.Duration.Record(Stopwatch.GetElapsedTime(_started).TotalSeconds, _tags);
		}

		private void Tag(string name, string value)
		{
			_tags.Add(name, value);
			_activity?.SetTag(name, value);
		}

		/// <summary>Ends the span.</summary>
		public void Dispose() => _activity?.Dispose();
	}
}
