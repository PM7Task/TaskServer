using SmartHire.Domain.Vacancies;
using Xunit;

namespace SmartHire.UnitTests;

public sealed class VacancyLifecycleTests
{
    [Fact]
    public void RejectionReturnsVacancyToDraftWithReason()
    {
        var now = DateTimeOffset.UnixEpoch;
        var vacancy = CreateVacancy(now);
        vacancy.Submit(now.AddHours(1));

        Assert.Throws<ArgumentException>(() => vacancy.RejectApproval(" ", now.AddHours(2)));
        Assert.Equal(2, vacancy.Version);
        vacancy.RejectApproval(" Clarify the requirements. ", now.AddHours(2));
        Assert.Equal(VacancyStatus.Draft, vacancy.Status);
        Assert.Equal("Clarify the requirements.", vacancy.ApprovalRejectionReason);
        Assert.Equal(3, vacancy.Version);
        Assert.Throws<InvalidOperationException>(() => vacancy.Approve(now.AddHours(3)));

        vacancy.Submit(now.AddHours(3));
        Assert.Null(vacancy.ApprovalRejectionReason);
    }

    [Fact]
    public void PausedVacancyResumesButClosedVacancyNeedsNewApproval()
    {
        var now = DateTimeOffset.UnixEpoch;
        var vacancy = CreateVacancy(now);
        vacancy.Submit(now.AddHours(1));
        vacancy.Approve(now.AddHours(2));
        vacancy.Publish(now.AddHours(3));
        vacancy.Pause(now.AddHours(4));
        vacancy.Reopen(now.AddHours(5));
        Assert.Equal(VacancyStatus.Published, vacancy.Status);
        Assert.Equal(now.AddHours(3), vacancy.PublishedAt);

        vacancy.Close(now.AddHours(6));
        Assert.Equal(now.AddHours(6), vacancy.ClosedAt);
        vacancy.Reopen(now.AddHours(7));
        Assert.Equal(VacancyStatus.PendingApproval, vacancy.Status);
        Assert.Null(vacancy.PublishedAt);
        Assert.Null(vacancy.ApprovedAt);
        Assert.Throws<InvalidOperationException>(() => vacancy.Publish(now.AddHours(8)));

        vacancy.Approve(now.AddHours(8));
        vacancy.Publish(now.AddHours(9));
        vacancy.Pause(now.AddHours(10));
        vacancy.Close(now.AddHours(11));
        vacancy.Archive(now.AddHours(12));
        Assert.Equal(VacancyStatus.Archived, vacancy.Status);
        Assert.Throws<InvalidOperationException>(() => vacancy.Reopen(now.AddHours(13)));
        Assert.Equal(13, vacancy.Version);
    }

    private static Vacancy CreateVacancy(DateTimeOffset now) =>
        new(Guid.NewGuid(), Guid.NewGuid(), "Operator", "Almaty", EmploymentType.FullTime, now);
}
