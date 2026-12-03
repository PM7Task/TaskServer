using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Organizations;

namespace SmartHire.Api.Organizations;

[ApiController]
[Authorize]
[Route("api/v1/organizations/{id:guid}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrganizationStructureController(IOrganizationStructure structure) : ControllerBase
{
    [HttpPatch]
    [ProducesResponseType<OrganizationSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, UpdateOrganizationRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : ToResponse(await structure.UpdateAsync(actor, id, request, cancellationToken));
    }

    [Authorize(Policy = AccountPermissions.ReadOrganization)]
    [HttpGet("departments")]
    [ProducesResponseType<PagedResult<DepartmentSummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> ListDepartments(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            ToResponse(await structure.ListDepartmentsAsync(actor, id, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }

    [HttpPost("departments")]
    [ProducesResponseType<DepartmentSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> CreateDepartment(Guid id, CreateDepartmentRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized()
            : ToResponse(await structure.CreateDepartmentAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created);
    }

    [HttpPatch("departments/{departmentId:guid}")]
    [ProducesResponseType<DepartmentSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> UpdateDepartment(Guid id, Guid departmentId, UpdateDepartmentRequest request,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            ToResponse(await structure.UpdateDepartmentAsync(actor, id, departmentId, request, cancellationToken));
    }

    private ObjectResult ToResponse<T>(Result<T> result, int successStatus = StatusCodes.Status200OK)
    {
        if (result is Result<T>.Success success)
        {
            return StatusCode(successStatus, success.Value);
        }

        var code = ((Result<T>.Failure)result).Code;
        var status = code switch
        {
            "not_found" => StatusCodes.Status404NotFound,
            "forbidden" => StatusCodes.Status403Forbidden,
            "version_conflict" => StatusCodes.Status409Conflict,
            _ => StatusCodes.Status400BadRequest
        };
        return ApiProblemDetails.ForCode(this, status, code);
    }
}
