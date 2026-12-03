using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using SmartHire.Api.Errors;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Organizations;

namespace SmartHire.Api.Identity;

[ApiController]
[Route("api/v1")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
public sealed class OrganizationsController(IAccountQueries queries, IAccountWorkflows workflows, IOrganizationStructure structure) : ControllerBase
{
    [Authorize(Policy = AccountPermissions.ProvisionOrganization)]
    [HttpPost("organizations")]
    [ProducesResponseType<OrganizationSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    public async Task<IActionResult> Provision(CreateOrganizationRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            StatusCode(StatusCodes.Status201Created, await structure.ProvisionAsync(actor, request, cancellationToken));
    }

    [Authorize(Policy = AccountPermissions.ReadOrganization)]
    [HttpGet("organizations")]
    [ProducesResponseType<PagedResult<OrganizationSummary>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> ListOrganizations(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            Ok(await queries.ListOrganizationsAsync(actor, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }

    [Authorize(Policy = AccountPermissions.ReadOrganization)]
    [HttpGet("organizations/{id:guid}")]
    [ProducesResponseType<OrganizationSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetOrganization(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var organization = await queries.GetOrganizationAsync(actor, id, cancellationToken);
        return organization is null ? NotFound() : Ok(organization);
    }

    [Authorize]
    [EnableRateLimiting(AuthConfiguration.RateLimitPolicy)]
    [HttpPost("organizations/{id:guid}/invitations")]
    [ProducesResponseType<InvitationReceipt>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status503ServiceUnavailable)]
    public async Task<IActionResult> Invite(Guid id, InviteStaffRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await workflows.InviteAsync(actor, id, request, cancellationToken);
        if (result is Result<InvitationReceipt>.Success success)
        {
            return StatusCode(StatusCodes.Status201Created, success.Value);
        }

        var code = ((Result<InvitationReceipt>.Failure)result).Code;
        return code switch
        {
            "not_found" => NotFound(),
            "service_unavailable" => Problem(statusCode: StatusCodes.Status503ServiceUnavailable),
            _ => ApiProblemDetails.ForCode(this, StatusCodes.Status403Forbidden, code)
        };
    }

    [Authorize(Policy = AccountPermissions.ReadSecurityEvents)]
    [HttpGet("security-events")]
    [ProducesResponseType<PagedResult<SecurityEventSummary>>(StatusCodes.Status200OK)]
    public async Task<IActionResult> GetSecurityEvents(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor?.OrganizationId is not Guid organizationId)
        {
            return Forbid();
        }

        return Ok(await queries.ListSecurityEventsAsync(organizationId,
            new PageRequest { Page = page, PageSize = pageSize }, cancellationToken));
    }
}
