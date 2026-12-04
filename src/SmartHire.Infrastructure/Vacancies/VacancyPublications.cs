using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Application.Vacancies;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Vacancies;

internal sealed class VacancyPublications(SmartHireDbContext database, TimeProvider clock) : IVacancyPublications
{
    public async Task<Result<PagedResult<VacancyPublicationSummary>>> ListAsync(SessionActor actor, Guid vacancyId, PageRequest page,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return new Result<PagedResult<VacancyPublicationSummary>>.Failure("forbidden");
        }

        var visible = database.VacanciesVisibleTo(actor).Where(row => row.Id == vacancyId);
        if (!await visible.AnyAsync(cancellationToken))
        {
            return new Result<PagedResult<VacancyPublicationSummary>>.Failure("not_found");
        }

        var list = Records(actor.OrganizationId!.Value, vacancyId).AsNoTracking()
            .Where(row => visible.Any(vacancy => vacancy.Id == row.VacancyId))
            .OrderByDescending(row => row.PublishedAt).ThenBy(row => row.Id)
            .Select(row => new VacancyPublicationSummary(row.Id, row.VacancyId, row.Source.Code, row.Url,
                row.CostMinor.HasValue ? new PublicationCost(row.CostMinor, row.Currency) : null, row.PublishedAt, row.EndedAt,
                row.UpdatedAt, row.Version));
        return new Result<PagedResult<VacancyPublicationSummary>>.Success(await DatabasePaging.ReadAsync(list, page, cancellationToken));
    }

    public Task<Result<VacancyPublicationSummary>> CreateAsync(SessionActor actor, Guid vacancyId,
        CreateVacancyPublicationRequest request, CancellationToken cancellationToken) => WriteAsync(actor, vacancyId, async vacancy =>
    {
        if (vacancy.Status != VacancyStatus.Published)
        {
            return Failure("invalid_transition");
        }

        if (!IsWebLink(request.Url))
        {
            return Failure("invalid_url");
        }

        var source = await database.Set<VacancySource>().SingleOrDefaultAsync(row => row.OrganizationId == vacancy.OrganizationId
            && row.Code == request.Source, cancellationToken);
        if (source is null)
        {
            source = new VacancySource(Guid.NewGuid(), vacancy.OrganizationId, request.Source);
            database.Add(source);
        }
        else if (await Records(vacancy.OrganizationId, vacancy.Id).AnyAsync(row => row.SourceId == source.Id && row.EndedAt == null,
            cancellationToken))
        {
            return Failure("publication_exists");
        }

        var publication = new VacancyPublication(Guid.NewGuid(), vacancy.OrganizationId, vacancy.Id, source, request.Url,
            request.Cost?.AmountMinor, request.Cost?.Currency, actor.MembershipId!.Value, clock.GetUtcNow());
        database.Add(publication);
        return Success(publication);
    }, cancellationToken);

    public Task<Result<VacancyPublicationSummary>> ReviseAsync(SessionActor actor, Guid vacancyId, Guid id,
        ReviseVacancyPublicationRequest request, CancellationToken cancellationToken) => WriteAsync(actor, vacancyId, async vacancy =>
    {
        var row = await Records(vacancy.OrganizationId, vacancy.Id).Include(publication => publication.Source)
            .SingleOrDefaultAsync(publication => publication.Id == id, cancellationToken);
        if (row is null)
        {
            return Failure("not_found");
        }

        if (row.Version != request.Version)
        {
            return Failure("version_conflict");
        }

        if (row.EndedAt.HasValue)
        {
            return Failure("invalid_transition");
        }

        if (request.Url is null && request.Cost is null && !request.End)
        {
            return Failure("invalid_input");
        }

        if (request.Url is not null && !IsWebLink(request.Url))
        {
            return Failure("invalid_url");
        }

        var now = clock.GetUtcNow();
        row.Revise(request.Url, request.Cost is not null, request.Cost?.AmountMinor, request.Cost?.Currency,
            request.End, actor.MembershipId!.Value, now >= row.UpdatedAt ? now : row.UpdatedAt);
        return Success(row);
    }, cancellationToken);

    private async Task<Result<VacancyPublicationSummary>> WriteAsync(SessionActor actor, Guid vacancyId,
        Func<Vacancy, Task<Result<VacancyPublicationSummary>>> apply, CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure("forbidden");
        }

        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        if (await database.LockOrganizationAsync(actor.OrganizationId!.Value, cancellationToken) is null
            || !await database.VacancyMembershipStillActiveAsync(actor, cancellationToken))
        {
            return Failure("forbidden");
        }

        var vacancy = await database.VacanciesVisibleTo(actor).AsNoTracking().SingleOrDefaultAsync(row => row.Id == vacancyId, cancellationToken);
        if (vacancy is null)
        {
            return Failure("not_found");
        }

        if (actor.Role != UserRole.Hr)
        {
            return Failure("forbidden");
        }

        if (vacancy.Status == VacancyStatus.Archived)
        {
            return Failure("invalid_transition");
        }

        var result = await apply(vacancy);
        if (result is Result<VacancyPublicationSummary>.Success)
        {
            try
            {
                await database.SaveChangesAsync(cancellationToken);
                await transaction.CommitAsync(cancellationToken);
            }
            catch (DbUpdateConcurrencyException)
            {
                return Failure("version_conflict");
            }
        }

        return result;
    }

    private IQueryable<VacancyPublication> Records(Guid organizationId, Guid vacancyId) => database.Set<VacancyPublication>()
        .Where(row => row.OrganizationId == organizationId && row.VacancyId == vacancyId);

    private static bool IsWebLink(string value) => !value.Any(char.IsControl)
        && Uri.TryCreate(value, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
        && uri.Host.Length > 0 && uri.UserInfo.Length == 0;

    private static Result<VacancyPublicationSummary> Failure(string code) => new Result<VacancyPublicationSummary>.Failure(code);

    private static Result<VacancyPublicationSummary> Success(VacancyPublication row) => new Result<VacancyPublicationSummary>.Success(new(
        row.Id, row.VacancyId, row.Source.Code, row.Url, row.CostMinor.HasValue ? new PublicationCost(row.CostMinor, row.Currency) : null,
        row.PublishedAt, row.EndedAt, row.UpdatedAt, row.Version));
}
