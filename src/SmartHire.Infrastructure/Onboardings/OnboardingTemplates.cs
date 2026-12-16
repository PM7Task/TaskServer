using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Onboarding;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Onboardings;

internal sealed class OnboardingTemplates(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IOnboardingTemplates
{
    public async Task<Result<PagedResult<OnboardingTemplateSummary>>> ListAsync(SessionActor actor, PageRequest page, string? search,
        bool oldestFirst, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure<PagedResult<OnboardingTemplateSummary>>("forbidden");
        }

        var rows = from template in Active(database, actor.OrganizationId!.Value).AsNoTracking()
                   join revision in database.Set<StoredOnboardingTemplateRevision>().AsNoTracking()
                       on new { template.OrganizationId, TemplateId = template.Id, template.Version }
                       equals new { revision.OrganizationId, revision.TemplateId, revision.Version }
                   select new { template.Id, revision.Name, template.Version, template.UpdatedAt };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        var sorted = oldestFirst ? rows.OrderBy(row => row.UpdatedAt) : rows.OrderByDescending(row => row.UpdatedAt);
        var result = await DatabasePaging.ReadAsync(sorted.ThenBy(row => row.Id)
            .Select(row => new OnboardingTemplateSummary(row.Id, row.Name, row.Version, row.UpdatedAt)), page, cancellationToken);
        return new Result<PagedResult<OnboardingTemplateSummary>>.Success(result);
    }

    public async Task<Result<OnboardingTemplateDetail>> GetAsync(SessionActor actor, Guid id, int? version, CancellationToken cancellationToken)
    {
        if (!CanRead(actor))
        {
            return Failure<OnboardingTemplateDetail>("forbidden");
        }

        var revision = await FindRevisionAsync(database, actor.OrganizationId!.Value, id, version, cancellationToken);
        return revision is null ? Failure<OnboardingTemplateDetail>("not_found") : Detail(revision);
    }

    internal static Task<StoredOnboardingTemplateRevision?> FindRevisionAsync(SmartHireDbContext database, Guid organizationId, Guid id,
        int? version, CancellationToken cancellationToken) =>
        (from template in Active(database, organizationId).AsNoTracking()
         join revision in database.Set<StoredOnboardingTemplateRevision>().AsNoTracking()
             on new { template.OrganizationId, TemplateId = template.Id } equals new { revision.OrganizationId, revision.TemplateId }
         where template.Id == id && revision.Version == (version ?? template.Version)
         select revision).SingleOrDefaultAsync(cancellationToken);

    public Task<Result<OnboardingTemplateDetail>> CreateAsync(SessionActor actor, OnboardingTemplateDraft request, CancellationToken cancellationToken) =>
        WriteAsync(actor, "onboarding_template_created", organization =>
        {
            if (!ValidDraft(request))
            {
                return Task.FromResult(Failure<OnboardingTemplateDetail>("invalid_input"));
            }

            var template = new StoredOnboardingTemplate(Guid.NewGuid(), organization, clock.SubmissionTime());
            database.Add(template);
            return Task.FromResult(AddRevision(template, request, actor.MembershipId!.Value));
        }, cancellationToken);

    public Task<Result<OnboardingTemplateDetail>> UpdateAsync(SessionActor actor, Guid id, UpdateOnboardingTemplateRequest request,
        CancellationToken cancellationToken) => WriteAsync(actor, "onboarding_template_revised", async organization =>
    {
        var template = await Active(database, organization).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (template is null)
        {
            return Failure<OnboardingTemplateDetail>("not_found");
        }

        if (template.Version != request.Version)
        {
            return Failure<OnboardingTemplateDetail>("version_conflict");
        }

        if (!ValidDraft(request.Draft))
        {
            return Failure<OnboardingTemplateDetail>("invalid_input");
        }

        template.UpdatedAt = clock.SubmissionTime();
        template.Version = checked(template.Version + 1);
        return AddRevision(template, request.Draft, actor.MembershipId!.Value);
    }, cancellationToken);

    public Task<Result<bool>> ArchiveAsync(SessionActor actor, Guid id, int version, CancellationToken cancellationToken) =>
        WriteAsync<bool>(actor, "onboarding_template_archived", async organization =>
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

            template.ArchivedAt = clock.SubmissionTime();
            template.UpdatedAt = template.ArchivedAt.Value;
            return new Result<bool>.Success(true);
        }, cancellationToken);

    private async Task<Result<T>> WriteAsync<T>(SessionActor actor, string eventCode, Func<Guid, Task<Result<T>>> action,
        CancellationToken cancellationToken)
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

        var result = await action(organization);
        if (result is Result<T>.Success)
        {
            try
            {
                await audit.RecordAsync(eventCode, true, cancellationToken, actor.UserId, actor.SessionId, organization);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Failure<T>("version_conflict");
            }
        }

        return result;
    }

    private Result<OnboardingTemplateDetail> AddRevision(StoredOnboardingTemplate template, OnboardingTemplateDraft draft, Guid author)
    {
        var revision = new StoredOnboardingTemplateRevision(template.OrganizationId, template.Id, template.Version, draft.Name.Trim(),
            JsonSerializer.Serialize(draft.Tasks.Select(task => task with { Title = task.Title.Trim() }).ToArray()),
            template.UpdatedAt, author);
        database.Add(revision);
        return Detail(revision);
    }

    private static bool CanRead(SessionActor actor) =>
        actor.OrganizationId.HasValue && actor.MembershipId.HasValue && actor.Role is UserRole.Admin or UserRole.Hr;

    private static bool ValidDraft(OnboardingTemplateDraft request) => !string.IsNullOrWhiteSpace(request.Name)
        && request.Tasks is { Length: >= 1 and <= 50 } && request.Tasks.All(task =>
            task is { Owner: OnboardingTemplateOwner.Hr or OnboardingTemplateOwner.HiringManager }
            && !string.IsNullOrWhiteSpace(task.Title) && task.DueDaysFromStart is null or >= -365 and <= 365);

    private static IQueryable<StoredOnboardingTemplate> Active(SmartHireDbContext database, Guid organizationId) =>
        database.Set<StoredOnboardingTemplate>().Where(row => row.OrganizationId == organizationId && row.ArchivedAt == null);

    private static Result<OnboardingTemplateDetail> Detail(StoredOnboardingTemplateRevision row) => new Result<OnboardingTemplateDetail>.Success(
        new(row.TemplateId, row.Version, row.CreatedAt, new OnboardingTemplateDraft(row.Name, row.ReadTasks())));

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);
}

internal sealed class StoredOnboardingTemplate(Guid id, Guid organizationId, DateTimeOffset updatedAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public int Version { get; set; } = 1;
    public DateTimeOffset UpdatedAt { get; set; } = updatedAt;
    public DateTimeOffset? ArchivedAt { get; set; }
}

internal sealed record StoredOnboardingTemplateRevision(Guid OrganizationId, Guid TemplateId, int Version, string Name, string TasksJson,
    DateTimeOffset CreatedAt, Guid AuthorMembershipId)
{
    public OnboardingTemplateItem[] ReadTasks() =>
        JsonSerializer.Deserialize<OnboardingTemplateItem[]>(TasksJson) ?? throw new InvalidOperationException("Missing checklist template tasks.");
}

internal sealed record StoredOnboardingTemplateApplication(Guid OrganizationId, Guid OnboardingId, Guid TemplateId, int TemplateVersion,
    Guid AppliedByMembershipId, DateTimeOffset AppliedAt);
