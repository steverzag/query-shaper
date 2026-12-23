using System.Text.Json;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Steverzag.QueryShaper;

namespace QueryShaperSample;

// Both kinds of request error, as problem details with the path of the error.
public sealed class QueryErrorHandler(IProblemDetailsService problems) : IExceptionHandler
{
    public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        var problem = exception switch
        {
            // Everything wrong in a request that did bind: a selector, a value, a limit, the page.
            QueryRequestException query => new ProblemDetails
            {
                Status = StatusCodes.Status400BadRequest,
                Title = "The query request is invalid.",
                Detail = query.Detail,
                Extensions = { ["path"] = query.Path, ["code"] = query.SelectorCode },
            },
            // A body that doesn't bind (an unknown condition, a node with both "field" and "filters") fails before the
            // endpoint runs. The JSON path starts at "$": without it, it reads as the paths above.
            BadHttpRequestException { InnerException: JsonException json } bad => new ProblemDetails
            {
                Status = bad.StatusCode,
                Title = "The query request is invalid.",
                Detail = json.Message,
                Extensions = { ["path"] = json.Path?.TrimStart('$').TrimStart('.') },
            },
            // Any other bad request (no body, "?n=abc" for an int) throws too, and would be a 500 without this. ASP.NET writes
            // its message for the developer, so it isn't sent.
            BadHttpRequestException bad => new ProblemDetails { Status = bad.StatusCode },
            _ => null,
        };

        if (problem is null)
            return ValueTask.FromResult(false);

        context.Response.StatusCode = problem.Status!.Value;
        return problems.TryWriteAsync(new() { HttpContext = context, ProblemDetails = problem, Exception = exception });
    }
}
