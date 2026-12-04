using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Vacancies;

internal sealed class VacancyTemplates(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IVacancyTemplates
{
    public async Task<Result<PagedResult<VacancyTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search, VacancyTemplateSort sort,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<PagedResult<VacancyTemplateSummary>>.Failure("forbidden");
        }

        var organizationId = actor.OrganizationId!.Value;
        var revisions = database.Set<VacancyTemplateVersion>().AsNoTracking();
        var rows = from template in Active(database, organizationId).AsNoTracking()
                   join revision in revisions on new { TemplateId = template.Id, template.OrganizationId, template.Version }
                       equals new { revision.TemplateId, revision.OrganizationId, revision.Version }
                   select new { template.Id, revision.Name, template.Version, template.UpdatedAt };
        if (search is { Length: > 0 })
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search);
            rows = rows.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        var ordered = sort switch
        {
            VacancyTemplateSort.Oldest => rows.OrderBy(row => row.UpdatedAt),
            VacancyTemplateSort.Name => rows.OrderBy(row => row.Name),
            VacancyTemplateSort.NameDescending => rows.OrderByDescending(row => row.Name),
            _ => rows.OrderByDescending(row => row.UpdatedAt)
        };
        var list = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id)
            .Select(row => new VacancyTemplateSummary(row.Id, row.Name, row.Version, row.UpdatedAt)), page, cancellationToken);
        return new Result<PagedResult<VacancyTemplateSummary>>.Success(list);
    }

    public async Task<Result<VacancyTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<VacancyTemplateDetail>.Failure("forbidden");
        }

        var row = await FindRevisionAsync(database, actor.OrganizationId!.Value, id, version, cancellationToken);
        return row is null ? new Result<VacancyTemplateDetail>.Failure("not_found") : Success(row);
    }

    public Task<Result<VacancyTemplateDetail>> CreateAsync(SessionActor actor, VacancyTemplateDraft request, CancellationToken cancellationToken) =>
        WriteAsync<VacancyTemplateDetail>(actor, "vacancy_template_created", organizationId =>
        {
            var template = new VacancyTemplate(Guid.NewGuid(), organizationId, clock.GetUtcNow());
            database.Add(template);
            return Task.FromResult(AddRevision(template, request, actor));
        }, cancellationToken);

    public Task<Result<VacancyTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateVacancyTemplateRequest request,
        CancellationToken cancellationToken) => WriteAsync<VacancyTemplateDetail>(actor, "vacancy_template_revised", async organizationId =>
        {
            var template = await Active(database, organizationId).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return new Result<VacancyTemplateDetail>.Failure("not_found");
            }

            if (template.Version != request.Version)
            {
                return new Result<VacancyTemplateDetail>.Failure("version_conflict");
            }

            template.AddRevision(clock.GetUtcNow());
            return AddRevision(template, request.Draft, actor);
        }, cancellationToken);

    public Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "vacancy_template_archived", async organizationId =>
        {
            var template = await Active(database, organizationId).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return new Result<bool>.Failure("not_found");
            }

            if (template.Version != version)
            {
                return new Result<bool>.Failure("version_conflict");
            }

            template.Archive(clock.GetUtcNow());
            return new Result<bool>.Success(true);
        }, cancellationToken);

    internal static Task<VacancyTemplateVersion?> FindRevisionAsync(SmartHireDbContext database, Guid organizationId, Guid id,
        int? version, CancellationToken cancellationToken) =>
        (from template in Active(database, organizationId).AsNoTracking()
         join revision in database.Set<VacancyTemplateVersion>().AsNoTracking() on new { TemplateId = template.Id, template.OrganizationId }
             equals new { revision.TemplateId, revision.OrganizationId }
         where template.Id == id && revision.Version == (version ?? template.Version)
         select revision).SingleOrDefaultAsync(cancellationToken);

    private static IQueryable<VacancyTemplate> Active(SmartHireDbContext database, Guid organizationId) => database.Set<VacancyTemplate>()
        .Where(row => row.OrganizationId == organizationId && row.ArchivedAt == null);

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string eventCode, Func<Guid, Task<Result<T>>> apply,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor) || actor.Role != UserRole.Admin)
        {
            return new Result<T>.Failure("forbidden");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var organizationId = actor.OrganizationId!.Value;
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<T>.Failure("forbidden");
        }

        var result = await apply(organizationId);
        if (result is Result<T>.Success)
        {
            try
            {
                await audit.RecordAsync(eventCode, true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return new Result<T>.Failure("version_conflict");
            }
        }

        return result;
    }

    private Result<VacancyTemplateDetail> AddRevision(VacancyTemplate template, VacancyTemplateDraft request, SessionActor actor)
    {
        var row = new VacancyTemplateVersion(template, request.Name, request.Title, request.Location, request.EmploymentType!.Value,
            request.Content.ToContent(), actor.MembershipId!.Value);
        database.Add(row);
        return Success(row);
    }

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Admin or UserRole.Hr;

    private static Result<VacancyTemplateDetail> Success(VacancyTemplateVersion row) => new Result<VacancyTemplateDetail>.Success(new(
        row.TemplateId, row.Version, row.CreatedAt, new VacancyTemplateDraft(row.Name, row.Title, row.Location, row.EmploymentType,
            new VacancyContentRequest(row.Description, row.Requirements, row.Responsibilities, row.Criteria, row.SalaryMinMinor,
                row.SalaryMaxMinor, row.Currency))));
}
