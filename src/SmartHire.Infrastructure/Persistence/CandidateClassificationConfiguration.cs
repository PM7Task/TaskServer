using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Candidates;

namespace SmartHire.Infrastructure.Persistence;

internal static class CandidateClassificationConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var tags = model.Entity<CandidateTag>();
        tags.ToTable("candidate_tags");
        tags.HasKey(row => row.Id);
        tags.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        tags.Property(row => row.OrganizationId).HasColumnName("organization_id");
        tags.Property(row => row.CandidateId).HasColumnName("candidate_id");
        tags.Property(row => row.Name).HasColumnName("name").HasMaxLength(64);
        tags.Property(row => row.NormalizedName).HasColumnName("normalized_name").HasMaxLength(64);
        tags.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.CandidateId }).OnDelete(DeleteBehavior.Restrict);
        tags.HasIndex(row => new { row.OrganizationId, row.CandidateId, row.NormalizedName }).IsUnique();

        var reserve = model.Entity<CandidateReserveEntry>();
        reserve.ToTable("reserve_entries", table => table.HasCheckConstraint("ck_reserve_entries_dates", "exited_at IS NULL OR exited_at >= entered_at"));
        reserve.HasKey(row => row.Id);
        reserve.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        reserve.Property(row => row.OrganizationId).HasColumnName("organization_id");
        reserve.Property(row => row.CandidateId).HasColumnName("candidate_id");
        reserve.Property(row => row.EnteredAt).HasColumnName("entered_at");
        reserve.Property(row => row.ExitedAt).HasColumnName("exited_at");
        reserve.HasOne<RecruitingCandidate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.CandidateId }).OnDelete(DeleteBehavior.Restrict);
        reserve.HasIndex(row => new { row.OrganizationId, row.CandidateId }).IsUnique().HasFilter("exited_at IS NULL");
    }
}
