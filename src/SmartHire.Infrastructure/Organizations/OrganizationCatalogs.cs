using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Organizations;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Organizations;

internal sealed class OrganizationCatalogs(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IOrganizationCatalogs
{
    public async Task<Result<PagedResult<CatalogEntrySummary>>> ListAsync(SessionActor actor, Guid organizationId, OrganizationCatalog catalog,
        PageRequest page, CancellationToken cancellationToken)
    {
        if (actor.OrganizationId != organizationId)
        {
            return new Result<PagedResult<CatalogEntrySummary>>.Failure("not_found");
        }

        var source = Records(catalog, organizationId);
        var total = await source.LongCountAsync(cancellationToken);
        var offset = ((long)page.Page - 1) * page.PageSize;
        var items = offset < total && offset <= int.MaxValue
            ? await source.OrderBy(entry => entry.Name).ThenBy(entry => entry.Id).Skip((int)offset).Take(page.PageSize)
                .Select(entry => new CatalogEntrySummary(entry.Id, entry.OrganizationId, entry.Name, entry.Code, entry.Version, entry.UpdatedAt))
                .ToArrayAsync(cancellationToken)
            : [];
        return new Result<PagedResult<CatalogEntrySummary>>.Success(new PagedResult<CatalogEntrySummary>(items, page.Page, page.PageSize, total));
    }

    public async Task<Result<CatalogEntrySummary>> CreateAsync(SessionActor actor, Guid organizationId, OrganizationCatalog catalog,
        CreateCatalogEntryRequest request, CancellationToken cancellationToken)
    {
        if (MutationError(actor, organizationId) is string error)
        {
            return new Result<CatalogEntrySummary>.Failure(error);
        }

        var id = Guid.NewGuid();
        var now = clock.GetUtcNow();
        OrganizationCatalogEntry entry = catalog switch
        {
            OrganizationCatalog.LegalEntities => new LegalEntity(id, organizationId, request.Name, request.Code, now),
            OrganizationCatalog.Brands => new Brand(id, organizationId, request.Name, request.Code, now),
            OrganizationCatalog.Regions => new Region(id, organizationId, request.Name, request.Code, now),
            _ => throw new ArgumentOutOfRangeException(nameof(catalog))
        };
        database.Add(entry);
        await audit.RecordAsync(EventCode(catalog, updating: false), true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
        return new Result<CatalogEntrySummary>.Success(ToSummary(entry));
    }

    public async Task<Result<CatalogEntrySummary>> UpdateAsync(SessionActor actor, Guid organizationId, OrganizationCatalog catalog, Guid entryId,
        UpdateCatalogEntryRequest request, CancellationToken cancellationToken)
    {
        if (MutationError(actor, organizationId) is string error)
        {
            return new Result<CatalogEntrySummary>.Failure(error);
        }

        var entry = await Records(catalog, organizationId).SingleOrDefaultAsync(row => row.Id == entryId, cancellationToken);
        if (entry is null)
        {
            return new Result<CatalogEntrySummary>.Failure("not_found");
        }

        if (entry.Version != request.Version)
        {
            return new Result<CatalogEntrySummary>.Failure("version_conflict");
        }

        entry.Update(request.Name, request.Code, clock.GetUtcNow());
        try
        {
            await audit.RecordAsync(EventCode(catalog, updating: true), true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
            return new Result<CatalogEntrySummary>.Success(ToSummary(entry));
        }
        catch (DbUpdateConcurrencyException)
        {
            return new Result<CatalogEntrySummary>.Failure("version_conflict");
        }
    }

    private IQueryable<OrganizationCatalogEntry> Records(OrganizationCatalog catalog, Guid organizationId)
    {
        IQueryable<OrganizationCatalogEntry> entries = catalog switch
        {
            OrganizationCatalog.LegalEntities => database.Set<LegalEntity>(),
            OrganizationCatalog.Brands => database.Set<Brand>(),
            OrganizationCatalog.Regions => database.Set<Region>(),
            _ => throw new ArgumentOutOfRangeException(nameof(catalog))
        };
        return entries.Where(row => row.OrganizationId == organizationId);
    }

    private static string? MutationError(SessionActor actor, Guid organizationId) =>
        actor.OrganizationId != organizationId ? "not_found" : actor.Role == UserRole.Admin ? null : "forbidden";

    private static CatalogEntrySummary ToSummary(OrganizationCatalogEntry entry) =>
        new(entry.Id, entry.OrganizationId, entry.Name, entry.Code, entry.Version, entry.UpdatedAt);

    private static string EventCode(OrganizationCatalog catalog, bool updating)
    {
        var resource = catalog switch
        {
            OrganizationCatalog.LegalEntities => "legal_entity",
            OrganizationCatalog.Brands => "brand",
            OrganizationCatalog.Regions => "region",
            _ => throw new ArgumentOutOfRangeException(nameof(catalog))
        };
        return updating ? resource + "_updated" : resource + "_created";
    }
}
