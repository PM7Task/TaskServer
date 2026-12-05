using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Vacancies;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class VacancyPipelineConfiguration : IEntityTypeConfiguration<VacancyPipeline>
{
    public void Configure(EntityTypeBuilder<VacancyPipeline> builder)
    {
        builder.ToTable("vacancy_pipelines", table => table.HasCheckConstraint("ck_vacancy_pipeline_version", "version >= 1"));
        builder.HasKey(row => new { row.OrganizationId, row.VacancyId });
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.VacancyId).HasColumnName("vacancy_id");
        builder.Property(row => row.TemplateId).HasColumnName("template_id");
        builder.Property(row => row.TemplateVersion).HasColumnName("template_version");
        builder.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        builder.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        builder.HasOne<Vacancy>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.VacancyId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<StoredPipelineRevision>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.TemplateVersion })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
