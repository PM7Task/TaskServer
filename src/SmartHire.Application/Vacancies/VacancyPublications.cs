using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using SmartHire.Application.Common;
using SmartHire.Application.Identity;

namespace SmartHire.Application.Vacancies;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record PublicationCost([Range(0, long.MaxValue)] long? AmountMinor, [RegularExpression("^[A-Z]{3}$")] string? Currency)
    : IValidatableObject
{
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (AmountMinor.HasValue != (Currency is not null) || Currency is { Length: not 3 })
        {
            yield return new ValidationResult("Provide both amountMinor and currency, or set both to null.",
                [nameof(AmountMinor), nameof(Currency)]);
        }
    }
}

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record CreateVacancyPublicationRequest([Required, StringLength(64), RegularExpression("^[a-z0-9]+(?:-[a-z0-9]+)*$")] string Source,
    [Required, StringLength(2048)] string Url, PublicationCost? Cost = null);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record ReviseVacancyPublicationRequest([Range(1, int.MaxValue)] int Version,
    [StringLength(2048)] string? Url = null, PublicationCost? Cost = null, bool End = false);

public sealed record VacancyPublicationSummary(Guid Id, Guid VacancyId, string Source, string Url, PublicationCost? Cost,
    DateTimeOffset PublishedAt, DateTimeOffset? EndedAt, DateTimeOffset UpdatedAt, int Version);

public interface IVacancyPublications
{
    Task<Result<PagedResult<VacancyPublicationSummary>>> ListAsync(SessionActor actor, Guid vacancyId, PageRequest page,
        CancellationToken cancellationToken);
    Task<Result<VacancyPublicationSummary>> CreateAsync(SessionActor actor, Guid vacancyId, CreateVacancyPublicationRequest request,
        CancellationToken cancellationToken);
    Task<Result<VacancyPublicationSummary>> ReviseAsync(SessionActor actor, Guid vacancyId, Guid id, ReviseVacancyPublicationRequest request,
        CancellationToken cancellationToken);
}
