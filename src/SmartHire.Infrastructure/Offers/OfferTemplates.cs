using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Offers;
using SmartHire.Domain.Common;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Offers;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Offers;

internal sealed class OfferTemplates(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IOfferTemplates
{
    public async Task<Result<PagedResult<OfferTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search, OfferTemplateSort sort,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure<PagedResult<OfferTemplateSummary>>("forbidden");
        }

        var rows = from template in Active(database, actor.OrganizationId!.Value).AsNoTracking()
                   join revision in database.Set<OfferTemplateVersion>().AsNoTracking()
                       on new { template.OrganizationId, TemplateId = template.Id, template.Version }
                       equals new { revision.OrganizationId, revision.TemplateId, revision.Version }
                   select new { template.Id, revision.Name, template.Version, template.UpdatedAt };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        var ordered = sort switch
        {
            OfferTemplateSort.Oldest => rows.OrderBy(row => row.UpdatedAt),
            OfferTemplateSort.Name => rows.OrderBy(row => row.Name),
            OfferTemplateSort.NameDescending => rows.OrderByDescending(row => row.Name),
            _ => rows.OrderByDescending(row => row.UpdatedAt)
        };
        var result = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id)
            .Select(row => new OfferTemplateSummary(row.Id, row.Name, row.Version, row.UpdatedAt)), page, cancellationToken);
        return new Result<PagedResult<OfferTemplateSummary>>.Success(result);
    }

    public async Task<Result<OfferTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure<OfferTemplateDetail>("forbidden");
        }

        var revision = await FindActiveRevisionAsync(database, actor.OrganizationId!.Value, id, version, cancellationToken);
        return revision is null ? Failure<OfferTemplateDetail>("not_found") : Detail(revision);
    }

    public Task<Result<OfferTemplateDetail>> CreateAsync(SessionActor actor, OfferTemplateDraft request, CancellationToken cancellationToken) =>
        WriteAsync<OfferTemplateDetail>(actor, "offer_template_created", organization =>
        {
            var template = new OfferTemplate(Guid.NewGuid(), organization, clock.SubmissionTime());
            database.Add(template);
            return Task.FromResult(AddRevision(template, request, actor.MembershipId!.Value));
        }, cancellationToken);

    public Task<Result<OfferTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOfferTemplateRequest request, CancellationToken cancellationToken) =>
        WriteAsync<OfferTemplateDetail>(actor, "offer_template_revised", async organization =>
        {
            var template = await Active(database, organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return Failure<OfferTemplateDetail>("not_found");
            }

            if (template.Version != request.Version)
            {
                return Failure<OfferTemplateDetail>("version_conflict");
            }

            template.Revise(clock.SubmissionTime());
            return AddRevision(template, request.Draft, actor.MembershipId!.Value);
        }, cancellationToken);

    public Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "offer_template_archived", async organization =>
        {
            var template = await Active(database, organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return Failure<bool>("not_found");
            }

            if (template.Version != version)
            {
                return Failure<bool>("version_conflict");
            }

            template.Archive(clock.SubmissionTime());
            return new Result<bool>.Success(true);
        }, cancellationToken);

    internal static Task<OfferTemplateVersion?> FindActiveRevisionAsync(SmartHireDbContext database, Guid organization, Guid id, int? version,
        CancellationToken cancellationToken) =>
        (from template in Active(database, organization).AsNoTracking()
         join revision in database.Set<OfferTemplateVersion>().AsNoTracking()
             on new { template.OrganizationId, TemplateId = template.Id } equals new { revision.OrganizationId, revision.TemplateId }
         where template.Id == id && revision.Version == (version ?? template.Version)
         select revision).SingleOrDefaultAsync(cancellationToken);

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string code, Func<Guid, Task<Result<T>>> apply, CancellationToken cancellationToken)
    {
        if (!CanRead(actor) || actor.Role != UserRole.Admin)
        {
            return Failure<T>("forbidden");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure<T>("forbidden");
        }

        var result = await apply(organization);
        if (result is Result<T>.Success)
        {
            try
            {
                await audit.RecordAsync(code, true, cancellationToken, actor.UserId, actor.SessionId, organization);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Failure<T>("version_conflict");
            }
        }

        return result;
    }

    private Result<OfferTemplateDetail> AddRevision(OfferTemplate template, OfferTemplateDraft draft, Guid author)
    {
        var revision = new OfferTemplateVersion(template, draft.Name, new Money(draft.CompensationMinor, draft.Currency), draft.Conditions, author);
        database.Add(revision);
        return Detail(revision);
    }

    private static IQueryable<OfferTemplate> Active(SmartHireDbContext database, Guid organization) => database.Set<OfferTemplate>()
        .Where(row => row.OrganizationId == organization && row.ArchivedAt == null);

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Admin or UserRole.Hr;

    private static Result<OfferTemplateDetail> Detail(OfferTemplateVersion revision) => new Result<OfferTemplateDetail>.Success(new(
        revision.TemplateId, revision.Version, revision.CreatedAt,
        new OfferTemplateDraft(revision.Name, revision.CompensationMinor, revision.Currency, revision.Conditions)));

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);
}
