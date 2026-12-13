using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Communications;
using SmartHire.Application.Identity;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Identity;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Communications;

internal sealed class ApplicationComments(SmartHireDbContext database, AuthPersistence audit, TimeProvider clock)
    : IApplicationComments
{
    public async Task<Result<PagedResult<ApplicationComment>>> ListAsync(SessionActor actor, Guid applicationId, CommunicationQuery query,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<ApplicationComment>>.Failure("forbidden");
        }

        var scope = VisibleApplication(actor, applicationId);
        if (!await scope.AnyAsync(cancellationToken))
        {
            return new Result<PagedResult<ApplicationComment>>.Failure("not_found");
        }

        var rows = database.Set<StoredApplicationComment>().AsNoTracking()
            .Where(comment => scope.Any(row => row.Id == comment.ApplicationId && row.OrganizationId == comment.OrganizationId));
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(query.Search.Trim());
            rows = rows.Where(row => EF.Functions.ILike(row.Body, pattern, "\\"));
        }

        var ordered = query.OldestFirst ? rows.OrderBy(row => row.CreatedAt) : rows.OrderByDescending(row => row.CreatedAt);
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id).Include(row => row.Mentions), query.Page, cancellationToken);
        return new Result<PagedResult<ApplicationComment>>.Success(new(page.Items.Select(ToComment).ToArray(),
            page.Page, page.PageSize, page.Total));
    }

    public async Task<Result<ApplicationComment>> CreateAsync(SessionActor actor, Guid applicationId, CreateApplicationCommentRequest request,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<ApplicationComment>.Failure("forbidden");
        }

        if (string.IsNullOrWhiteSpace(request.Body) || request.Body.Length > 4000
            || request.Body.Any(character => char.IsControl(character) && character is not ('\n' or '\r' or '\t'))
            || request.MentionMembershipIds is { Length: > 10 })
        {
            return new Result<ApplicationComment>.Failure("invalid_input");
        }

        var organization = actor.OrganizationId!.Value;
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(organization, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return new Result<ApplicationComment>.Failure("forbidden");
        }

        var resource = await (from application in VisibleApplication(actor, applicationId)
                              join vacancy in database.Set<Vacancy>().AsNoTracking()
                                  on new { application.OrganizationId, Id = application.VacancyId } equals new { vacancy.OrganizationId, vacancy.Id }
                              select new
                              {
                                  vacancy.RecruiterMembershipId,
                                  vacancy.HiringManagerMembershipId,
                                  vacancy.DepartmentId,
                                  application.CanonicalStage
                              }).SingleOrDefaultAsync(cancellationToken);
        if (resource is null)
        {
            return new Result<ApplicationComment>.Failure("not_found");
        }

        var mentioned = request.MentionMembershipIds?.Distinct().ToArray() ?? [];
        var recipients = await database.Memberships.AsNoTracking()
            .Where(member => member.OrganizationId == organization && member.IsActive && mentioned.Contains(member.Id)
                && ((member.Id == resource.RecruiterMembershipId && member.Role == UserRole.Hr)
                    || (member.Id == resource.HiringManagerMembershipId && member.Role == UserRole.HiringManager)))
            .ToArrayAsync(cancellationToken);
        if (recipients.Length != mentioned.Length)
        {
            return new Result<ApplicationComment>.Failure("invalid_mention");
        }

        var comment = new StoredApplicationComment
        {
            Id = Guid.NewGuid(),
            OrganizationId = organization,
            ApplicationId = applicationId,
            AuthorMembershipId = actor.MembershipId!.Value,
            Body = request.Body.Trim(),
            CreatedAt = clock.SubmissionTime()
        };
        foreach (var recipient in recipients)
        {
            if (recipient.DepartmentId is Guid department && (resource.DepartmentId is null
                || !await database.DepartmentsInScope(organization, department).AnyAsync(row => row.Id == resource.DepartmentId, cancellationToken)))
            {
                return new Result<ApplicationComment>.Failure("invalid_mention");
            }

            comment.Mentions.Add(new StoredApplicationCommentMention(organization, comment.Id, recipient.Id));
            if (recipient.Id != actor.MembershipId)
            {
                database.Add(new StoredApplicationNotification(Guid.NewGuid(), organization, applicationId, recipient.UserId, recipient.Id,
                    ApplicationNotificationType.ApplicationCommentMentioned, resource.CanonicalStage, comment.CreatedAt));
            }
        }

        database.Add(comment);
        await audit.RecordAsync("application_comment_created", true, cancellationToken, actor.UserId, actor.SessionId, organization);
        await transaction.CommitAsync(cancellationToken);
        return new Result<ApplicationComment>.Success(ToComment(comment));
    }

    private IQueryable<CandidateApplication> VisibleApplication(SessionActor actor, Guid id) =>
        database.ApplicationsForVacancies(database.VacanciesVisibleTo(actor)).Where(row => row.Id == id);

    private static ApplicationComment ToComment(StoredApplicationComment row) =>
        new(row.Id, row.ApplicationId, row.AuthorMembershipId, row.Body,
            row.Mentions.Select(mention => mention.MembershipId).Order().ToArray(), row.CreatedAt);
}

internal sealed class StoredApplicationComment
{
    public Guid Id { get; init; }
    public Guid OrganizationId { get; init; }
    public Guid ApplicationId { get; init; }
    public Guid AuthorMembershipId { get; init; }
    public required string Body { get; init; }
    public DateTimeOffset CreatedAt { get; init; }
    public List<StoredApplicationCommentMention> Mentions { get; } = [];
}

internal sealed record StoredApplicationCommentMention(Guid OrganizationId, Guid CommentId, Guid MembershipId);
