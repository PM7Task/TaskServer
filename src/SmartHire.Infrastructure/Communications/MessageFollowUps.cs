using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Communications;

internal sealed partial class ApplicationMessages
{
    public async Task<Result<MessageFollowUp>> GetFollowUpAsync(SessionActor actor, Guid messageId, CancellationToken cancellationToken)
    {
        if (!IsRecruiter(actor))
        {
            return Failure<MessageFollowUp>("forbidden");
        }

        var result = await (from message in FollowUpMessages(actor, messageId)
                            join task in database.Set<StoredMessageFollowUp>().AsNoTracking()
                                on new { message.OrganizationId, message.Id } equals new { task.OrganizationId, Id = task.MessageId }
                            select new MessageFollowUp(message.Id, message.ApplicationId, task.Version, task.DueAt, task.UpdatedAt, task.CompletedAt))
            .SingleOrDefaultAsync(cancellationToken);
        return result is null ? Failure<MessageFollowUp>("not_found") : new Result<MessageFollowUp>.Success(result);
    }

    public async Task<Result<MessageFollowUp>> SaveFollowUpAsync(SessionActor actor, Guid messageId, SaveMessageFollowUpRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsRecruiter(actor))
        {
            return Failure<MessageFollowUp>("forbidden");
        }

        var now = clock.SubmissionTime();
        var dueAt = request.DueAt is { } requestedDueAt ? Normalize(requestedDueAt) : (DateTimeOffset?)null;
        if (request.Complete ? dueAt.HasValue || !request.Version.HasValue : !dueAt.HasValue || dueAt <= now)
        {
            return Failure<MessageFollowUp>("invalid_input");
        }

        var organizationId = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure<MessageFollowUp>("forbidden");
        }

        var message = await FollowUpMessages(actor, messageId).SingleOrDefaultAsync(cancellationToken);
        if (message is null)
        {
            return Failure<MessageFollowUp>("not_found");
        }

        var task = await database.Set<StoredMessageFollowUp>()
            .SingleOrDefaultAsync(row => row.OrganizationId == organizationId && row.MessageId == messageId, cancellationToken);
        if (task?.Version != request.Version)
        {
            return Failure<MessageFollowUp>("version_conflict");
        }

        if (task?.CompletedAt is not null)
        {
            return Failure<MessageFollowUp>("follow_up_completed");
        }

        string auditCode;
        if (task is null)
        {
            task = new StoredMessageFollowUp(organizationId, messageId, actor.MembershipId!.Value, dueAt!.Value, now);
            database.Add(task);
            auditCode = "message_follow_up_created";
        }
        else if (request.Complete)
        {
            task.Complete(now);
            auditCode = "message_follow_up_completed";
        }
        else
        {
            task.Reschedule(dueAt!.Value, now);
            auditCode = "message_follow_up_rescheduled";
        }

        try
        {
            database.Add(new StoredMessageFollowUpEvent(task.OrganizationId, task.MessageId, task.Version, task.UpdatedAt,
                task.CompletedAt.HasValue));
            await audit.RecordAsync(auditCode, true, cancellationToken, actor.UserId, actor.SessionId, organizationId);
            await transaction.CommitAsync(cancellationToken);
        }
        catch (DbUpdateConcurrencyException)
        {
            return Failure<MessageFollowUp>("version_conflict");
        }

        return new Result<MessageFollowUp>.Success(new(messageId, message.ApplicationId, task.Version, task.DueAt,
            task.UpdatedAt, task.CompletedAt));
    }

    private IQueryable<StoredApplicationMessage> FollowUpMessages(SessionActor actor, Guid messageId)
    {
        var owners = from application in database.Set<CandidateApplication>()
                     join candidate in database.Set<RecruitingCandidate>()
                         on new { application.OrganizationId, Id = application.CandidateId } equals new { candidate.OrganizationId, candidate.Id }
                     select new { application.OrganizationId, application.Id, candidate.UserId };
        return Visible(actor).Where(message => message.Id == messageId
            && owners.Any(application => application.OrganizationId == message.OrganizationId
                && application.Id == message.ApplicationId && application.UserId == message.CandidateUserId));
    }

    private static DateTimeOffset Normalize(DateTimeOffset timestamp) =>
        new(timestamp.UtcTicks - timestamp.UtcTicks % TimeSpan.TicksPerMicrosecond, TimeSpan.Zero);
}

internal sealed record StoredMessageFollowUpEvent(Guid OrganizationId, Guid MessageId, int Version, DateTimeOffset OccurredAt, bool Completed);

internal sealed class StoredMessageFollowUp(Guid organizationId, Guid messageId, Guid createdByMembershipId,
    DateTimeOffset dueAt, DateTimeOffset updatedAt)
{
    public Guid OrganizationId { get; private set; } = organizationId;
    public Guid MessageId { get; private set; } = messageId;
    public Guid CreatedByMembershipId { get; private set; } = createdByMembershipId;
    public int Version { get; private set; } = 1;
    public DateTimeOffset DueAt { get; private set; } = dueAt;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public DateTimeOffset? CompletedAt { get; private set; }

    public void Complete(DateTimeOffset now)
    {
        CompletedAt = now;
        UpdatedAt = now;
        Version = checked(Version + 1);
    }

    public void Reschedule(DateTimeOffset dueAt, DateTimeOffset now)
    {
        DueAt = dueAt;
        UpdatedAt = now;
        Version = checked(Version + 1);
    }
}
