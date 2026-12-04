using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Common;

namespace SmartHire.Infrastructure.Persistence;

internal static class DatabasePaging
{
    public static async Task<PagedResult<T>> ReadAsync<T>(IQueryable<T> query, PageRequest page, CancellationToken cancellationToken)
    {
        var total = await query.LongCountAsync(cancellationToken);
        var offset = ((long)page.Page - 1) * page.PageSize;
        var rows = offset < total && offset <= int.MaxValue
            ? await query.Skip((int)offset).Take(page.PageSize).ToArrayAsync(cancellationToken)
            : [];
        return new PagedResult<T>(rows, page.Page, page.PageSize, total);
    }
}
