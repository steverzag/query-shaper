using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using QueryShaperSample;
using QueryShaperSample.Catalog;
using Steverzag.PropertySelectors;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.EntityFrameworkCore;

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
