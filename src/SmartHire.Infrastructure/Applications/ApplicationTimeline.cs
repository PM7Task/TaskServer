using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Applications;
using SmartHire.Application.Common;
using SmartHire.Domain.Applications;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Applications;

internal static class ApplicationTimeline
{
    public static async Task<Result<PagedResult<CandidateApplicationEvent>>> ReadApplicationTimelineAsync(this SmartHireDbContext database,
        IQueryable<CandidateApplication> visible, Guid id, PageRequest page, CancellationToken cancellationToken)
    {
        var applications = visible.Where(row => row.Id == id);
        if (!await applications.AnyAsync(cancellationToken))
        {
            return new Result<PagedResult<CandidateApplicationEvent>>.Failure("not_found");
        }

        var rows = database.Set<StoredApplicationEvent>().AsNoTracking().Where(row => row.ApplicationId == id
            && applications.Any(application => application.Id == row.ApplicationId)).OrderBy(row => row.Version)
            .Select(row => new CandidateApplicationEvent(row.Version, row.StageId, row.CanonicalStage, row.StatusReason, row.OccurredAt));
        return new Result<PagedResult<CandidateApplicationEvent>>.Success(await DatabasePaging.ReadAsync(rows, page, cancellationToken));
    }
}
