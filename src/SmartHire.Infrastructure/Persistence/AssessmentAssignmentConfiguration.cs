using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Assessments;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class AssessmentAssignmentConfiguration : IEntityTypeConfiguration<AssessmentAssignment>
{
    internal const string OpenAssignmentIndex = "ux_assessment_open_assignment";

    public void Configure(EntityTypeBuilder<AssessmentAssignment> builder)
    {
        builder.ToTable("assessment_assignments", table =>
        {
            table.HasCheckConstraint("ck_assessment_assignment_deadline", "assigned_at < due_at");
            table.HasCheckConstraint("ck_assessment_assignment_version", "version >= 1");
            table.HasCheckConstraint("ck_assessment_assignment_status", "status IN ('Assigned', 'Submitted', 'Reviewed', 'Expired', 'Cancelled')");
            table.HasCheckConstraint("ck_assessment_assignment_submission", """
                (status IN ('Submitted', 'Reviewed') AND submitted_at IS NOT NULL AND assigned_at <= submitted_at AND submitted_at < due_at)
                OR (status NOT IN ('Submitted', 'Reviewed') AND submitted_at IS NULL)
                """);
            table.HasCheckConstraint("ck_assessment_assignment_cancellation", """
                (status = 'Cancelled' AND cancelled_at IS NOT NULL AND assigned_at <= cancelled_at AND cancelled_at < due_at
                    AND cancellation_reason IS NOT NULL AND btrim(cancellation_reason) <> '')
                OR (status <> 'Cancelled' AND cancelled_at IS NULL AND cancellation_reason IS NULL)
                """);
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.ApplicationId).HasColumnName("application_id");
        builder.Property(row => row.TemplateId).HasColumnName("template_id");
        builder.Property(row => row.TemplateVersion).HasColumnName("template_version");
        builder.Property(row => row.AssignedByMembershipId).HasColumnName("assigned_by_membership_id");
        builder.Property(row => row.AssignedAt).HasColumnName("assigned_at");
        builder.Property(row => row.DueAt).HasColumnName("due_at");
        builder.Property(row => row.Status).HasColumnName("status").HasConversion<string>().HasMaxLength(16);
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(row => row.SubmittedAt).HasColumnName("submitted_at");
        builder.Property(row => row.CancelledAt).HasColumnName("cancelled_at");
        builder.Property(row => row.CancellationReason).HasColumnName("cancellation_reason").HasMaxLength(1000);
        builder.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredAssessmentTemplateVersion>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, Version = row.TemplateVersion })
            .OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AssignedByMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.ApplicationId, row.TemplateId }).IsUnique()
            .HasDatabaseName(OpenAssignmentIndex).HasFilter("status IN ('Assigned', 'Submitted')");
        builder.HasIndex(row => new { row.OrganizationId, row.DueAt, row.Id });
        builder.HasIndex(row => new { row.OrganizationId, row.ApplicationId, row.TemplateId, row.TemplateVersion, row.AssignedAt, row.Id })
            .IsDescending(false, false, false, false, true, true).HasDatabaseName("ix_assessment_assignments_comparison");
    }
}
