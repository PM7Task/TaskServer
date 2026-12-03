using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Organizations;

namespace SmartHire.Api.Organizations;

[ApiController]
[Authorize]
[Route("api/v1/organizations/{id:guid}/memberships")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class OrganizationMembershipController(IMembershipManagement memberships) : ControllerBase
{
    [HttpPost]
    [ProducesResponseType<OrganizationMembershipSummary>(StatusCodes.Status201Created)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create(Guid id, CreateMembershipRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            this.ToHttpResult(await memberships.CreateAsync(actor, id, request, cancellationToken), StatusCodes.Status201Created);
    }

    [HttpPatch("{membershipId:guid}")]
    [ProducesResponseType<OrganizationMembershipSummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, Guid membershipId, UpdateMembershipRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            this.ToHttpResult(await memberships.UpdateAsync(actor, id, membershipId, request, cancellationToken));
    }

    [HttpDelete("{membershipId:guid}")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    public async Task<IActionResult> Revoke(Guid id, Guid membershipId, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        if (actor is null)
        {
            return Unauthorized();
        }

        var result = await memberships.RevokeAsync(actor, id, membershipId, cancellationToken);
        return result is Result<bool>.Success ? NoContent() : this.ToHttpResult(result);
    }
}
