using Microsoft.EntityFrameworkCore;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed class ControlCenterDbContext(DbContextOptions<ControlCenterDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<RepositoryTechnology> RepositoryTechnologies => Set<RepositoryTechnology>();
    public DbSet<ScanRoot> ScanRoots => Set<ScanRoot>();
    public DbSet<WorkSession> WorkSessions => Set<WorkSession>();
    public DbSet<WorkSessionRepository> WorkSessionRepositories => Set<WorkSessionRepository>();
    public DbSet<Checkpoint> Checkpoints => Set<Checkpoint>();
    public DbSet<CheckpointRevision> CheckpointRevisions => Set<CheckpointRevision>();
    public DbSet<WorkDecision> WorkDecisions => Set<WorkDecision>();
    public DbSet<WorkPendingItem> WorkPendingItems => Set<WorkPendingItem>();
    public DbSet<WorkEvidence> WorkEvidence => Set<WorkEvidence>();
    public DbSet<JiraInstance> JiraInstances => Set<JiraInstance>();
    public DbSet<JiraProject> JiraProjects => Set<JiraProject>();
    public DbSet<JiraIssue> JiraIssues => Set<JiraIssue>();
    public DbSet<ProjectJiraProject> ProjectJiraProjects => Set<ProjectJiraProject>();
    public DbSet<ProjectJiraIssue> ProjectJiraIssues => Set<ProjectJiraIssue>();
    public DbSet<RepositoryJiraIssue> RepositoryJiraIssues => Set<RepositoryJiraIssue>();
    public DbSet<WorkSessionJiraIssue> WorkSessionJiraIssues => Set<WorkSessionJiraIssue>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.Entity<Project>(entity =>
        {
            entity.HasKey(project => project.Id);
            entity.Property(project => project.Name).HasMaxLength(160).IsRequired();
            entity.Property(project => project.Description).HasMaxLength(2000);
            entity.HasMany(project => project.Repositories).WithOne(repository => repository.Project)
                .HasForeignKey(repository => repository.ProjectId).OnDelete(DeleteBehavior.SetNull);
        });

        modelBuilder.Entity<Repository>(entity =>
        {
            entity.HasKey(repository => repository.Id);
            entity.Property(repository => repository.Path).UseCollation("NOCASE").HasMaxLength(2048).IsRequired();
            entity.Property(repository => repository.RemoteUrl).HasMaxLength(2048);
            entity.Property(repository => repository.CurrentBranch).HasMaxLength(512);
            entity.Property(repository => repository.LastCommitSha).HasMaxLength(128);
            entity.Property(repository => repository.LastCommitMessage).HasMaxLength(2048);
            entity.HasIndex(repository => repository.Path).IsUnique();
            entity.HasIndex(repository => repository.ProjectId);
            entity.HasMany(repository => repository.Technologies).WithOne(technology => technology.Repository)
                .HasForeignKey(technology => technology.RepositoryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<RepositoryTechnology>(entity =>
        {
            entity.HasKey(technology => new { technology.RepositoryId, technology.Name });
            entity.Property(technology => technology.Name).HasMaxLength(80).UseCollation("NOCASE");
        });

        modelBuilder.Entity<ScanRoot>(entity =>
        {
            entity.HasKey(root => root.Id);
            entity.Property(root => root.Path).UseCollation("NOCASE").HasMaxLength(2048).IsRequired();
            entity.Property(root => root.Name).HasMaxLength(160);
            entity.Property(root => root.LastError).HasMaxLength(4000);
            entity.Property(root => root.MaxDirectories).HasDefaultValue(5000);
            entity.HasIndex(root => root.Path).IsUnique();
        });

        modelBuilder.Entity<WorkSession>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.ProjectNameSnapshot).HasMaxLength(160).IsRequired();
            entity.Property(x => x.CreationKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CreationPayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.CreationKey).IsUnique();
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull);
            entity.HasIndex(x => new { x.ProjectId, x.StartedAtUtc });
            entity.HasIndex(x => new { x.Status, x.UpdatedAtUtc });
        });
        modelBuilder.Entity<WorkSessionRepository>(entity =>
        {
            entity.HasKey(x => new { x.WorkSessionId, x.RepositoryId });
            entity.HasOne(x => x.WorkSession).WithMany(x => x.Repositories).HasForeignKey(x => x.WorkSessionId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Checkpoint>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.HasIndex(x => new { x.WorkSessionId, x.Sequence }).IsUnique();
            entity.HasIndex(x => new { x.WorkSessionId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.WorkSession).WithMany(x => x.Checkpoints).HasForeignKey(x => x.WorkSessionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<CheckpointRevision>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Summary).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.ContentMarkdown).HasMaxLength(65536).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.CheckpointId, x.Revision }).IsUnique();
            entity.HasOne(x => x.Checkpoint).WithMany(x => x.Revisions).HasForeignKey(x => x.CheckpointId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<WorkDecision>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.Title).HasMaxLength(160); entity.Property(x => x.Description).HasMaxLength(2000); entity.Property(x => x.Rationale).HasMaxLength(2000);
            entity.HasOne(x => x.CheckpointRevision).WithMany(x => x.Decisions).HasForeignKey(x => x.CheckpointRevisionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<WorkPendingItem>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.Title).HasMaxLength(160); entity.Property(x => x.Description).HasMaxLength(2000);
            entity.HasOne(x => x.CheckpointRevision).WithMany(x => x.PendingItems).HasForeignKey(x => x.CheckpointRevisionId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<WorkEvidence>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.Label).HasMaxLength(200); entity.Property(x => x.RelativePath).HasMaxLength(1024); entity.Property(x => x.Value).HasMaxLength(2048);
            entity.HasOne(x => x.CheckpointRevision).WithMany(x => x.Evidence).HasForeignKey(x => x.CheckpointRevisionId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<Repository>().WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<JiraInstance>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(120).IsRequired();
            entity.Property(x => x.SiteUrl).HasMaxLength(512).IsRequired();
            entity.Property(x => x.CloudId).HasMaxLength(80);
            entity.Property(x => x.AccountEmail).HasMaxLength(320);
            entity.Property(x => x.JiraAccountId).HasMaxLength(128);
            entity.Property(x => x.JiraDisplayName).HasMaxLength(200);
            entity.Property(x => x.LastError).HasMaxLength(1000);
            entity.HasIndex(x => new { x.SiteUrl, x.AuthenticationMode, x.CloudId }).IsUnique();
        });
        modelBuilder.Entity<JiraProject>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExternalProjectId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ProjectKey).HasMaxLength(80).UseCollation("NOCASE").IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.HasIndex(x => new { x.JiraInstanceId, x.ExternalProjectId }).IsUnique();
            entity.HasOne(x => x.JiraInstance).WithMany(x => x.Projects).HasForeignKey(x => x.JiraInstanceId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<JiraIssue>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExternalIssueId).HasMaxLength(80).IsRequired();
            entity.Property(x => x.IssueKey).HasMaxLength(80).UseCollation("NOCASE").IsRequired();
            entity.Property(x => x.Summary).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.DescriptionText).HasMaxLength(16000);
            entity.Property(x => x.StatusName).HasMaxLength(200);
            entity.Property(x => x.IssueTypeName).HasMaxLength(200);
            entity.Property(x => x.AssigneeAccountId).HasMaxLength(128);
            entity.Property(x => x.AssigneeDisplayName).HasMaxLength(200);
            entity.Property(x => x.ReporterAccountId).HasMaxLength(128);
            entity.Property(x => x.ReporterDisplayName).HasMaxLength(200);
            entity.HasIndex(x => new { x.JiraInstanceId, x.ExternalIssueId }).IsUnique();
            entity.HasIndex(x => new { x.JiraInstanceId, x.IssueKey });
            entity.HasIndex(x => x.JiraProjectId);
            entity.HasOne(x => x.JiraInstance).WithMany(x => x.Issues).HasForeignKey(x => x.JiraInstanceId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.JiraProject).WithMany().HasForeignKey(x => x.JiraProjectId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<ProjectJiraProject>(entity =>
        {
            entity.HasKey(x => new { x.ProjectId, x.JiraProjectId });
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.JiraProject).WithMany(x => x.LocalProjectLinks).HasForeignKey(x => x.JiraProjectId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<ProjectJiraIssue>(entity =>
        {
            entity.HasKey(x => new { x.ProjectId, x.JiraIssueId });
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.JiraIssue).WithMany(x => x.ProjectLinks).HasForeignKey(x => x.JiraIssueId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RepositoryJiraIssue>(entity =>
        {
            entity.HasKey(x => new { x.RepositoryId, x.JiraIssueId });
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.JiraIssue).WithMany(x => x.RepositoryLinks).HasForeignKey(x => x.JiraIssueId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<WorkSessionJiraIssue>(entity =>
        {
            entity.HasKey(x => new { x.WorkSessionId, x.JiraIssueId });
            entity.HasOne(x => x.WorkSession).WithMany().HasForeignKey(x => x.WorkSessionId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.JiraIssue).WithMany(x => x.WorkSessionLinks).HasForeignKey(x => x.JiraIssueId).OnDelete(DeleteBehavior.Cascade);
        });
    }
}
