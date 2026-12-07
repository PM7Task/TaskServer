namespace SmartHire.Domain.Assessments;

public enum AssessmentType { Questionnaire, Test, Case, PracticalTask }

public enum AssessmentQuestionType { FreeText, SingleChoice, MultipleChoice }

public sealed class AssessmentTemplate(Guid id, Guid organizationId, DateTimeOffset updatedAt)
{
    public Guid Id { get; private set; } = id;
    public Guid OrganizationId { get; private set; } = organizationId;
    public int Version { get; private set; } = 1;
    public DateTimeOffset UpdatedAt { get; private set; } = updatedAt;
    public DateTimeOffset? ArchivedAt { get; private set; }

    public void Revise(DateTimeOffset now)
    {
        EnsureActive();
        Version = checked(Version + 1);
        UpdatedAt = now;
    }

    public void Archive(DateTimeOffset now)
    {
        EnsureActive();
        ArchivedAt = now;
        UpdatedAt = now;
    }

    private void EnsureActive()
    {
        if (ArchivedAt.HasValue)
        {
            throw new InvalidOperationException("The assessment template is archived.");
        }
    }
}
