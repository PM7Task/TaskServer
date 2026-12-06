using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Identity;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Vacancies;
using SmartHire.Infrastructure.Persistence;

namespace SmartHire.Infrastructure.Vacancies;

internal static class VacancyAccess
{
    public static IQueryable<Vacancy> VacanciesVisibleTo(this SmartHireDbContext database, SessionActor actor)
    {
        var vacancies = database.Set<Vacancy>().Where(row => row.OrganizationId == actor.OrganizationId);
        vacancies = actor.Role == UserRole.Hr ? vacancies.Where(row => row.RecruiterMembershipId == actor.MembershipId)
            : vacancies.Where(row => row.HiringManagerMembershipId == actor.MembershipId);
        if (actor.DepartmentId.HasValue)
        {
            var departments = database.DepartmentsInScope(actor.OrganizationId!.Value, actor.DepartmentId);
            vacancies = vacancies.Where(row => departments.Any(department => department.Id == row.DepartmentId));
        }

        return vacancies;
    }

    public static Task<bool> VacancyMembershipStillActiveAsync(this SmartHireDbContext database, SessionActor actor, CancellationToken cancellationToken) => database.Memberships.AnyAsync(
        row => row.Id == actor.MembershipId && row.UserId == actor.UserId && row.OrganizationId == actor.OrganizationId
            && row.IsActive && row.Role == actor.Role && row.DepartmentId == actor.DepartmentId, cancellationToken);

    public static bool CanReadVacancies(this SessionActor actor) => actor.OrganizationId.HasValue && actor.MembershipId.HasValue
        && actor.Role is UserRole.Hr or UserRole.HiringManager;

    public static async Task<bool> AssignmentAppliesAsync(this SmartHireDbContext database, Guid organizationId, Guid? departmentId,
        Guid membershipId, UserRole role, CancellationToken cancellationToken)
    {
        var member = await database.Memberships.AsNoTracking().SingleOrDefaultAsync(row => row.Id == membershipId
            && row.OrganizationId == organizationId && row.Role == role && row.IsActive, cancellationToken);
        return member is not null && (member.DepartmentId is null || departmentId.HasValue
            && await database.DepartmentsInScope(organizationId, member.DepartmentId).AnyAsync(row => row.Id == departmentId, cancellationToken));
    }
}
