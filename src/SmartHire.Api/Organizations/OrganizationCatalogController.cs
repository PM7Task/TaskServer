using System.ComponentModel.DataAnnotations;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SmartHire.Api.Identity;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Organizations;

namespace SmartHire.Api.Organizations;

[ApiController]
[Authorize]
[Route("api/v1/organizations/{id:guid}")]
[ResponseCache(NoStore = true, Location = ResponseCacheLocation.None)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status403Forbidden)]
[ProducesResponseType<ProblemDetails>(StatusCodes.Status404NotFound)]
public sealed class OrganizationCatalogController(IOrganizationCatalogs catalogs) : ControllerBase
{
    [Authorize(Policy = AccountPermissions.ReadOrganization)]
    [HttpGet("legal-entities")]
    [ProducesResponseType<PagedResult<CatalogEntrySummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ListLegalEntities(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ListAsync(id, OrganizationCatalog.LegalEntities, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken);

    [HttpPost("legal-entities")]
    [ProducesResponseType<CatalogEntrySummary>(StatusCodes.Status201Created)]
    public Task<IActionResult> CreateLegalEntities(Guid id, CreateCatalogEntryRequest request, CancellationToken cancellationToken) =>
        CreateAsync(id, OrganizationCatalog.LegalEntities, request, cancellationToken);

    [HttpPatch("legal-entities/{legalEntityId:guid}")]
    [ProducesResponseType<CatalogEntrySummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> UpdateLegalEntities(Guid id, Guid legalEntityId, UpdateCatalogEntryRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(id, OrganizationCatalog.LegalEntities, legalEntityId, request, cancellationToken);

    [Authorize(Policy = AccountPermissions.ReadOrganization)]
    [HttpGet("brands")]
    [ProducesResponseType<PagedResult<CatalogEntrySummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ListBrands(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ListAsync(id, OrganizationCatalog.Brands, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken);

    [HttpPost("brands")]
    [ProducesResponseType<CatalogEntrySummary>(StatusCodes.Status201Created)]
    public Task<IActionResult> CreateBrands(Guid id, CreateCatalogEntryRequest request, CancellationToken cancellationToken) =>
        CreateAsync(id, OrganizationCatalog.Brands, request, cancellationToken);

    [HttpPatch("brands/{brandId:guid}")]
    [ProducesResponseType<CatalogEntrySummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> UpdateBrands(Guid id, Guid brandId, UpdateCatalogEntryRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(id, OrganizationCatalog.Brands, brandId, request, cancellationToken);

    [Authorize(Policy = AccountPermissions.ReadOrganization)]
    [HttpGet("regions")]
    [ProducesResponseType<PagedResult<CatalogEntrySummary>>(StatusCodes.Status200OK)]
    public Task<IActionResult> ListRegions(Guid id, CancellationToken cancellationToken,
        [FromQuery, Range(1, int.MaxValue)] int page = PageRequest.DefaultPage,
        [FromQuery, Range(1, PageRequest.MaxPageSize)] int pageSize = PageRequest.DefaultPageSize) =>
        ListAsync(id, OrganizationCatalog.Regions, new PageRequest { Page = page, PageSize = pageSize }, cancellationToken);

    [HttpPost("regions")]
    [ProducesResponseType<CatalogEntrySummary>(StatusCodes.Status201Created)]
    public Task<IActionResult> CreateRegions(Guid id, CreateCatalogEntryRequest request, CancellationToken cancellationToken) =>
        CreateAsync(id, OrganizationCatalog.Regions, request, cancellationToken);

    [HttpPatch("regions/{regionId:guid}")]
    [ProducesResponseType<CatalogEntrySummary>(StatusCodes.Status200OK)]
    [ProducesResponseType<ProblemDetails>(StatusCodes.Status409Conflict)]
    public Task<IActionResult> UpdateRegions(Guid id, Guid regionId, UpdateCatalogEntryRequest request, CancellationToken cancellationToken) =>
        UpdateAsync(id, OrganizationCatalog.Regions, regionId, request, cancellationToken);

    private async Task<IActionResult> ListAsync(Guid id, OrganizationCatalog catalog, PageRequest page, CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await catalogs.ListAsync(actor, id, catalog, page, cancellationToken));
    }

    private async Task<IActionResult> CreateAsync(Guid id, OrganizationCatalog catalog, CreateCatalogEntryRequest request,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() :
            this.ToHttpResult(await catalogs.CreateAsync(actor, id, catalog, request, cancellationToken), StatusCodes.Status201Created);
    }

    private async Task<IActionResult> UpdateAsync(Guid id, OrganizationCatalog catalog, Guid entryId, UpdateCatalogEntryRequest request,
        CancellationToken cancellationToken)
    {
        var actor = JwtAccessTokens.GetActor(User);
        return actor is null ? Unauthorized() : this.ToHttpResult(await catalogs.UpdateAsync(actor, id, catalog, entryId, request, cancellationToken));
    }
}
