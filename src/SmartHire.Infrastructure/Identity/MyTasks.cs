using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Communications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Identity;

internal sealed class MyTasks(SmartHireDbContext database, TimeProvider clock) : IMyTasks
{
    public async Task<Result<PagedResult<MyTask>>> ListAsync(SessionActor actor, PageRequest page, bool overdueOnly, CancellationToken cancellationToken)
    {
        if (actor.Role != UserRole.Candidate && (!actor.OrganizationId.HasValue || !actor.MembershipId.HasValue
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken)))
        {
            return new Result<PagedResult<MyTask>>.Failure("forbidden");
        }

        var tasks = actor.Role switch
        {
            UserRole.Candidate => CandidateTasks(actor),
            UserRole.Hr or UserRole.HiringManager => HiringTasks(actor),
            UserRole.Interviewer => InterviewerTasks(actor),
            UserRole.Admin => OrganizationTasks(actor.OrganizationId!.Value),
            _ => throw new InvalidOperationException("Unexpected task feed role.")
        };
        var now = clock.SubmissionTime();
        if (overdueOnly)
        {
            tasks = tasks.Where(row => row.DueAt <= now);
        }

        var result = await DatabasePaging.ReadAsync(tasks.OrderBy(row => row.DueAt == null).ThenBy(row => row.DueAt)
            .ThenByDescending(row => row.UpdatedAt).ThenBy(row => row.Kind).ThenBy(row => row.EntityId).ThenBy(row => row.SourceId),
            page, cancellationToken);
        return new Result<PagedResult<MyTask>>.Success(new(result.Items.Select(row => ToTask(row, now)).ToArray(), result.Page, result.PageSize, result.Total));
    }

    private IQueryable<TaskRow> CandidateTasks(SessionActor actor) => database.Users.AsNoTracking()
        .Where(user => user.Id == actor.UserId && user.IsCandidate
            && !database.CandidateProfiles.Any(profile => profile.UserId == user.Id && profile.ResumeTitle != null))
        .Select(user => new TaskRow
        {
            Kind = MyTaskKind.CompleteResume,
            EntityId = user.Id,
            SourceId = null,
            DueAt = null,
            UpdatedAt = user.CreatedAt
        });

    private IQueryable<TaskRow> OrganizationTasks(Guid organization) => database.Organizations.AsNoTracking()
        .Where(row => row.Id == organization && !database.Departments.Any(department => department.OrganizationId == row.Id))
        .Select(row => new TaskRow
        {
            Kind = MyTaskKind.CreateDepartment,
            EntityId = row.Id,
            SourceId = null,
            DueAt = null,
            UpdatedAt = row.UpdatedAt
        });

    private IQueryable<TaskRow> HiringTasks(SessionActor actor)
    {
        var vacancies = database.VacanciesVisibleTo(actor).AsNoTracking();
        var applications = database.ApplicationsForVacancies(vacancies).ActiveApplications();
        if (actor.Role == UserRole.Hr)
        {
            return vacancies.Where(row => row.Status == VacancyStatus.Draft || row.Status == VacancyStatus.Approved)
                .Select(row => new TaskRow
                {
                    Kind = row.Status == VacancyStatus.Draft ? MyTaskKind.SubmitVacancy : MyTaskKind.PublishVacancy,
                    EntityId = row.Id,
                    SourceId = null,
                    DueAt = null,
                    UpdatedAt = row.UpdatedAt
                })
                .Concat(ApplicationTasks(applications.Where(row => row.StageAssigneeRole == UserRole.Hr
                    || row.PipelineTemplateId == null && row.CanonicalStage == ApplicationStage.New), MyTaskKind.ReviewApplication))
                .Concat(MessageFollowUps(actor.OrganizationId!.Value, database.ApplicationsForVacancies(vacancies)));
        }

        var shortlists = ApplicationDecisions.Shortlists(database);
        return vacancies.Where(row => row.Status == VacancyStatus.PendingApproval).Select(row => new TaskRow
        {
            Kind = MyTaskKind.ApproveVacancy,
            EntityId = row.Id,
            SourceId = null,
            DueAt = null,
            UpdatedAt = row.UpdatedAt
        }).Concat(ApplicationTasks(applications
            .Where(row => row.CanonicalStage == ApplicationStage.Screening || row.CanonicalStage == ApplicationStage.Interview
                || row.CanonicalStage == ApplicationStage.Assessment || row.CanonicalStage == ApplicationStage.FinalDecision)
            .Where(row => !shortlists.Any(decision => decision.OrganizationId == row.OrganizationId && decision.ApplicationId == row.Id)),
            MyTaskKind.DecideApplication));
    }

    private IQueryable<TaskRow> MessageFollowUps(Guid organizationId, IQueryable<CandidateApplication> applications) =>
        from task in database.Set<StoredMessageFollowUp>().AsNoTracking()
        join message in database.Set<StoredApplicationMessage>() on new { task.OrganizationId, Id = task.MessageId }
            equals new { message.OrganizationId, message.Id }
        join application in applications on new { message.OrganizationId, Id = message.ApplicationId }
            equals new { application.OrganizationId, application.Id }
        join candidate in database.Set<RecruitingCandidate>() on new { application.OrganizationId, Id = application.CandidateId }
            equals new { candidate.OrganizationId, candidate.Id }
        where task.OrganizationId == organizationId && task.CompletedAt == null && candidate.UserId == message.CandidateUserId
        select new TaskRow
        {
            Kind = MyTaskKind.FollowUpMessage,
            EntityId = application.Id,
            SourceId = message.Id,
            DueAt = task.DueAt,
            UpdatedAt = task.UpdatedAt
        };

    private IQueryable<TaskRow> InterviewerTasks(SessionActor actor)
    {
        var organization = actor.OrganizationId!.Value;
        var vacancies = database.Set<Vacancy>().AsNoTracking().Where(row => row.OrganizationId == organization);
        if (actor.DepartmentId.HasValue)
        {
            var departments = database.DepartmentsInScope(organization, actor.DepartmentId);
            vacancies = vacancies.Where(row => departments.Any(department => department.Id == row.DepartmentId));
        }

        var assigned = database.ApplicationsForVacancies(vacancies).ActiveApplications()
            .Where(row => row.CanonicalStage == ApplicationStage.Interview && row.StageAssigneeRole == UserRole.Interviewer
                && row.StageAssigneeMembershipId == actor.MembershipId);
        return ApplicationTasks(assigned, MyTaskKind.PrepareInterview);
    }

    private static IQueryable<TaskRow> ApplicationTasks(IQueryable<CandidateApplication> applications, MyTaskKind kind) =>
        applications.Select(row => new TaskRow
        {
            Kind = kind,
            EntityId = row.Id,
            SourceId = row.StageId,
            DueAt = row.StageDueAt,
            UpdatedAt = row.UpdatedAt
        });

    private static MyTask ToTask(TaskRow row, DateTimeOffset now)
    {
        var entityType = row.Kind switch
        {
            MyTaskKind.CompleteResume => "profile",
            MyTaskKind.SubmitVacancy or MyTaskKind.PublishVacancy or MyTaskKind.ApproveVacancy => "vacancy",
            MyTaskKind.CreateDepartment => "organization",
            MyTaskKind.PrepareInterview => "stageAssignment",
            _ => "application"
        };
        var id = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes($"{row.Kind}:{row.EntityId:N}:{row.SourceId:N}")));
        var entityId = row.Kind is MyTaskKind.CompleteResume or MyTaskKind.PrepareInterview ? (Guid?)null : row.EntityId;
        return new MyTask(id, row.Kind, entityType, entityId, row.DueAt, row.UpdatedAt, row.DueAt <= now)
        {
            MessageId = row.Kind == MyTaskKind.FollowUpMessage ? row.SourceId : null
        };
    }

    private sealed class TaskRow
    {
        public MyTaskKind Kind { get; init; }
        public Guid EntityId { get; init; }
        public Guid? SourceId { get; init; }
        public DateTimeOffset? DueAt { get; init; }
        public DateTimeOffset UpdatedAt { get; init; }
    }
}
