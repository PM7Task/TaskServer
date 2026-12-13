using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Communications;

internal sealed partial class ApplicationMessages(SmartHireDbContext database, AuthPersistence audit, TimeProvider clock, ApplicationEmailSender email)
    : IApplicationMessages
{
    public async Task<Result<PagedResult<ApplicationMessage>>> ListAsync(SessionActor actor, Guid applicationId,
        CommunicationQuery query, CancellationToken cancellationToken)
    {
        if (!IsRecruiter(actor))
        {
            return Failure<PagedResult<ApplicationMessage>>("forbidden");
        }

        if (!await StaffApplications(actor).AnyAsync(row => row.Id == applicationId, cancellationToken))
        {
            return Failure<PagedResult<ApplicationMessage>>("not_found");
        }

        return await ReadPageAsync(Visible(actor).Where(row => row.ApplicationId == applicationId), query, cancellationToken);
    }

    public Task<Result<PagedResult<ApplicationMessage>>> MineAsync(SessionActor actor, CommunicationQuery query,
        CancellationToken cancellationToken) => IsCandidate(actor)
        ? ReadPageAsync(Visible(actor), query, cancellationToken)
        : Task.FromResult(Failure<PagedResult<ApplicationMessage>>("forbidden"));

    public async Task<Result<ApplicationMessage>> SendAsync(SessionActor actor, Guid applicationId, SendApplicationMessageRequest request,
        CancellationToken cancellationToken)
    {
        if (!IsRecruiter(actor))
        {
            return Failure<ApplicationMessage>("forbidden");
        }

        var organizationId = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organizationId, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure<ApplicationMessage>("forbidden");
        }

        var target = await (from application in StaffApplications(actor)
                            join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
                                on new { application.OrganizationId, Id = application.CandidateId } equals new { candidate.OrganizationId, candidate.Id }
                            where application.Id == applicationId
                            select new { candidate.UserId, candidate.DisplayName, application.VacancyTitle })
            .SingleOrDefaultAsync(cancellationToken);
        if (target is null)
        {
            return Failure<ApplicationMessage>("not_found");
        }

        if (target.UserId is not Guid userId)
        {
            return Failure<ApplicationMessage>("candidate_account_required");
        }

        var subject = request.Subject;
        var body = request.Body;
        if (request.Template is { } reference)
        {
            if (subject is not null || body is not null || reference.Id == Guid.Empty || reference.Version < 1)
            {
                return Failure<ApplicationMessage>("invalid_input");
            }

            var template = await MessageTemplates.FindRevisionAsync(database, organizationId, reference.Id, reference.Version, cancellationToken);
            if (template is null)
            {
                return Failure<ApplicationMessage>("not_found");
            }

            var organizationName = await database.Organizations.Where(row => row.Id == organizationId)
                .Select(row => row.Name).SingleAsync(cancellationToken);
            subject = Render(template.Subject, target.DisplayName, target.VacancyTitle, organizationName);
            body = Render(template.Body, target.DisplayName, target.VacancyTitle, organizationName);
        }

        if (!ValidText(subject, 250, singleLine: true) || !ValidText(body, 8000, singleLine: false))
        {
            return Failure<ApplicationMessage>("invalid_input");
        }

        if (request.SendEmail)
        {
            if (!email.IsAvailable)
            {
                return Failure<ApplicationMessage>("email_unavailable");
            }

            var address = await database.Users.Where(row => row.Id == userId && row.EmailConfirmed)
                .Select(row => row.Email).SingleOrDefaultAsync(cancellationToken);
            if (!ApplicationEmailSender.TryParse(address, out _))
            {
                return Failure<ApplicationMessage>("candidate_email_unavailable");
            }
        }

        var message = new StoredApplicationMessage
        {
            Id = Guid.NewGuid(),
            OrganizationId = organizationId,
            ApplicationId = applicationId,
            CandidateUserId = userId,
            SenderMembershipId = actor.MembershipId,
            Direction = ApplicationMessageDirection.ToCandidate,
            Subject = subject!.Trim(),
            Body = body!.Trim(),
            TemplateId = request.Template?.Id,
            TemplateVersion = request.Template?.Version,
            CreatedAt = clock.SubmissionTime()
        };
        if (request.SendEmail)
        {
            database.Add(new StoredMessageEmail(message.OrganizationId, message.Id, message.CreatedAt));
        }

        var result = await SaveAsync(message, actor, "application_message_sent", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<Result<ApplicationMessage>> ReplyAsync(SessionActor actor, Guid messageId, ReplyToMessageRequest request,
        CancellationToken cancellationToken)
    {
        var candidate = IsCandidate(actor);
        if (!candidate && !IsRecruiter(actor))
        {
            return Failure<ApplicationMessage>("forbidden");
        }

        if (!ValidText(request.Body, 8000, singleLine: false))
        {
            return Failure<ApplicationMessage>("invalid_input");
        }

        var visible = Visible(actor).Where(row => row.Id == messageId);
        var organizationId = await visible.Select(row => (Guid?)row.OrganizationId).SingleOrDefaultAsync(cancellationToken);
        if (organizationId is not Guid organization)
        {
            return Failure<ApplicationMessage>("not_found");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || (!candidate && !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken)))
        {
            return Failure<ApplicationMessage>("not_found");
        }

        var parent = await visible.SingleOrDefaultAsync(cancellationToken);
        if (parent is null)
        {
            return Failure<ApplicationMessage>("not_found");
        }

        var expected = candidate ? ApplicationMessageDirection.ToCandidate : ApplicationMessageDirection.ToRecruiter;
        if (parent.Direction != expected)
        {
            return Failure<ApplicationMessage>("invalid_message_direction");
        }

        if (!await database.ApplicationsForCandidate(parent.CandidateUserId).AnyAsync(row => row.Id == parent.ApplicationId
            && row.OrganizationId == organization, cancellationToken))
        {
            return Failure<ApplicationMessage>("not_found");
        }

        var message = new StoredApplicationMessage
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization,
            ApplicationId = parent.ApplicationId,
            CandidateUserId = parent.CandidateUserId,
            SenderMembershipId = actor.MembershipId,
            ReplyToId = parent.Id,
            Direction = candidate ? ApplicationMessageDirection.ToRecruiter : ApplicationMessageDirection.ToCandidate,
            Subject = parent.Subject,
            Body = request.Body.Trim(),
            CreatedAt = clock.SubmissionTime()
        };
        var result = await SaveAsync(message, actor, "application_message_replied", cancellationToken);
        await transaction.CommitAsync(cancellationToken);
        return result;
    }

    public async Task<Result<ApplicationMessageDelivery>> GetDeliveryAsync(SessionActor actor, Guid messageId, CancellationToken cancellationToken)
    {
        if (!IsCandidate(actor) && !IsRecruiter(actor))
        {
            return Failure<ApplicationMessageDelivery>("forbidden");
        }

        var message = await Visible(actor).SingleOrDefaultAsync(row => row.Id == messageId, cancellationToken);
        if (message is null)
        {
            return Failure<ApplicationMessageDelivery>("not_found");
        }

        var emailDelivery = IsRecruiter(actor)
            ? await database.Set<StoredMessageEmail>().Where(row => row.OrganizationId == message.OrganizationId && row.MessageId == message.Id)
                .Select(row => new MessageEmailDelivery(row.Status, row.SentAt)).SingleOrDefaultAsync(cancellationToken)
            : null;
        return new Result<ApplicationMessageDelivery>.Success(new(message.Id, "inApp", "delivered", message.CreatedAt) { Email = emailDelivery });
    }

    private IQueryable<StoredApplicationMessage> Visible(SessionActor actor)
    {
        var rows = database.Set<StoredApplicationMessage>().AsNoTracking();
        var owned = IsCandidate(actor);
        var applications = owned ? database.ApplicationsForCandidate(actor.UserId) : StaffApplications(actor);
        return rows.Where(message => (!owned || message.CandidateUserId == actor.UserId)
            && applications.Any(application => application.Id == message.ApplicationId && application.OrganizationId == message.OrganizationId));
    }

    private IQueryable<CandidateApplication> StaffApplications(SessionActor actor) =>
        database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor));

    private async Task<Result<ApplicationMessage>> SaveAsync(StoredApplicationMessage message, SessionActor actor, string eventCode,
        CancellationToken cancellationToken)
    {
        database.Add(message);
        await audit.RecordAsync(eventCode, true, cancellationToken, actor.UserId, actor.SessionId, message.OrganizationId);
        return new Result<ApplicationMessage>.Success(ToMessage(message));
    }

    private static async Task<Result<PagedResult<ApplicationMessage>>> ReadPageAsync(IQueryable<StoredApplicationMessage> rows,
        CommunicationQuery query, CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(query.Search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Subject, pattern, "\\") || EF.Functions.ILike(row.Body, pattern, "\\"));
        }

        var sorted = query.OldestFirst ? rows.OrderBy(row => row.CreatedAt) : rows.OrderByDescending(row => row.CreatedAt);
        var result = await DatabasePaging.ReadAsync(sorted.ThenBy(row => row.Id), query.Page, cancellationToken);
        return new Result<PagedResult<ApplicationMessage>>.Success(new(result.Items.Select(ToMessage).ToArray(),
            result.Page, result.PageSize, result.Total));
    }

    private static bool IsCandidate(SessionActor actor) => actor is { Role: UserRole.Candidate, OrganizationId: null, MembershipId: null };
    private static bool IsRecruiter(SessionActor actor) => actor is { Role: UserRole.Hr, OrganizationId: not null, MembershipId: not null };
    private static Result<T> Failure<T>(string code) => new Result<T>.Failure(code);
    private static ApplicationMessage ToMessage(StoredApplicationMessage row) =>
        new(row.Id, row.ApplicationId, row.ReplyToId, row.Direction, row.Subject, row.Body, row.CreatedAt);

    private static bool ValidText(string? value, int maxLength, bool singleLine) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= maxLength && value.All(character => singleLine
            ? !IsLineControl(character)
            : !char.IsControl(character) || character is '\r' or '\n' or '\t');

    private static string Render(string text, string candidateName, string vacancyTitle, string organizationName) =>
        PlaceholderPattern().Replace(text, match => SingleLine(match.ValueSpan switch
        {
            "{{candidateName}}" => candidateName,
            "{{vacancyTitle}}" => vacancyTitle,
            "{{organizationName}}" => organizationName,
            _ => throw new InvalidOperationException("Unknown message template placeholder.")
        }));

    private static string SingleLine(string text) => string.Concat(text.Select(character => IsLineControl(character) ? ' ' : character));
    private static bool IsLineControl(char character) => char.IsControl(character) || character is '\u2028' or '\u2029';

    [GeneratedRegex(@"\{\{(?:candidateName|vacancyTitle|organizationName)\}\}", RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();
}
