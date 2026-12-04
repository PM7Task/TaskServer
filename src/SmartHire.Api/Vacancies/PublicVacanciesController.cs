using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Errors;
using SmartHire.Application.Common;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Api.Vacancies;

[ApiController]
[AllowAnonymous]
[Route("api/v1/public/vacancies")]
public sealed class PublicVacanciesController(IPublicVacancyCatalog catalog) : ControllerBase
{
    [HttpGet]
    [ProducesResponseType<PagedResult<VacancySummary>>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> List(CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize,
        [FromQuery, StringLength(128)] string? search = null,
        [FromQuery, StringLength(160)] string? location = null,
        [FromQuery] string? employmentType = null,
        [FromQuery] Guid? organizationId = null,
        [FromQuery] string? sort = null)
    {
        if (!VacancyQueryParameters.TryParse<EmploymentType>(employmentType, out var type))
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_employment_type");
        }

        var order = VacancyQueryParameters.ParseSort(sort);
        if (order is null)
        {
            return ApiProblemDetails.ForCode(this, StatusCodes.Status400BadRequest, "invalid_sort");
        }

        var query = new PublicVacancyQuery(new PageRequest { Page = page, PageSize = pageSize },
            search?.Trim(), location?.Trim(), type, organizationId, order.Value);
        return Ok(await catalog.ListAsync(query, cancellationToken));
    }

    [HttpGet("{id:guid}")]
    [ProducesResponseType<VacancyDetail>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
    public async Task<IActionResult> Detail(Guid id, CancellationToken cancellationToken)
    {
        var result = await catalog.GetAsync(id, cancellationToken);
        return result is null ? NotFound() : Ok(result);
    }
}
