using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;
using SmartHire.Domain.Communications;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Communications;

internal sealed class MessageTemplates(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IMessageTemplates
{
    public async Task<Result<PagedResult<MessageTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page,
        string? search, bool oldestFirst, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<PagedResult<MessageTemplateSummary>>.Failure("forbidden");
        }

        var templates = from template in Active(actor.OrganizationId!.Value).AsNoTracking()
                        join revision in database.Set<MessageTemplateVersion>().AsNoTracking()
                            on new { template.OrganizationId, TemplateId = template.Id, template.Version }
                            equals new { revision.OrganizationId, revision.TemplateId, revision.Version }
                        select new { template.Id, revision.Name, template.Version, template.UpdatedAt };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search.Trim());
            templates = templates.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        var ordered = oldestFirst ? templates.OrderBy(row => row.UpdatedAt) : templates.OrderByDescending(row => row.UpdatedAt);
        var result = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id)
            .Select(row => new MessageTemplateSummary(row.Id, row.Name, row.Version, row.UpdatedAt)), page, cancellationToken);
        return new Result<PagedResult<MessageTemplateSummary>>.Success(result);
    }

    public async Task<Result<MessageTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return new Result<MessageTemplateDetail>.Failure("forbidden");
        }

        var match = await FindRevisionAsync(database, actor.OrganizationId!.Value, id, version, cancellationToken);
        return match is null ? new Result<MessageTemplateDetail>.Failure("not_found") : Detail(match);
    }

    internal static Task<MessageTemplateVersion?> FindRevisionAsync(SmartHireDbContext database, Guid organizationId, Guid id,
        int? version, CancellationToken cancellationToken)
    {
        var revisions = from template in database.Set<MessageTemplate>().AsNoTracking()
                        join revision in database.Set<MessageTemplateVersion>().AsNoTracking()
                            on new { template.OrganizationId, TemplateId = template.Id } equals new { revision.OrganizationId, revision.TemplateId }
                        where template.OrganizationId == organizationId && template.ArchivedAt == null
                            && template.Id == id && revision.Version == (version ?? template.Version)
                        select revision;
        return revisions.SingleOrDefaultAsync(cancellationToken);
    }

    public Task<Result<MessageTemplateDetail>> CreateAsync(SessionActor actor, MessageTemplateDraft request, CancellationToken cancellationToken) =>
        WriteAsync<MessageTemplateDetail>(actor, "message_template_created", organization =>
        {
            if (!ValidDraft(request))
            {
                return Task.FromResult<Result<MessageTemplateDetail>>(new Result<MessageTemplateDetail>.Failure("invalid_input"));
            }

            var template = new MessageTemplate(Guid.NewGuid(), organization, clock.SubmissionTime());
            database.Add(template);
            return Task.FromResult(AddRevision(template, request, actor.MembershipId!.Value));
        }, cancellationToken);

    public Task<Result<MessageTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateMessageTemplateRequest request,
        CancellationToken cancellationToken) =>
        WriteAsync<MessageTemplateDetail>(actor, "message_template_revised", async organization =>
        {
            var template = await Active(organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return new Result<MessageTemplateDetail>.Failure("not_found");
            }

            if (template.Version != request.Version)
            {
                return new Result<MessageTemplateDetail>.Failure("version_conflict");
            }

            if (!ValidDraft(request.Draft))
            {
                return new Result<MessageTemplateDetail>.Failure("invalid_input");
            }

            template.Revise(clock.SubmissionTime());
            return AddRevision(template, request.Draft, actor.MembershipId!.Value);
        }, cancellationToken);

    public Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "message_template_archived", async organization =>
        {
            var template = await Active(organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return new Result<bool>.Failure("not_found");
            }

            if (template.Version != version)
            {
                return new Result<bool>.Failure("version_conflict");
            }

            template.Archive(clock.SubmissionTime());
            return new Result<bool>.Success(true);
        }, cancellationToken);

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string code, Func<Guid, Task<Result<T>>> apply,
        CancellationToken cancellationToken)
    {
        if (!CanRead(actor) || actor.Role != UserRole.Admin)
        {
            return new Result<T>.Failure("forbidden");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<T>.Failure("forbidden");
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
                return new Result<T>.Failure("version_conflict");
            }
        }

        return result;
    }

    private IQueryable<MessageTemplate> Active(Guid organization) => database.Set<MessageTemplate>()
        .Where(row => row.OrganizationId == organization && row.ArchivedAt == null);

    private Result<MessageTemplateDetail> AddRevision(MessageTemplate template, MessageTemplateDraft draft, Guid author)
    {
        var revision = new MessageTemplateVersion(template.OrganizationId, template.Id, template.Version, draft.Name.Trim(),
            draft.Subject.Trim(), draft.Body.Trim(), template.UpdatedAt, author);
        database.Add(revision);
        return Detail(revision);
    }

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Admin or UserRole.Hr;

    private static bool ValidDraft(MessageTemplateDraft request) => !string.IsNullOrWhiteSpace(request.Name)
        && !string.IsNullOrWhiteSpace(request.Subject) && !string.IsNullOrWhiteSpace(request.Body)
        && MessageTemplateVersion.HasValidPlaceholders(request.Subject) && MessageTemplateVersion.HasValidPlaceholders(request.Body);

    private static Result<MessageTemplateDetail> Detail(MessageTemplateVersion row) => new Result<MessageTemplateDetail>.Success(new(
        row.TemplateId, row.Version, row.CreatedAt, new MessageTemplateDraft(row.Name, row.Subject, row.Body)));
}
