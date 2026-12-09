using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.EntityFrameworkCore;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

internal sealed class AuthPersistence(SmartHireDbContext database, TimeProvider clock)
{
    public static string NewToken() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).TrimEnd('=')
        .Replace('+', '-').Replace('/', '_');

    public static string Hash(string rawToken) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(rawToken)));

    public async Task<SmartHireUser?> LockUserAsync(Guid id, CancellationToken cancellationToken)
    {
        var rows = await database.Users.FromSql($"""SELECT * FROM "AspNetUsers" WHERE "Id" = {id} FOR UPDATE""")
            .ToListAsync(cancellationToken);
        return rows.SingleOrDefault();
    }

    public void AddEvent(string code, bool succeeded, Guid? userId = null, Guid? sessionId = null, Guid? organizationId = null,
        Guid? resourceId = null)
    {
        database.SecurityEvents.Add(new StoredSecurityEvent
        {
            Id = Guid.NewGuid(),
            UserId = userId,
            SessionId = sessionId,
            OrganizationId = organizationId,
            ResourceId = resourceId,
            Code = code,
            Succeeded = succeeded,
            TraceId = Activity.Current?.TraceId.ToString(),
            OccurredAt = clock.GetUtcNow()
        });
    }

    public async Task RecordAsync(string code, bool succeeded, CancellationToken cancellationToken, Guid? userId = null,
        Guid? sessionId = null, Guid? organizationId = null)
    {
        AddEvent(code, succeeded, userId, sessionId, organizationId);
        await database.SaveChangesAsync(cancellationToken);
    }
}
