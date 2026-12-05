using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Identity;
using SmartHire.Domain.Organizations;

namespace SmartHire.Infrastructure.Persistence;

internal sealed record StoredPipelineRevision(Guid OrganizationId, Guid TemplateId, int Version, string Name, Guid AuthorMembershipId,
    DateTimeOffset CreatedAt);

internal sealed record StoredPipelineStage(Guid OrganizationId, Guid TemplateId, int Version, Guid StageId, int Position, string Name,
    ApplicationStage CanonicalStage, int? SlaHours, UserRole? AssigneeRole)
{
    public PipelineStageDefinition ToDefinition() => new(StageId, Name, CanonicalStage, SlaHours, AssigneeRole);
}

internal sealed record StoredPipelineTransition(Guid OrganizationId, Guid TemplateId, int Version, Guid FromStageId, Guid ToStageId);

internal static class PipelineTemplateConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var template = model.Entity<PipelineTemplate>();
        template.ToTable("pipeline_templates", table => table.HasCheckConstraint("ck_pipeline_template_version", "version >= 1"));
        template.HasKey(row => row.Id);
        template.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        template.Property(row => row.OrganizationId).HasColumnName("organization_id");
        template.Property(row => row.Version).HasColumnName("version").IsConcurrencyToken();
        template.Property(row => row.UpdatedAt).HasColumnName("updated_at");
        template.Property(row => row.ArchivedAt).HasColumnName("archived_at");
        template.HasOne<Organization>().WithMany().HasForeignKey(row => row.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        template.HasIndex(row => new { row.OrganizationId, row.UpdatedAt, row.Id }).HasFilter("archived_at IS NULL");

        var revision = model.Entity<StoredPipelineRevision>();
        revision.ToTable("pipeline_template_versions");
        revision.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version });
        revision.Property(row => row.OrganizationId).HasColumnName("organization_id");
        revision.Property(row => row.TemplateId).HasColumnName("template_id");
        revision.Property(row => row.Version).HasColumnName("version");
        revision.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        revision.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        revision.Property(row => row.CreatedAt).HasColumnName("created_at");
        revision.HasOne<PipelineTemplate>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        revision.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);

        var stage = model.Entity<StoredPipelineStage>();
        stage.ToTable("pipeline_template_stages", table =>
        {
            table.HasCheckConstraint("ck_pipeline_template_stage_position", "position >= 0");
            table.HasCheckConstraint("ck_pipeline_template_stage_sla", "sla_hours BETWEEN 1 AND 8760");
        });
        stage.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version, row.StageId });
        stage.Property(row => row.OrganizationId).HasColumnName("organization_id");
        stage.Property(row => row.TemplateId).HasColumnName("template_id");
        stage.Property(row => row.Version).HasColumnName("version");
        stage.Property(row => row.StageId).HasColumnName("stage_id");
        stage.Property(row => row.Position).HasColumnName("position");
        stage.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        stage.Property(row => row.CanonicalStage).HasColumnName("canonical_stage").HasConversion<string>().HasMaxLength(32);
        stage.Property(row => row.SlaHours).HasColumnName("sla_hours");
        stage.Property(row => row.AssigneeRole).HasColumnName("assignee_role").HasConversion<string>().HasMaxLength(32);
        stage.HasOne<StoredPipelineRevision>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.Version })
            .OnDelete(DeleteBehavior.Restrict);
        stage.HasIndex(row => new { row.OrganizationId, row.TemplateId, row.Version, row.Position }).IsUnique();

        var edge = model.Entity<StoredPipelineTransition>();
        edge.ToTable("pipeline_template_transitions", table => table.HasCheckConstraint("ck_pipeline_template_transition", "from_stage_id <> to_stage_id"));
        edge.HasKey(row => new { row.OrganizationId, row.TemplateId, row.Version, row.FromStageId, row.ToStageId });
        edge.Property(row => row.OrganizationId).HasColumnName("organization_id");
        edge.Property(row => row.TemplateId).HasColumnName("template_id");
        edge.Property(row => row.Version).HasColumnName("version");
        edge.Property(row => row.FromStageId).HasColumnName("from_stage_id");
        edge.Property(row => row.ToStageId).HasColumnName("to_stage_id");
        edge.HasOne<StoredPipelineStage>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.Version, StageId = row.FromStageId })
            .OnDelete(DeleteBehavior.Restrict);
        edge.HasOne<StoredPipelineStage>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.TemplateId, row.Version, StageId = row.ToStageId })
            .OnDelete(DeleteBehavior.Restrict);
    }
}
