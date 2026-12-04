using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Candidates;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

internal static class CandidateConfiguration
{
    public static void Apply(ModelBuilder modelBuilder)
    {
        var profile = modelBuilder.Entity<CandidateProfile>();
        profile.ToTable("candidate_profiles");
        profile.HasKey(row => row.UserId);
        profile.Property(row => row.UserId).HasColumnName("user_id").ValueGeneratedNever();
        profile.Property(row => row.Phone).HasColumnName("phone").HasMaxLength(16);
        profile.Property(row => row.ResumeTitle).HasColumnName("resume_title").HasMaxLength(160);
        profile.Property(row => row.ResumeUpdatedAt).HasColumnName("resume_updated_at");
        profile.HasOne<SmartHireUser>().WithOne().HasForeignKey<CandidateProfile>(row => row.UserId).OnDelete(DeleteBehavior.Cascade);

        var consent = modelBuilder.Entity<AccountConsent>();
        consent.ToTable("account_consents", table => table.HasCheckConstraint("ck_account_consents_order", "revoked_at >= granted_at"));
        consent.HasKey(row => row.Id);
        consent.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        consent.Property(row => row.UserId).HasColumnName("user_id");
        consent.Property(row => row.Purpose).HasColumnName("purpose").HasMaxLength(64).IsRequired();
        consent.Property(row => row.PolicyVersion).HasColumnName("policy_version").HasMaxLength(32).IsRequired();
        consent.Property(row => row.GrantedAt).HasColumnName("granted_at");
        consent.Property(row => row.RevokedAt).HasColumnName("revoked_at");
        consent.HasOne<SmartHireUser>().WithMany().HasForeignKey(row => row.UserId).OnDelete(DeleteBehavior.Restrict);
        consent.HasIndex(row => new { row.UserId, row.Purpose }).IsUnique().HasFilter("revoked_at IS NULL");
        consent.HasIndex(row => new { row.UserId, row.GrantedAt });
    }
}
