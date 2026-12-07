using Microsoft.EntityFrameworkCore;
using Npgsql;
using SmartHire.Application.Assessments;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Assessments;

internal sealed class Assessments(SmartHireDbContext database, TimeProvider clock, AuthPersistence audit) : IAssessments
{
    public async Task<Result<PagedResult<AssessmentSummary>>> ListAsync(SessionActor actor, AssessmentQuery query, bool candidateView,
        CancellationToken cancellationToken)
    {
        if (candidateView ? !IsCandidate(actor) : !actor.CanReadVacancies())
        {
            return Failure<PagedResult<AssessmentSummary>>("forbidden");
        }

        var now = clock.SubmissionTime();
        var rows = from assignment in Visible(actor)
                   join template in database.Set<StoredAssessmentTemplateVersion>().AsNoTracking()
                       on new { assignment.OrganizationId, assignment.TemplateId, Version = assignment.TemplateVersion }
                       equals new { template.OrganizationId, template.TemplateId, template.Version }
                   select new
                   {
                       assignment.Id,
                       assignment.ApplicationId,
                       template.Name,
                       template.Type,
                       assignment.AssignedAt,
                       assignment.DueAt,
                       Status = assignment.Status == AssessmentStatus.Assigned && assignment.DueAt <= now
                           ? AssessmentStatus.Expired : assignment.Status,
                       assignment.Version
                   };
        if (query.ApplicationId is Guid applicationId)
        {
            rows = rows.Where(row => row.ApplicationId == applicationId);
        }

        if (query.Status is AssessmentStatus status)
        {
            rows = rows.Where(row => row.Status == status);
        }

        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(query.Search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Name, pattern, "\\"));
        }

        var ordered = query.LatestDeadlineFirst ? rows.OrderByDescending(row => row.DueAt) : rows.OrderBy(row => row.DueAt);
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id).Select(row => new AssessmentSummary(row.Id, row.ApplicationId,
            row.Name, row.Type, row.AssignedAt, row.DueAt, row.Status, row.Version)), query.Page, cancellationToken);
        return new Result<PagedResult<AssessmentSummary>>.Success(page);
    }

    public async Task<Result<CandidateAssessmentDetail>> GetCandidateAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor))
        {
            return Failure<CandidateAssessmentDetail>("forbidden");
        }

        var assignment = await Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (assignment is null)
        {
            return Failure<CandidateAssessmentDetail>("not_found");
        }

        var template = await PinnedRevisionAsync(assignment, cancellationToken);
        var content = AssessmentTemplates.ReadContent(template);
        return new Result<CandidateAssessmentDetail>.Success(new(ToSummary(assignment, template, clock.SubmissionTime()),
            content.Instructions, content.Questions));
    }

    public async Task<Result<StaffAssessmentDetail>> GetStaffAsync(SessionActor actor, Guid id, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure<StaffAssessmentDetail>("forbidden");
        }

        var assignment = await Visible(actor).SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (assignment is null)
        {
            return Failure<StaffAssessmentDetail>("not_found");
        }

        return StaffDetail(assignment, await PinnedRevisionAsync(assignment, cancellationToken));
    }

    public async Task<Result<StaffAssessmentDetail>> AssignAsync(SessionActor actor, AssignAssessmentRequest request, CancellationToken cancellationToken)
    {
        if (!CanManage(actor))
        {
            return Failure<StaffAssessmentDetail>("forbidden");
        }

        var dueAt = new DateTimeOffset(request.DueAt.UtcTicks - request.DueAt.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);
        if (request.ApplicationId == Guid.Empty || request.TemplateId == Guid.Empty || dueAt <= clock.SubmissionTime())
        {
            return Failure<StaffAssessmentDetail>("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organization, cancellationToken))
        {
            return Failure<StaffAssessmentDetail>("forbidden");
        }

        var application = await VisibleApplications(actor).SingleOrDefaultAsync(row => row.Id == request.ApplicationId, cancellationToken);
        if (application is null)
        {
            return Failure<StaffAssessmentDetail>("not_found");
        }

        if (!application.CanWithdraw || !await database.Set<RecruitingCandidate>().AnyAsync(row => row.OrganizationId == organization
            && row.Id == application.CandidateId && row.UserId != null, cancellationToken))
        {
            return Failure<StaffAssessmentDetail>("invalid_transition");
        }

        var template = await AssessmentTemplates.FindActiveRevisionAsync(database, organization, request.TemplateId, request.TemplateVersion,
            cancellationToken);
        if (template is null)
        {
            return Failure<StaffAssessmentDetail>("not_found");
        }

        var prior = await database.Set<AssessmentAssignment>().SingleOrDefaultAsync(row => row.OrganizationId == organization
            && row.ApplicationId == request.ApplicationId && row.TemplateId == request.TemplateId
            && (row.Status == AssessmentStatus.Assigned || row.Status == AssessmentStatus.Submitted), cancellationToken);
        var now = clock.SubmissionTime();
        if (dueAt <= now)
        {
            return Failure<StaffAssessmentDetail>("invalid_input");
        }

        if (prior is not null && prior.StatusAt(now) != AssessmentStatus.Expired)
        {
            return Failure<StaffAssessmentDetail>("assessment_exists");
        }

        var assignment = new AssessmentAssignment(Guid.NewGuid(), organization, application.Id, template.TemplateId, template.Version,
            actor.MembershipId!.Value, now, dueAt);
        try
        {
            if (prior is not null)
            {
                prior.Expire(now);
                await database.SaveChangesAsync(cancellationToken);
            }

            database.Add(assignment);
            await audit.RecordAsync("assessment_assigned", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<StaffAssessmentDetail>("version_conflict");
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException
        { SqlState: PostgresErrorCodes.UniqueViolation, ConstraintName: AssessmentAssignmentConfiguration.OpenAssignmentIndex })
        {
            return Failure<StaffAssessmentDetail>("assessment_exists");
        }

        return StaffDetail(assignment, template);
    }

    public async Task<Result<AssessmentSummary>> CancelAsync(SessionActor actor, Guid id, CancelAssessmentRequest request,
        CancellationToken cancellationToken)
    {
        if (!CanManage(actor))
        {
            return Failure<AssessmentSummary>("forbidden");
        }

        var reason = request.Reason.Trim();
        if (reason.Length == 0 || reason.Contains('\0'))
        {
            return Failure<AssessmentSummary>("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (!await LockContextAsync(actor, organization, cancellationToken))
        {
            return Failure<AssessmentSummary>("forbidden");
        }

        var assignment = await Visible(actor).AsTracking().SingleOrDefaultAsync(row => row.Id == id, cancellationToken);
        if (assignment is null)
        {
            return Failure<AssessmentSummary>("not_found");
        }

        if (assignment.Version != request.Version)
        {
            return Failure<AssessmentSummary>("version_conflict");
        }

        var now = clock.SubmissionTime();
        if (assignment.StatusAt(now) != AssessmentStatus.Assigned)
        {
            return Failure<AssessmentSummary>("invalid_transition");
        }

        var template = await PinnedRevisionAsync(assignment, cancellationToken);
        assignment.Cancel(now, reason);
        try
        {
            await audit.RecordAsync("assessment_cancelled", true, cancellationToken, actor.UserId, actor.SessionId, organization);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<AssessmentSummary>("version_conflict");
        }

        return new Result<AssessmentSummary>.Success(ToSummary(assignment, template, now));
    }

    private IQueryable<AssessmentAssignment> Visible(SessionActor actor)
    {
        var applications = VisibleApplications(actor);
        return database.Set<AssessmentAssignment>().AsNoTracking().Where(row =>
            applications.Any(application => application.OrganizationId == row.OrganizationId && application.Id == row.ApplicationId));
    }

    private IQueryable<CandidateApplication> VisibleApplications(SessionActor actor) => IsCandidate(actor)
        ? database.Set<CandidateApplication>().AsNoTracking().Where(application => database.Set<RecruitingCandidate>().Any(candidate =>
            candidate.OrganizationId == application.OrganizationId && candidate.Id == application.CandidateId && candidate.UserId == actor.UserId))
        : database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));

    private Task<StoredAssessmentTemplateVersion> PinnedRevisionAsync(AssessmentAssignment assignment, CancellationToken cancellationToken) =>
        database.Set<StoredAssessmentTemplateVersion>().AsNoTracking().SingleAsync(row => row.OrganizationId == assignment.OrganizationId
            && row.TemplateId == assignment.TemplateId && row.Version == assignment.TemplateVersion, cancellationToken);

    private async Task<bool> LockContextAsync(SessionActor actor, Guid organization, CancellationToken cancellationToken) =>
        await database.LockOrganizationAsync(organization, cancellationToken) is not null
        && await database.VacancyMembershipStillActiveAsync(actor, cancellationToken);

    private Result<StaffAssessmentDetail> StaffDetail(AssessmentAssignment row, StoredAssessmentTemplateVersion template)
    {
        var content = AssessmentTemplates.ReadContent(template);
        return new Result<StaffAssessmentDetail>.Success(new(ToSummary(row, template, clock.SubmissionTime()), row.TemplateId,
            row.TemplateVersion, content.Instructions, content.Questions, content.Criteria, row.CancellationReason));
    }

    private static AssessmentSummary ToSummary(AssessmentAssignment row, StoredAssessmentTemplateVersion template, DateTimeOffset now) =>
        new(row.Id, row.ApplicationId, template.Name, template.Type, row.AssignedAt, row.DueAt, row.StatusAt(now), row.Version);

    private static bool IsCandidate(SessionActor actor) => actor.Role == UserRole.Candidate && actor.OrganizationId is null && actor.MembershipId is null;

    private static bool CanManage(SessionActor actor) => actor.Role == UserRole.Hr && actor.CanReadVacancies();

    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);
}
