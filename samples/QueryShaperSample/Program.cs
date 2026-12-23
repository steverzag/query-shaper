using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;
using QueryShaperSample;
using QueryShaperSample.Catalog;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;
using Steverzag.QueryShaper.Extensibility;

var builder = WebApplication.CreateBuilder(args);

// An in-memory SQLite database lives as long as its connection, so the app keeps one open.
var connection = new SqliteConnection("Data Source=:memory:");
connection.Open();

builder.Services.AddDbContext<CatalogDb>(options => options
    .UseSqlite(connection));

builder.Services.AddQueryShaper<SampleQueryShaperConfig>(o =>
{
    o.MaxPageSize = 50;
    // The rules in this assembly (ProductMemberRules).
    o.SelectorPolicy = SelectorPolicy.All.WithRulesFromAssembly(typeof(Program).Assembly);
    // What SQLite can't run (members, functions, sorts, conditions) is a 400 instead of a 500, and it carries SQLite's
    // versions of the built-ins it runs another way, such as Round on a decimal.
    o.QueryPreset = SqlitePresets.Default;
});

builder.Services.ConfigureHttpJsonOptions(o => o.SerializerOptions.Converters.Add(new JsonStringEnumConverter()));
// Without this, a body that doesn't bind is an empty 400 in Production: ASP.NET only throws it in Development.
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
builder.Services.AddProblemDetails();
builder.Services.AddExceptionHandler<QueryErrorHandler>();

// Prints a trace span and a duration for each read. A real app sends them to its monitoring tool with another exporter.
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("QueryShaperSample"))
    // ASP.NET Core's span of the HTTP request is the read's parent: without it, OpenTelemetry drops the read's too.
    .WithTracing(t => t.AddSource("Microsoft.AspNetCore", QueryTelemetry.Name).AddConsoleExporter())
    .WithMetrics(m => m.AddMeter(QueryTelemetry.Name).AddConsoleExporter((_, reader) =>
    {
        // Every 30 seconds, only what's new since the last time.
        reader.TemporalityPreference = MetricReaderTemporalityPreference.Delta;
        reader.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = 30_000;
    }));

var app = builder.Build();

app.UseExceptionHandler();

using (var scope = app.Services.CreateScope())
    CatalogSeed.Seed(scope.ServiceProvider.GetRequiredService<CatalogDb>());

app.MapPost("/products/query", async (QueryRequest request, CatalogDb db, IQueryShaper shaper, CancellationToken ct) =>
    {
        // With no "order", and to break ties in one, the page is ordered by Product's primary key.
        return await shaper.PageAsync<Product, ProductDto>(db.Products, request, ct);
    });

app.Run();
