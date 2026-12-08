using Microsoft.EntityFrameworkCore;
using SmartHire.Application.Assessments;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Applications;
using SmartHire.Infrastructure.Persistence;
using SmartHire.Infrastructure.Vacancies;

namespace SmartHire.Infrastructure.Assessments;

internal sealed class CandidateComparison(SmartHireDbContext database, TimeProvider clock) : ICandidateComparison
{
    public async Task<Result<CandidateComparisonPage>> ReadAsync(SessionActor actor, Guid vacancyId, CandidateComparisonQuery query,
        CancellationToken cancellationToken)
    {
        if (!actor.CanReadVacancies())
        {
            return Failure("forbidden");
        }

        if (query.TemplateId == Guid.Empty)
        {
            return Failure("invalid_input");
        }

        var vacancies = database.VacanciesVisibleTo(actor).Where(row => row.Id == vacancyId);
        var organization = actor.OrganizationId!.Value;
        var applications = database.ApplicationsForVacancies(vacancies);
        var assignments = database.Set<AssessmentAssignment>().AsNoTracking().Where(row => row.OrganizationId == organization
            && row.TemplateId == query.TemplateId && row.TemplateVersion == query.TemplateVersion);
        var template = await database.Set<StoredAssessmentTemplateVersion>().AsNoTracking()
            .SingleOrDefaultAsync(row => row.OrganizationId == organization && row.TemplateId == query.TemplateId
                && row.Version == query.TemplateVersion && assignments.Any(assignment =>
                    applications.Any(application => application.Id == assignment.ApplicationId && application.OrganizationId == assignment.OrganizationId)),
                cancellationToken);
        if (template is null)
        {
            return Failure("not_found");
        }

        var candidates = from application in applications.ActiveApplications()
                         join candidate in database.Set<RecruitingCandidate>().AsNoTracking()
                             on new { application.OrganizationId, application.CandidateId }
                             equals new { candidate.OrganizationId, CandidateId = candidate.Id }
                         select new { application.Id, application.CandidateId, candidate.DisplayName };
        if (!string.IsNullOrWhiteSpace(query.Search))
        {
            var pattern = PublicVacancyCatalog.ContainsPattern(query.Search.Trim());
            candidates = candidates.Where(row => EF.Functions.ILike(row.DisplayName, pattern, "\\"));
        }

        var ordered = query.Descending ? candidates.OrderByDescending(row => row.DisplayName) : candidates.OrderBy(row => row.DisplayName);
        var page = await DatabasePaging.ReadAsync(ordered.ThenBy(row => row.Id).Select(row => new
        {
            row.Id,
            row.CandidateId,
            row.DisplayName,
            AssessmentId = assignments.Where(assignment => assignment.ApplicationId == row.Id)
                .OrderByDescending(assignment => assignment.AssignedAt).ThenByDescending(assignment => assignment.Id)
                .Select(assignment => (Guid?)assignment.Id).FirstOrDefault()
        }), query.Page, cancellationToken);

        var selected = page.Items.Where(row => row.AssessmentId.HasValue).Select(row => row.AssessmentId!.Value).ToArray();
        var assessments = selected.Length == 0 ? [] : await assignments.Where(row => selected.Contains(row.Id)).ToArrayAsync(cancellationToken);
        var byId = assessments.ToDictionary(row => row.Id);
        var reviewed = assessments.Where(row => row.Status == AssessmentStatus.Reviewed).Select(row => row.Id).ToArray();
        var grades = reviewed.Length == 0 ? [] : await database.Set<StoredAssessmentScore>().AsNoTracking()
            .Where(row => row.OrganizationId == organization && reviewed.Contains(row.AssignmentId)).ToArrayAsync(cancellationToken);
        var scores = grades.ToDictionary(row => (row.AssignmentId, row.CriterionId), row => row.Score);
        var criteria = AssessmentTemplates.ReadContent(template).Criteria;
        var now = clock.SubmissionTime();
        var items = page.Items.Select(row =>
        {
            var assessment = row.AssessmentId.HasValue ? byId[row.AssessmentId.Value] : null;
            var criterionScores = criteria.Select(criterion => new CandidateComparisonCriterionScore(criterion.Id,
                assessment is not null && scores.TryGetValue((assessment.Id, criterion.Id), out var score) ? score : null)).ToArray();
            return new CandidateComparisonRow(row.Id, row.CandidateId, row.DisplayName, assessment?.Id, assessment?.StatusAt(now), criterionScores);
        }).ToArray();

        return new Result<CandidateComparisonPage>.Success(new(vacancyId, template.TemplateId, template.Version, template.Name, criteria,
            items, page.Page, page.PageSize, page.Total));
    }

    private static Result<CandidateComparisonPage> Failure(string code) => new Result<CandidateComparisonPage>.Failure(code);
}
