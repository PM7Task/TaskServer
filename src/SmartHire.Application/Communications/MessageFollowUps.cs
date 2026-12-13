using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;

namespace SmartHire.Application.Communications;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
public sealed record SaveMessageFollowUpRequest(DateTimeOffset? DueAt, [Range(1, int.MaxValue)] int? Version = null, bool Complete = false);

public sealed record MessageFollowUp(Guid MessageId, Guid ApplicationId, int Version, DateTimeOffset DueAt, DateTimeOffset UpdatedAt,
    DateTimeOffset? CompletedAt);
