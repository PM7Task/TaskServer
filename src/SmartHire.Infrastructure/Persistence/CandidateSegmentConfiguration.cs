using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class CandidateSegmentConfiguration : IEntityTypeConfiguration<CandidateSegment>
{
    public void Configure(EntityTypeBuilder<CandidateSegment> builder)
    {
        builder.ToTable("candidate_segments", table => table.HasCheckConstraint("ck_candidate_segments_version", "version >= 1"));
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.MembershipId).HasColumnName("membership_id");
        builder.Property(row => row.Name).HasColumnName("name").HasMaxLength(120);
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        builder.Property(row => row.Search).HasColumnName("search").HasMaxLength(128);
        builder.Property(row => row.VacancyId).HasColumnName("vacancy_id");
        builder.Property(row => row.Stage).HasColumnName("stage").HasConversion<string>().HasMaxLength(32);
        builder.Property(row => row.LinkedAccount).HasColumnName("linked_account");
        builder.Property(row => row.Tag).HasColumnName("tag").HasMaxLength(64);
        builder.Property(row => row.InReserve).HasColumnName("in_reserve");
        builder.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Vacancy>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.VacancyId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasIndex(row => new { row.OrganizationId, row.MembershipId, row.UpdatedAt, row.Id });
    }
}
