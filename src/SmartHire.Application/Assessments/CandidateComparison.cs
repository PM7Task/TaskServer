using SmartHire.Application.Common;
using SmartHire.Application.Identity;
using SmartHire.Domain.Assessments;

namespace SmartHire.Application.Assessments;

public sealed record CandidateComparisonQuery(Guid TemplateId, int TemplateVersion, PageRequest Page, string? Search, bool Descending);
public sealed record CandidateComparisonCriterionScore(Guid CriterionId, int? Score);
public sealed record CandidateComparisonRow(Guid ApplicationId, Guid CandidateId, string DisplayName, Guid? AssessmentId,
    AssessmentStatus? AssessmentStatus, CandidateComparisonCriterionScore[] Scores);
public sealed record CandidateComparisonPage(Guid VacancyId, Guid TemplateId, int TemplateVersion, string Title, AssessmentCriterion[] Criteria,
    CandidateComparisonRow[] Items, int Page, int PageSize, long Total);

public interface ICandidateComparison
{
    Task<Result<CandidateComparisonPage>> ReadAsync(SessionActor actor, Guid vacancyId, CandidateComparisonQuery query,
        CancellationToken cancellationToken);
}
