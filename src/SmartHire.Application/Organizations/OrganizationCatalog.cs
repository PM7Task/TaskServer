using System.ComponentModel.DataAnnotations;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Organizations;

namespace SmartHire.Application.Organizations;

public enum OrganizationCatalog
{
    LegalEntities,
    Brands,
    Regions
}

public sealed record CreateCatalogEntryRequest([Required, StringLength(OrganizationCatalogEntry.MaxNameLength)] string Name,
    [StringLength(OrganizationCatalogEntry.MaxCodeLength)] string? Code);
public sealed record UpdateCatalogEntryRequest([Required, StringLength(OrganizationCatalogEntry.MaxNameLength)] string Name,
    [StringLength(OrganizationCatalogEntry.MaxCodeLength)] string? Code, [Range(1, int.MaxValue)] int Version);
public sealed record CatalogEntrySummary(Guid Id, Guid OrganizationId, string Name, string? Code, int Version, DateTimeOffset UpdatedAt);

public interface IOrganizationCatalogs
{
    Task<Result<PagedResult<CatalogEntrySummary>>> ListAsync(SessionActor actor, Guid organizationId, OrganizationCatalog catalog,
        PageRequest page, CancellationToken cancellationToken);
    Task<Result<CatalogEntrySummary>> CreateAsync(SessionActor actor, Guid organizationId, OrganizationCatalog catalog,
        CreateCatalogEntryRequest request, CancellationToken cancellationToken);
    Task<Result<CatalogEntrySummary>> UpdateAsync(SessionActor actor, Guid organizationId, OrganizationCatalog catalog, Guid entryId,
        UpdateCatalogEntryRequest request, CancellationToken cancellationToken);
}
