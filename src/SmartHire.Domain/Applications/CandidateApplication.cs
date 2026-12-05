namespace SmartHire.Domain.Applications;

public sealed class CandidateApplication
{
    public const string TransferredReason = "application_transferred";
    public static readonly Guid InitialStageId = new("525920a9-557a-40b9-a027-30a5718c936b");
    private static readonly Guid WithdrawnStageId = new("398c6ee7-cd70-4cbb-9a9c-a7fd88221066");

    private CandidateApplication() { }

    public CandidateApplication(Guid id, Guid vacancyId, Guid organizationId, Guid candidateId, string vacancyTitle,
        Guid? publicationId, DateTimeOffset now, PipelineEntry? entry = null)
    {
        Id = id;
        VacancyId = vacancyId;
        OrganizationId = organizationId;
        CandidateId = candidateId;
        VacancyTitle = vacancyTitle;
        PublicationId = publicationId;
        CreatedAt = UpdatedAt = now;
        PipelineTemplateId = entry?.TemplateId;
        PipelineTemplateVersion = entry?.TemplateVersion;
        PipelineEntryStageId = entry?.StageId;
        StageId = SubmissionStageId;
        CanonicalStage = ApplicationStage.New;
        Version = 1;
    }

    public Guid Id { get; private set; }
    public Guid VacancyId { get; private set; }
    public Guid OrganizationId { get; private set; }
    public Guid CandidateId { get; private set; }
    public string VacancyTitle { get; private set; } = "";
    public Guid? PublicationId { get; private set; }
    public Guid? PipelineTemplateId { get; private set; }
    public int? PipelineTemplateVersion { get; private set; }
    public Guid? PipelineEntryStageId { get; private set; }
    public Guid SubmissionStageId => PipelineEntryStageId ?? InitialStageId;
    public Guid StageId { get; private set; }
    public ApplicationStage CanonicalStage { get; private set; }
    public string? StatusReason { get; private set; }
    public int Version { get; private set; }
    public DateTimeOffset CreatedAt { get; private set; }
    public DateTimeOffset UpdatedAt { get; private set; }

    public bool CanWithdraw => StatusReason != TransferredReason
        && CanonicalStage is not (ApplicationStage.Hired or ApplicationStage.Rejected or ApplicationStage.Withdrawn);

    public CandidateApplication TransferTo(Guid vacancyId, string vacancyTitle, DateTimeOffset now, PipelineEntry? entry = null)
    {
        if (!CanWithdraw || vacancyId == VacancyId)
        {
            throw new InvalidOperationException("The application cannot be transferred to this vacancy.");
        }

        Version = checked(Version + 1);
        StatusReason = TransferredReason;
        UpdatedAt = now >= UpdatedAt ? now : UpdatedAt;
        return new CandidateApplication(Guid.NewGuid(), vacancyId, OrganizationId, CandidateId, vacancyTitle, null, UpdatedAt, entry)
        {
            StatusReason = "application_received_by_transfer"
        };
    }

    public void ReassignCandidate(Guid candidateId, DateTimeOffset now)
    {
        ArgumentOutOfRangeException.ThrowIfEqual(candidateId, Guid.Empty);
        CandidateId = candidateId;
        Version = checked(Version + 1);
        UpdatedAt = now >= UpdatedAt ? now : UpdatedAt;
    }

    public void Withdraw(DateTimeOffset now)
    {
        if (!CanWithdraw)
        {
            throw new InvalidOperationException("The application cannot be withdrawn in its current stage.");
        }

        Version = checked(Version + 1);
        StageId = WithdrawnStageId;
        CanonicalStage = ApplicationStage.Withdrawn;
        StatusReason = "candidate_withdrew";
        UpdatedAt = now >= UpdatedAt ? now : UpdatedAt;
    }
}
