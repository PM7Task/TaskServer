using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Onboarding;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class OnboardingChecklistConfiguration : IEntityTypeConfiguration<OnboardingTask>
{
    public void Configure(EntityTypeBuilder<OnboardingTask> builder)
    {
        builder.ToTable("onboarding_tasks", table =>
        {
            table.HasCheckConstraint("ck_onboarding_tasks_version", "version >= 1");
            table.HasCheckConstraint("ck_onboarding_tasks_title", "btrim(title) <> ''");
            table.HasCheckConstraint("ck_onboarding_tasks_completion", "completed_at IS NULL OR completed_at >= created_at");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.OnboardingId).HasColumnName("onboarding_id");
        builder.Property(row => row.AssigneeMembershipId).HasColumnName("assignee_membership_id");
        builder.Property(row => row.Title).HasColumnName("title").HasMaxLength(250);
        builder.Property(row => row.Required).HasColumnName("required");
        builder.Property(row => row.DueDate).HasColumnName("due_date");
        builder.Property(row => row.CreatedAt).HasColumnName("created_at");
        builder.Property(row => row.CompletedAt).HasColumnName("completed_at");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.HasOne<Onboarding>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.OnboardingId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AssigneeMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.OnboardingId, row.CreatedAt });
    }
}
