using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Candidates;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Identity;

namespace SmartHire.Infrastructure.Persistence;

public sealed class SmartHireDbContext(DbContextOptions<SmartHireDbContext> options)
    : IdentityDbContext<SmartHireUser, IdentityRole<Guid>, Guid>(options)
{
    public DbSet<Organization> Organizations => Set<Organization>();
    public DbSet<Department> Departments => Set<Department>();
    public DbSet<Membership> Memberships => Set<Membership>();
    public DbSet<StoredSession> RefreshSessions => Set<StoredSession>();
    public DbSet<StoredRefreshToken> RefreshTokens => Set<StoredRefreshToken>();
    public DbSet<StoredSecurityEvent> SecurityEvents => Set<StoredSecurityEvent>();
    public DbSet<AccountGrant> AccountGrants => Set<AccountGrant>();
    public DbSet<UserPreferences> UserPreferences => Set<UserPreferences>();
    public DbSet<CandidateProfile> CandidateProfiles => Set<CandidateProfile>();
    public DbSet<AccountConsent> AccountConsents => Set<AccountConsent>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        CandidateConfiguration.Apply(builder);
        CandidateApplicationConfiguration.Apply(builder);
        ApplicationOutboxConfiguration.Apply(builder);
        InterviewConfiguration.Apply(builder);
        InterviewSlotConfiguration.Apply(builder);
        builder.ApplyConfiguration(new InterviewActivityConfiguration());
        builder.ApplyConfiguration(new InterviewPlanConfiguration());
        InterviewEvaluationConfiguration.Apply(builder);
        AssessmentTemplateConfiguration.Apply(builder);
        builder.ApplyConfiguration(new AssessmentAssignmentConfiguration());
        AssessmentResponseConfiguration.Apply(builder);
        OfferTemplateConfiguration.Apply(builder);
        OfferConfiguration.Apply(builder);
        builder.ApplyConfiguration(new OfferApprovalConfiguration());
        builder.ApplyConfiguration(new OfferDeliveryConfiguration());
        OfferResponseConfiguration.Apply(builder);
        builder.ApplyConfiguration(new OnboardingChecklistConfiguration());
        builder.ApplyConfiguration(new OnboardingContactConfiguration());
        OnboardingTemplateConfiguration.Apply(builder);
        builder.ApplyConfiguration(new DocumentConfiguration());
        builder.ApplyConfiguration(new DocumentEventConfiguration());
        builder.ApplyConfiguration(new DocumentDeletionConfiguration());
        MessageTemplateConfiguration.Apply(builder);
        builder.ApplyConfiguration(new ApplicationMessageConfiguration());
        ApplicationCommentConfiguration.Apply(builder);
        builder.ApplyConfiguration(new MessageFollowUpConfiguration());
        builder.ApplyConfiguration(new MessageFollowUpEventConfiguration());
        builder.ApplyConfiguration(new MessageEmailConfiguration());
        builder.ApplyConfiguration(new ApplicationTransferConfiguration());
        builder.ApplyConfiguration(new ApplicationDecisionConfiguration());
        builder.ApplyConfiguration(new StageAssignmentConfiguration());
        builder.ApplyConfiguration(new BulkApplicationTransitionConfiguration());
        RecruitingCandidateConfiguration.Apply(builder);
        CandidateClassificationConfiguration.Apply(builder);
        builder.ApplyConfiguration(new CandidateSegmentConfiguration());
        builder.ApplyConfiguration(new CandidateMergeConfiguration());
        builder.ApplyConfiguration(new VacancyConfiguration());
        builder.ApplyConfiguration(new VacancyActivityConfiguration());
        VacancyPublicationConfiguration.Apply(builder);
        VacancyTemplateConfiguration.Apply(builder);
        PipelineTemplateConfiguration.Apply(builder);
        builder.ApplyConfiguration(new VacancyPipelineConfiguration());
        ConfigureOrganizations(builder);
        builder.ApplyConfiguration(new DepartmentConfiguration());
        builder.ApplyConfiguration(new OrganizationCatalogConfiguration());
        OrganizationCatalogConfiguration.ConfigureTable(builder.Entity<LegalEntity>(), "legal_entities");
        OrganizationCatalogConfiguration.ConfigureTable(builder.Entity<Brand>(), "brands");
        OrganizationCatalogConfiguration.ConfigureTable(builder.Entity<Region>(), "regions");
        ConfigureMemberships(builder);
        builder.ApplyConfiguration(new SessionConfiguration());
        builder.ApplyConfiguration(new RefreshTokenConfiguration());
        builder.ApplyConfiguration(new SecurityEventConfiguration());
        var grant = builder.Entity<AccountGrant>();
        grant.ToTable("account_grants", table => table.HasCheckConstraint("ck_account_grants_expiry", "\"ExpiresAt\" > \"CreatedAt\""));
        grant.HasKey(item => item.Id);
        grant.HasIndex(item => item.Hash).IsUnique();
        grant.HasIndex(item => new { item.UserId, item.Kind });
        grant.Property(item => item.Hash).HasMaxLength(64);
        grant.Property(item => item.Kind).HasMaxLength(32);
        grant.Property(item => item.Email).HasMaxLength(254);
        grant.HasOne<Organization>().WithMany().HasForeignKey(item => item.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        grant.HasOne<SmartHireUser>().WithMany().HasForeignKey(item => item.UserId).OnDelete(DeleteBehavior.Cascade);

        var user = builder.Entity<SmartHireUser>();
        user.Property(account => account.Email).IsRequired();
        user.Property(account => account.NormalizedEmail).IsRequired();
        user.HasIndex(account => account.NormalizedEmail).IsUnique();
        user.Property(account => account.DisplayName).HasMaxLength(SmartHireUser.MaxDisplayNameLength).IsRequired();

        var preferences = builder.Entity<UserPreferences>();
        preferences.ToTable("user_preferences", table => table.HasCheckConstraint("ck_user_preferences_locale", "locale IN ('ru', 'kk', 'en')"));
        preferences.HasKey(row => row.UserId);
        preferences.Property(row => row.UserId).HasColumnName("user_id").ValueGeneratedNever();
        preferences.Property(row => row.Locale).HasColumnName("locale").HasMaxLength(16).IsRequired();
        preferences.Property(row => row.TimeZone).HasColumnName("time_zone").HasMaxLength(64).IsRequired();
        preferences.Property(row => row.PushEnabled).HasColumnName("push_enabled");
        preferences.Property(row => row.EmailEnabled).HasColumnName("email_enabled");
        preferences.HasOne<SmartHireUser>().WithOne().HasForeignKey<UserPreferences>(row => row.UserId).OnDelete(DeleteBehavior.Cascade);
    }

    private static void ConfigureOrganizations(ModelBuilder modelBuilder)
    {
        var builder = modelBuilder.Entity<Organization>();
        builder.ToTable("organizations", table =>
        {
            table.HasCheckConstraint("ck_organizations_name", "length(btrim(name)) > 0");
            table.HasCheckConstraint("ck_organizations_version", "version >= 1");
            table.HasCheckConstraint("ck_organizations_timestamps", "updated_at >= created_at");
        });
        builder.HasKey(organization => organization.Id);
        builder.Property(organization => organization.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(organization => organization.Name).HasColumnName("name").HasMaxLength(Organization.MaxNameLength).IsRequired();
        builder.Property(organization => organization.CreatedAt).HasColumnName("created_at");
        builder.Property(organization => organization.UpdatedAt).HasColumnName("updated_at");
        builder.Property(organization => organization.Version).HasColumnName("version").IsConcurrencyToken();
    }

    private static void ConfigureMemberships(ModelBuilder modelBuilder)
    {
        var builder = modelBuilder.Entity<Membership>();
        builder.ToTable("memberships", table =>
        {
            table.HasCheckConstraint("ck_memberships_staff_role", "role IN ('Hr', 'HiringManager', 'Interviewer', 'Admin')");
            table.HasCheckConstraint("ck_memberships_admin_scope", "role <> 'Admin' OR department_id IS NULL");
            table.HasCheckConstraint("ck_memberships_version", "version >= 1");
        });
        builder.HasKey(membership => membership.Id);
        builder.Property(membership => membership.Id).HasColumnName("id").ValueGeneratedNever();
        builder.Property(membership => membership.OrganizationId).HasColumnName("organization_id");
        builder.Property(membership => membership.UserId).HasColumnName("user_id");
        builder.Property(membership => membership.Role).HasColumnName("role").HasConversion<string>().HasMaxLength(32);
        builder.Property(membership => membership.DepartmentId).HasColumnName("department_id");
        builder.Property(membership => membership.IsActive).HasColumnName("is_active").HasDefaultValue(true).HasSentinel(true);
        builder.Property(membership => membership.Version).HasColumnName("version").HasDefaultValue(1).IsConcurrencyToken();
        builder.Property(membership => membership.RevokedAt).HasColumnName("revoked_at");
        builder.HasIndex(membership => new { membership.OrganizationId, membership.UserId, membership.Role }).IsUnique();
        builder.HasOne<Organization>().WithMany().HasForeignKey(membership => membership.OrganizationId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<SmartHireUser>().WithMany().HasForeignKey(membership => membership.UserId).OnDelete(DeleteBehavior.Restrict);
        builder.HasOne<Department>().WithMany().HasForeignKey(membership => new { membership.OrganizationId, membership.DepartmentId })
            .HasPrincipalKey(department => new { department.OrganizationId, department.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
