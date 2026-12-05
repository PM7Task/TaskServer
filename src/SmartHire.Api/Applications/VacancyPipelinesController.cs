using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Identity;
using SmartHire.Api.Organizations;
using SmartHire.Application.Applications;

namespace SmartHire.Api.Applications;

[ApiController]
[Authorize]
[Route("api/v1/vacancies/{id:guid}/pipeline")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status401Unauthorized)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class VacancyPipelinesController(IVacancyPipelines pipelines) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<VacancyPipelineDetail>(StatusCodes.Status200OK)]
    public async Task<IActionResult> Get(Guid id, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await pipelines.GetAsync(actor, id, cancellationToken));
    }

    [HttpPatch]
    [ProducesResponseType<VacancyPipelineDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Assign(Guid id, AssignVacancyPipelineRequest request, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await pipelines.AssignAsync(actor, id, request, cancellationToken));
    }
}
