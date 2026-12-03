using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Application.Common;

namespace SmartHire.Api.Organizations;

internal static class OrganizationHttpResult
{
    public static ObjectResult ToHttpResult<T>(this ControllerBase controller, Result<T> result,
        int successStatus = StatusCodes.Status200OK)
    {
        if (result is Result<T>.Success success)
        {
            return controller.StatusCode(successStatus, success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "not_found" => StatusCodes.Status404NotFound,
            "forbidden" => StatusCodes.Status403Forbidden,
            "version_conflict" or "membership_exists" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(controller, status, code);
    }
}
