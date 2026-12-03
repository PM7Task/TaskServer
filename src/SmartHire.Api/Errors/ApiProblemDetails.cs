using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace SmartHire.Api.Errors;

internal static class ApiProblemDetails
{
    internal static ObjectResult ForCode(ControllerBase controller, int status, string code)
    {
        var problem = controller.ProblemDetailsFactory.CreateProblemDetails(controller.HttpContext, status);
        problem.Extensions["code"] = code;
        return new ObjectResult(problem) { StatusCode = status, ContentTypes = { "application/problem+json" } };
    }

    public static void Customize(ProblemDetailsContext context)
    {
        var problem = context.ProblemDetails;
        var httpContext = context.HttpContext;
        problem.Instance ??= httpContext.Request.Path.Value ?? "/";
        problem.Extensions.TryAdd("traceId", Activity.Current?.Id ?? httpContext.TraceIdentifier);
        problem.Extensions.TryAdd("code", GetDefaultCode(problem.Status));
    }

    private static string GetDefaultCode(int? status) => status switch
    {
        StatusCodes.Status400BadRequest => "invalid_input",
        StatusCodes.Status401Unauthorized => "unauthenticated",
        StatusCodes.Status403Forbidden => "forbidden",
        StatusCodes.Status404NotFound => "not_found",
        StatusCodes.Status409Conflict => "conflict",
        StatusCodes.Status413PayloadTooLarge => "file_too_large",
        StatusCodes.Status415UnsupportedMediaType => "invalid_media",
        StatusCodes.Status429TooManyRequests => "rate_limited",
        StatusCodes.Status500InternalServerError => "internal_error",
        StatusCodes.Status503ServiceUnavailable => "service_unavailable",
        _ => "http_error"
    };
}
