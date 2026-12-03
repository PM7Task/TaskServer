using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Hosting;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Identity;

public sealed class DemoDataSeeder(
    SmartHireDbContext database,
    UserManager<SmartHireUser> users,
    IHostEnvironment environment,
    TimeProvider clock)
{
    private static readonly Guid FirstOrganizationId = Guid.Parse("c5f31900-9c59-48bf-9fb3-404eaa40d001");
    private static readonly Guid SecondOrganizationId = Guid.Parse("c5f31900-9c59-48bf-9fb3-404eaa40d002");

    private static readonly DemoAccount[] Accounts =
    [
        new("c5f31900-9c59-48bf-9fb3-404eaa40d101", "candidate", "Demo Candidate", UserRole.Candidate, null),
        new("c5f31900-9c59-48bf-9fb3-404eaa40d102", "hr", "Demo HR", UserRole.Hr, FirstOrganizationId),
        new("c5f31900-9c59-48bf-9fb3-404eaa40d103", "manager", "Demo Hiring Manager", UserRole.HiringManager, FirstOrganizationId),
        new("c5f31900-9c59-48bf-9fb3-404eaa40d104", "interviewer", "Demo Interviewer", UserRole.Interviewer, FirstOrganizationId),
        new("c5f31900-9c59-48bf-9fb3-404eaa40d105", "admin", "Demo Admin", UserRole.Admin, FirstOrganizationId),
        new("c5f31900-9c59-48bf-9fb3-404eaa40d106", "second-hr", "Demo Second Organization HR", UserRole.Hr, SecondOrganizationId),
    ];

    public static void EnsureAllowed(IHostEnvironment environment)
    {
        if (!environment.IsDevelopment() && !environment.IsEnvironment("Testing"))
        {
            throw new InvalidOperationException("Demo data can only be created in Development or Testing.");
        }
    }

    public async Task SeedAsync(string? password, CancellationToken cancellationToken)
    {
        EnsureAllowed(environment);
        if (string.IsNullOrWhiteSpace(password))
        {
            throw new InvalidOperationException("Set DemoSeed:Password before creating demo users.");
        }

        var now = clock.GetUtcNow();
        await using var transaction = await database.Database.BeginTransactionAsync(cancellationToken);
        // Serialize concurrent seed invocations for the same database.
        await database.Database.ExecuteSqlRawAsync("SELECT pg_advisory_xact_lock(72410915004)", cancellationToken);
        await EnsureOrganizationAsync(FirstOrganizationId, "Demo North", now, cancellationToken);
        await EnsureOrganizationAsync(SecondOrganizationId, "Demo South", now, cancellationToken);
        await database.SaveChangesAsync(cancellationToken);

        foreach (var account in Accounts)
        {
            cancellationToken.ThrowIfCancellationRequested();
            await EnsureAccountAsync(account, password, now);
            if (account.OrganizationId is Guid organizationId)
            {
                await EnsureMembershipAsync(organizationId, account, cancellationToken);
            }
        }

        await database.SaveChangesAsync(cancellationToken);
        await transaction.CommitAsync(cancellationToken);
    }

    private async Task EnsureOrganizationAsync(Guid id, string name, DateTimeOffset now, CancellationToken cancellationToken)
    {
        if (!await database.Organizations.AnyAsync(organization => organization.Id == id, cancellationToken))
        {
            database.Organizations.Add(new Organization(id, name, now));
        }
    }

    private async Task EnsureAccountAsync(DemoAccount account, string password, DateTimeOffset now)
    {
        var email = $"{account.Name}@example.invalid";
        var isCandidate = account.Role == UserRole.Candidate;
        var existing = await users.FindByIdAsync(account.Id.ToString());
        if (existing is not null)
        {
            if (!string.Equals(existing.Email, email, StringComparison.OrdinalIgnoreCase) || existing.IsCandidate != isCandidate)
            {
                throw new InvalidOperationException("A demo user identifier is assigned to a different account.");
            }

            return;
        }

        var user = new SmartHireUser
        {
            Id = account.Id,
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            DisplayName = account.DisplayName,
            CreatedAt = now,
            IsCandidate = isCandidate,
            LockoutEnabled = true,
        };
        var result = await users.CreateAsync(user, password);
        if (!result.Succeeded)
        {
            var errorCodes = string.Join(", ", result.Errors.Select(error => error.Code));
            throw new InvalidOperationException($"Demo account could not be created ({errorCodes}).");
        }
    }

    private async Task EnsureMembershipAsync(Guid organizationId, DemoAccount account, CancellationToken cancellationToken)
    {
        if (!await database.Memberships.AnyAsync(membership =>
            membership.OrganizationId == organizationId && membership.UserId == account.Id && membership.Role == account.Role,
            cancellationToken))
        {
            database.Memberships.Add(new Membership(Guid.NewGuid(), organizationId, account.Id, account.Role));
        }
    }

    private sealed record DemoAccount(string Identifier, string Name, string DisplayName, UserRole Role, Guid? OrganizationId)
    {
        public Guid Id { get; } = Guid.Parse(Identifier);
    }
}
