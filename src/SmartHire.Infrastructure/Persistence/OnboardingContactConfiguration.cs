using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SmartHire.Domain.Onboarding;

namespace SmartHire.Infrastructure.Persistence;

internal sealed class OnboardingContactConfiguration : IEntityTypeConfiguration<OnboardingContact>
{
    public void Configure(EntityTypeBuilder<OnboardingContact> builder)
    {
        builder.ToTable("onboarding_contacts", table =>
        {
            table.HasCheckConstraint("ck_onboarding_contacts_position", "position BETWEEN 0 AND 4");
            table.HasCheckConstraint("ck_onboarding_contacts_name", "btrim(name) <> ''");
            table.HasCheckConstraint("ck_onboarding_contacts_channel", "email IS NOT NULL OR phone IS NOT NULL");
        });
        builder.HasKey(row => row.Id);
        builder.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(row => row.OrganizationId).HasColumnName("organization_id");
        builder.Property(row => row.OnboardingId).HasColumnName("onboarding_id");
        builder.Property(row => row.Position).HasColumnName("position");
        builder.Property(row => row.Name).HasColumnName("name").HasMaxLength(160);
        builder.Property(row => row.Email).HasColumnName("email").HasMaxLength(254);
        builder.Property(row => row.Phone).HasColumnName("phone").HasMaxLength(40);
        builder.HasOne<Onboarding>().WithMany(row => row.Contacts).HasForeignKey(row => new { row.OrganizationId, row.OnboardingId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.ClientCascade);
        builder.HasIndex(row => new { row.OrganizationId, row.OnboardingId, row.Position });
    }
}
