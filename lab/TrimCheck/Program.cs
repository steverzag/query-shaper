using System.Linq.Expressions;
using Microsoft.Extensions.DependencyInjection;
using Steverzag.PropertySelectors;
using Steverzag.PropertySelectors.Metadata;
using Steverzag.QueryShaper;
using Steverzag.QueryShaper.Configuration;
using Steverzag.QueryShaper.Linq;
using Steverzag.PropertySelectors.Registration;

// Each line below calls one annotated entry point; `dotnet build` must report IL2026 and IL3050 on each (see README.md).

var rows = new List<Row> { new() { Id = 1, Name = "a" } }.AsQueryable();
var x = Expression.Parameter(typeof(Row), "x");

PropertySelector<Row> generic = "Name";                                                  // 1 conversion, generic
PropertySelector plain = "Name";                                                          // 2 conversion, non-generic
_ = SelectorExpressions.CreateMemberAccess(x, generic);                                   // 3 SelectorExpressions
_ = plain.ToGeneric<Row>();                                                               // 4 PropertySelectorExtensions
_ = new MemberExplorer<Row>();                                                            // 5 MemberExplorer
_ = FunctionCatalog.After(typeof(int));                                                   // 6 FunctionCatalog
_ = OperatorCatalog.After(typeof(int));                                                   // 7 OperatorCatalog
SelectorRegistry.Initialize();                                                            // 8 SelectorRegistry
_ = SelectorPolicy.All.WithRulesFromAssembly(typeof(Row).Assembly);                       // 9 WithRulesFromAssembly
_ = new ServiceCollection().AddQueryShaper<AppConfiguration>();                            // 10 AddQueryShaper
_ = rows.Where(Array.Empty<FilterNode>());                                                // 11 FilteringExtensions
_ = rows.OrderBy([new OrderParameters("Id")]);                                            // 12 OrderingExtensions
_ = rows.SelectValues(["Id"]);                                                            // 13 QueryableExtensions
_ = new Mapper();                                                                         // 14 Mapper
_ = rows.CursorPaginate([new OrderParameters("Id")], 10);                                 // 15 CursorPaginate
_ = rows.ForCursor([new OrderParameters("Id")], 10);                                      // 16 ForCursor
_ = rows.CursorPaginateAsync([new OrderParameters("Id")], 10);                            // 17 CursorPaginateAsync
_ = rows.Paginate(1, 10);                                                                 // no warning: plain Skip/Take

public sealed class Row
{
    public int Id { get; set; }
    public string Name { get; set; } = "";
}

public sealed class AppConfiguration : QueryShaperConfiguration
{
    protected override void OnConfiguring(QueryShaperConfigurationBuilder builder) { }
}
