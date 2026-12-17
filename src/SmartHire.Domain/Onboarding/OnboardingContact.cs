namespace SmartHire.Domain.Onboarding;

public sealed record OnboardingContactDetails(string Name, string? Email, string? Phone);

public sealed record OnboardingContact(Guid Id, Guid OrganizationId, Guid OnboardingId, int Position, string Name, string? Email, string? Phone);
