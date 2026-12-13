using Microsoft.EntityFrameworkCore;
using SmartHire.Domain.Applications;
using SmartHire.Domain.Organizations;
using SmartHire.Infrastructure.Communications;

namespace SmartHire.Infrastructure.Persistence;

internal static class ApplicationCommentConfiguration
{
    public static void Apply(ModelBuilder model)
    {
        var comment = model.Entity<StoredApplicationComment>();
        comment.ToTable("application_comments", table => table.HasCheckConstraint("ck_application_comments_body", "btrim(body) <> ''"));
        comment.HasKey(row => row.Id);
        comment.Property(row => row.Id).HasColumnName("id").ValueGeneratedNever();
        comment.Property(row => row.OrganizationId).HasColumnName("organization_id");
        comment.Property(row => row.ApplicationId).HasColumnName("application_id");
        comment.Property(row => row.AuthorMembershipId).HasColumnName("author_membership_id");
        comment.Property(row => row.Body).HasColumnName("body").HasMaxLength(4000);
        comment.Property(row => row.CreatedAt).HasColumnName("created_at");
        comment.HasOne<CandidateApplication>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.ApplicationId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        comment.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.AuthorMembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        comment.HasIndex(row => new { row.OrganizationId, row.ApplicationId, row.CreatedAt });

        var mention = model.Entity<StoredApplicationCommentMention>();
        mention.ToTable("application_comment_mentions");
        mention.HasKey(row => new { row.OrganizationId, row.CommentId, row.MembershipId });
        mention.Property(row => row.OrganizationId).HasColumnName("organization_id");
        mention.Property(row => row.CommentId).HasColumnName("comment_id");
        mention.Property(row => row.MembershipId).HasColumnName("membership_id");
        comment.HasMany(row => row.Mentions).WithOne().HasForeignKey(row => new { row.OrganizationId, row.CommentId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
        mention.HasOne<Membership>().WithMany().HasForeignKey(row => new { row.OrganizationId, row.MembershipId })
            .HasPrincipalKey(row => new { row.OrganizationId, row.Id }).OnDelete(DeleteBehavior.Restrict);
    }
}
