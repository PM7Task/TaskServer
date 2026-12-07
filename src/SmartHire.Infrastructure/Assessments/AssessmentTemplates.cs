using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Assessments;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Assessments;

internal sealed class AssessmentTemplates(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IAssessmentTemplates
{
    public async Task<Result<PagedResult<AssessmentTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search,
        AssessmentTemplateSort sort, AssessmentType? type, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure<PagedResult<AssessmentTemplateSummary>>("forbidden");
        }

        var rows = from template in Active(actor.OrganizationId!.Value).AsNoTracking()
                   join revision in database.Set<StoredAssessmentTemplateVersion>().AsNoTracking()
                       on new { template.OrganizationId, TemplateId = template.Id, template.Version }
                       equals new { revision.OrganizationId, revision.TemplateId, revision.Version }
                   select new { template.Id, revision.Name, revision.Type, template.Version, template.UpdatedAt };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        if (type.HasValue)
        {
            rows = rows.Where(row => row.Type == type);
        }

        var ordered = sort switch
        {
            AssessmentTemplateSort.Oldest => rows.OrderBy(row => row.UpdatedAt),
            AssessmentTemplateSort.Name => rows.OrderBy(row => row.Name),
            AssessmentTemplateSort.NameDescending => rows.OrderByDescending(row => row.Name),
            _ => rows.OrderByDescending(row => row.UpdatedAt)
        };
        return new Result<PagedResult<AssessmentTemplateSummary>>.Success(
            await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id)
                .Select(row => new AssessmentTemplateSummary(row.Id, row.Name, row.Type, row.Version, row.UpdatedAt)), page, cancellationToken));
    }

    public async Task<Result<AssessmentTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure<AssessmentTemplateDetail>("forbidden");
        }

        var row = await FindActiveRevisionAsync(database, actor.OrganizationId!.Value, id, version, cancellationToken);
        return row is null ? Failure<AssessmentTemplateDetail>("not_found") : Detail(row);
    }

    public Task<Result<AssessmentTemplateDetail>> CreateAsync(SessionActor actor, AssessmentTemplateDraft request, CancellationToken cancellationToken) =>
        WriteAsync<AssessmentTemplateDetail>(actor, "assessment_template_created", organization =>
        {
            if (Normalize(request) is not { } draft)
            {
                return Task.FromResult(Failure<AssessmentTemplateDetail>("invalid_assessment_template"));
            }

            var template = new AssessmentTemplate(Guid.NewGuid(), organization, clock.SubmissionTime());
            database.Add(template);
            return Task.FromResult(AddRevision(template, draft, actor.MembershipId!.Value));
        }, cancellationToken);

    public Task<Result<AssessmentTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateAssessmentTemplateRequest request,
        CancellationToken cancellationToken) => WriteAsync<AssessmentTemplateDetail>(actor, "assessment_template_revised", async organization =>
        {
            var template = await Active(organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
            if (template is null)
            {
                return Failure<AssessmentTemplateDetail>("not_found");
            }

            if (template.Version != request.Version)
            {
                return Failure<AssessmentTemplateDetail>("version_conflict");
            }

            if (Normalize(request.Draft) is not { } draft)
            {
                return Failure<AssessmentTemplateDetail>("invalid_assessment_template");
            }

            template.Revise(clock.SubmissionTime());
            return AddRevision(template, draft, actor.MembershipId!.Value);
        }, cancellationToken);

    public Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "assessment_template_archived", async organization =>
        {
            var template = await Active(organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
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

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string code, Func<Guid, Task<Result<T>>> apply, CancellationToken cancellationToken)
    {
        if (!CanRead(actor) || actor.Role != UserRole.Admin)
        {
            return Failure<T>("forbidden");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        var organization = actor.OrganizationId!.Value;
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

    internal static Task<StoredAssessmentTemplateVersion?> FindActiveRevisionAsync(SmartHireDbContext database, Guid organizationId,
        Guid id, int? version, CancellationToken cancellationToken) =>
        (from template in Active(database, organizationId).AsNoTracking()
         join revision in database.Set<StoredAssessmentTemplateVersion>().AsNoTracking()
             on new { template.OrganizationId, TemplateId = template.Id } equals new { revision.OrganizationId, revision.TemplateId }
         where template.Id == id && revision.Version == (version ?? template.Version)
         select revision).SingleOrDefaultAsync(cancellationToken);

    private IQueryable<AssessmentTemplate> Active(Guid organization) => Active(database, organization);

    private static IQueryable<AssessmentTemplate> Active(SmartHireDbContext database, Guid organization) => database.Set<AssessmentTemplate>()
        .Where(row => row.OrganizationId == organization && row.ArchivedAt == null);

    private Result<AssessmentTemplateDetail> AddRevision(AssessmentTemplate template, AssessmentTemplateDraft draft, Guid author)
    {
        var stored = new StoredAssessmentTemplateVersion(template.OrganizationId, template.Id, template.Version, draft.Name, draft.Type!.Value,
            JsonSerializer.Serialize(draft.Content), template.UpdatedAt, author);
        database.Add(stored);
        return new Result<AssessmentTemplateDetail>.Success(new(template.Id, template.Version, template.UpdatedAt, draft));
    }

    private static Result<AssessmentTemplateDetail> Detail(StoredAssessmentTemplateVersion row) =>
        new Result<AssessmentTemplateDetail>.Success(new(row.TemplateId, row.Version, row.CreatedAt,
            new AssessmentTemplateDraft(row.Name, row.Type, ReadContent(row))));

    internal static AssessmentTemplateContent ReadContent(StoredAssessmentTemplateVersion row) =>
        JsonSerializer.Deserialize<AssessmentTemplateContent>(row.Content)!;

    private static AssessmentTemplateDraft? Normalize(AssessmentTemplateDraft draft)
    {
        var content = draft.Content;
        if (content.Questions.Any(question => question is null || !ValidQuestion(question))
            || content.Questions.Select(question => question.Id).Distinct().Count() != content.Questions.Length
            || content.Criteria.Any(criterion => criterion is null || criterion.Id == Guid.Empty)
            || content.Criteria.Select(criterion => criterion.Id).Distinct().Count() != content.Criteria.Length
            || content.Criteria.Select(criterion => criterion.Name.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() != content.Criteria.Length)
        {
            return null;
        }

        return draft with
        {
            Name = draft.Name.Trim(),
            Content = new AssessmentTemplateContent(content.Instructions.Trim(),
                content.Questions.Select(question => question with
                {
                    Prompt = question.Prompt.Trim(),
                    Options = question.Options?.Select(option => option with { Text = option.Text.Trim() }).ToArray() ?? []
                }).ToArray(),
                content.Criteria.Select(criterion => criterion with { Name = criterion.Name.Trim() }).ToArray())
        };
    }

    private static bool ValidQuestion(AssessmentQuestion question)
    {
        if (question.Id == Guid.Empty)
        {
            return false;
        }

        var options = question.Options ?? [];
        return question.Type switch
        {
            AssessmentQuestionType.FreeText => options.Length == 0,
            AssessmentQuestionType.SingleChoice or AssessmentQuestionType.MultipleChoice =>
                options.Length >= 2 && options.All(option => option is not null && option.Id != Guid.Empty)
                && options.Select(option => option.Id).Distinct().Count() == options.Length
                && options.Select(option => option.Text.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).Count() == options.Length,
            _ => false
        };
    }

    private static bool CanRead(SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Admin or UserRole.Hr;

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);
}
