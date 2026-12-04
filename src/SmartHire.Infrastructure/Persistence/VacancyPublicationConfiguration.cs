using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Organizations;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Infrastructure.Persistence;

internal static class VacancyPublicationConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var source = model.Entity<VacancySource>();
        source.ToTable("sources");
        source.HasKey(row => row.Id);
        source.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        source.Property(row => row.OrganizationId).HasColumnName("organization_id");
        source.Property(row => row.Code).HasColumnName("code").HasMaxLength(64);
        source.HasIndex(row => new { row.OrganizationId, row.Code }).IsUnique();
        source.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);

        var publication = model.Entity<VacancyPublication>();
        publication.ToTable("vacancy_publications", table =>
        {
            table.HasCheckConstraint("ck_vacancy_publications_cost", "(cost_minor IS NULL AND currency IS NULL) OR (cost_minor IS NOT NULL AND cost_minor >= 0 AND currency IS NOT NULL AND currency ~ '^[A-Z]{3}$')");
            table.HasCheckConstraint("ck_vacancy_publications_version", "version >= 1");
            table.HasCheckConstraint("ck_vacancy_publications_dates", "updated_at >= published_at AND (ended_at IS NULL OR ended_at = updated_at)");
        });
        publication.HasKey(row => row.Id);
        publication.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        publication.Property(row => row.OrganizationId).HasColumnName("organization_id");
        publication.Property(row => row.VacancyId).HasColumnName("vacancy_id");
        publication.Property(row => row.SourceId).HasColumnName("source_id");
        publication.Property(row => row.Url).HasColumnName("url").HasMaxLength(2048);
        publication.Property(row => row.CostMinor).HasColumnName("cost_minor");
        publication.Property(row => row.Currency).HasColumnName("currency").HasMaxLength(3);
        publication.Property(row => row.UpdatedByMembershipId).HasColumnName("updated_by_membership_id");
        publication.Property(row => row.PublishedAt).HasColumnName("published_at");
        publication.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        publication.Property(row => row.EndedAt).HasColumnName("ended_at");
        publication.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        publication.HasIndex(row => new { row.OrganizationId, row.VacancyId, row.SourceId }).IsUnique().HasFilter("ended_at IS NULL");
        publication.HasIndex(row => new { row.OrganizationId, row.VacancyId, row.PublishedAt, row.Id });
        publication.HasOne<Vacancy>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.VacancyId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        publication.HasOne(row => row.Source).WithMany().HasForeignKey(row => new { row.OrganizationId, row.SourceId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        publication.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.UpdatedByMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
