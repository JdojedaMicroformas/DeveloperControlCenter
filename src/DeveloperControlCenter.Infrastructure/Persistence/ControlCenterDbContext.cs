using Microsoft.EntityFrameworkCore;
using DeveloperControlCenter.Domain;

namespace DeveloperControlCenter.Infrastructure.Persistence;

public sealed class ControlCenterDbContext(DbContextOptions<ControlCenterDbContext> options) : DbContext(options)
{
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Repository> Repositories => Set<Repository>();
    public DbSet<RepositoryTechnology> RepositoryTechnologies => Set<RepositoryTechnology>();
    public DbSet<RepositoryRemote> RepositoryRemotes => Set<RepositoryRemote>();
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
    public DbSet<GitHubInstallation> GitHubInstallations => Set<GitHubInstallation>();
    public DbSet<GitHubRepository> GitHubRepositories => Set<GitHubRepository>();
    public DbSet<RepositoryGitHubLink> RepositoryGitHubLinks => Set<RepositoryGitHubLink>();
    public DbSet<GitHubItem> GitHubItems => Set<GitHubItem>();
    public DbSet<GitHubSyncRun> GitHubSyncRuns => Set<GitHubSyncRun>();
    public DbSet<GitHubSyncJob> GitHubSyncJobs => Set<GitHubSyncJob>();
    public DbSet<GitHubSyncOperationResult> GitHubSyncOperationResults => Set<GitHubSyncOperationResult>();
    public DbSet<GitHubJiraAssociation> GitHubJiraAssociations => Set<GitHubJiraAssociation>();
    public DbSet<EnvironmentConfiguration> DeploymentEnvironments => Set<EnvironmentConfiguration>();
    public DbSet<ProjectComponent> ProjectComponents => Set<ProjectComponent>();
    public DbSet<ProjectComponentRepository> ProjectComponentRepositories => Set<ProjectComponentRepository>();
    public DbSet<Release> Releases => Set<Release>();
    public DbSet<ReleaseEvent> ReleaseEvents => Set<ReleaseEvent>();
    public DbSet<ReleaseComponent> ReleaseComponents => Set<ReleaseComponent>();
    public DbSet<ReleaseComponentJiraIssue> ReleaseComponentJiraIssues => Set<ReleaseComponentJiraIssue>();
    public DbSet<ReleaseComponentGitHubItem> ReleaseComponentGitHubItems => Set<ReleaseComponentGitHubItem>();
    public DbSet<DeploymentAttempt> DeploymentAttempts => Set<DeploymentAttempt>();
    public DbSet<DeploymentEvent> DeploymentEvents => Set<DeploymentEvent>();
    public DbSet<DeploymentEvidence> DeploymentEvidence => Set<DeploymentEvidence>();
    public DbSet<DeploymentVerification> DeploymentVerifications => Set<DeploymentVerification>();
    public DbSet<DeploymentVerificationEvidence> DeploymentVerificationEvidence => Set<DeploymentVerificationEvidence>();
    public DbSet<SqlScript> SqlScripts => Set<SqlScript>();
    public DbSet<SqlScriptRevision> SqlScriptRevisions => Set<SqlScriptRevision>();
    public DbSet<SqlScriptRepository> SqlScriptRepositories => Set<SqlScriptRepository>();
    public DbSet<ReleaseSqlScript> ReleaseSqlScripts => Set<ReleaseSqlScript>();
    public DbSet<ReleaseSqlScriptDependency> ReleaseSqlScriptDependencies => Set<ReleaseSqlScriptDependency>();
    public DbSet<SqlScriptExecution> SqlScriptExecutions => Set<SqlScriptExecution>();
    public DbSet<SqlScriptExecutionEvent> SqlScriptExecutionEvents => Set<SqlScriptExecutionEvent>();
    public DbSet<SqlScriptExecutionEvidence> SqlScriptExecutionEvidence => Set<SqlScriptExecutionEvidence>();
    public DbSet<AlertRule> AlertRules => Set<AlertRule>();
    public DbSet<AlertRuleRevision> AlertRuleRevisions => Set<AlertRuleRevision>();
    public DbSet<ProjectAlertRuleOverride> ProjectAlertRuleOverrides => Set<ProjectAlertRuleOverride>();
    public DbSet<AlertEvaluationRun> AlertEvaluationRuns => Set<AlertEvaluationRun>();
    public DbSet<AlertEvaluationCursor> AlertEvaluationCursors => Set<AlertEvaluationCursor>();
    public DbSet<AlertConditionIdentity> AlertConditionIdentities => Set<AlertConditionIdentity>();
    public DbSet<Alert> Alerts => Set<Alert>();
    public DbSet<AlertEvent> AlertEvents => Set<AlertEvent>();
    public DbSet<AlertSuppression> AlertSuppressions => Set<AlertSuppression>();
    public DbSet<ReleaseRolloutPolicy> ReleaseRolloutPolicies => Set<ReleaseRolloutPolicy>();
    public DbSet<ReleaseRolloutComponent> ReleaseRolloutComponents => Set<ReleaseRolloutComponent>();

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
        modelBuilder.Entity<RepositoryRemote>(entity =>
        {
            entity.HasKey(x => new { x.RepositoryId, x.Name, x.Url, x.IsFetch, x.IsPush });
            entity.Property(x => x.Name).HasMaxLength(128);
            entity.Property(x => x.Url).HasMaxLength(2048);
            entity.HasOne(x => x.Repository).WithMany(x => x.Remotes).HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Cascade);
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

        modelBuilder.Entity<GitHubInstallation>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.Property(x => x.AccountLogin).HasMaxLength(200);
            entity.Property(x => x.LastError).HasMaxLength(1200);
            entity.HasIndex(x => new { x.AppId, x.InstallationId }).IsUnique();
        });
        modelBuilder.Entity<GitHubRepository>(entity =>
        {
            entity.HasKey(x => x.GitHubId);
            entity.Property(x => x.OwnerLogin).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.FullName).HasMaxLength(401).IsRequired();
            entity.Property(x => x.DefaultBranch).HasMaxLength(512);
            entity.Property(x => x.LastError).HasMaxLength(1200);
            entity.Property(x => x.HtmlUrl).HasMaxLength(2048);
            entity.HasIndex(x => new { x.InstallationId, x.FullName });
            entity.HasIndex(x => new { x.InstallationId, x.IsMonitored, x.IsAvailableInInstallation });
            entity.HasOne(x => x.Installation).WithMany(x => x.Repositories).HasForeignKey(x => x.InstallationId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<RepositoryGitHubLink>(entity =>
        {
            entity.HasKey(x => new { x.RepositoryId, x.GitHubRepositoryId });
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.GitHubRepository).WithMany(x => x.LocalLinks).HasForeignKey(x => x.GitHubRepositoryId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GitHubItem>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ExternalKey).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Title).HasMaxLength(1000);
            entity.Property(x => x.State).HasMaxLength(100);
            entity.Property(x => x.Sha).HasMaxLength(128);
            entity.Property(x => x.Branch).HasMaxLength(512);
            entity.Property(x => x.Url).HasMaxLength(2048);
            entity.HasIndex(x => new { x.GitHubRepositoryId, x.Kind, x.ExternalKey }).IsUnique();
            entity.HasIndex(x => new { x.GitHubRepositoryId, x.Kind, x.RemoteUpdatedAtUtc });
            entity.HasOne(x => x.GitHubRepository).WithMany(x => x.Items).HasForeignKey(x => x.GitHubRepositoryId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GitHubSyncRun>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.CorrelationId).HasMaxLength(64).IsRequired();
            entity.Property(x => x.SafeMessage).HasMaxLength(500);
            entity.Property(x => x.TargetRepositoryIdsJson).HasMaxLength(8192);
            entity.Property(x => x.CurrentOperation).HasMaxLength(80);
            entity.HasIndex(x => x.ScopeProjectId);
            entity.Property(x => x.StartedAtUtc).HasConversion(value => value.ToUnixTimeMilliseconds(), value => DateTimeOffset.FromUnixTimeMilliseconds(value)).HasColumnType("INTEGER");
            entity.HasIndex(x => new { x.InstallationId, x.StartedAtUtc });
            entity.HasIndex(x => x.InstallationId).IsUnique().HasFilter("\"State\" = 0");
            entity.HasOne(x => x.Installation).WithMany().HasForeignKey(x => x.InstallationId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GitHubSyncJob>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Mode).HasMaxLength(32).IsRequired();
            entity.Property(x => x.ScopeJson).HasMaxLength(8192).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(128).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.SafeMessage).HasMaxLength(500);
            entity.Property(x => x.CurrentOperation).HasMaxLength(80);
            entity.Property(x => x.FailureKind).HasMaxLength(80);
            entity.HasIndex(x => new { x.InstallationId, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => new { x.InstallationId, x.RequestedAtUtc });
            entity.HasIndex(x => x.InstallationId).IsUnique().HasFilter("\"State\" IN (0, 1, 2)");
            entity.HasOne<GitHubInstallation>().WithMany().HasForeignKey(x => x.InstallationId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne<GitHubSyncRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<GitHubSyncOperationResult>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Operation).HasMaxLength(80).IsRequired();
            entity.Property(x => x.HttpMethod).HasMaxLength(10).IsRequired();
            entity.Property(x => x.Result).HasMaxLength(32).IsRequired();
            entity.Property(x => x.SafeMessage).HasMaxLength(500);
            entity.Property(x => x.GitHubRequestId).HasMaxLength(128);
            entity.Property(x => x.RateLimitResource).HasMaxLength(80);
            entity.HasIndex(x => new { x.RunId, x.GitHubRepositoryId, x.Operation }).IsUnique();
            entity.HasOne(x => x.Run).WithMany(x => x.Operations).HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<GitHubJiraAssociation>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.JiraKey).HasMaxLength(80).IsRequired();
            entity.Property(x => x.Evidence).HasMaxLength(500).IsRequired();
            entity.HasIndex(x => new { x.JiraIssueId, x.GitHubRepositoryId }).IsUnique();
            entity.HasOne(x => x.JiraIssue).WithMany().HasForeignKey(x => x.JiraIssueId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.GitHubRepository).WithMany().HasForeignKey(x => x.GitHubRepositoryId).OnDelete(DeleteBehavior.Cascade);
        });

        modelBuilder.Entity<EnvironmentConfiguration>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.Name).HasMaxLength(120).IsRequired(); entity.Property(x => x.Code).HasMaxLength(40).UseCollation("NOCASE").IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.Code }).IsUnique();
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ProjectComponent>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.Name).HasMaxLength(160).IsRequired(); entity.Property(x => x.Description).HasMaxLength(1000);
            entity.HasIndex(x => new { x.ProjectId, x.Name }).IsUnique();
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ProjectComponentRepository>(entity =>
        {
            entity.HasKey(x => new { x.ComponentId, x.RepositoryId });
            entity.HasOne(x => x.Component).WithMany(x => x.Repositories).HasForeignKey(x => x.ComponentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<Release>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.Name).HasMaxLength(160).IsRequired(); entity.Property(x => x.Description).HasMaxLength(2000);
            entity.Property(x => x.CreationIdempotencyKey).HasMaxLength(100).IsRequired(); entity.Property(x => x.CreationPayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => x.CreationIdempotencyKey).IsUnique(); entity.HasIndex(x => new { x.ProjectId, x.CreatedAtUtc });
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseEvent>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.IdempotencyKey).HasMaxLength(110).IsRequired(); entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(160).IsRequired(); entity.HasIndex(x => new { x.ReleaseId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.Release).WithMany(x => x.Events).HasForeignKey(x => x.ReleaseId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseComponent>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.ComponentNameSnapshot).HasMaxLength(160).IsRequired(); entity.Property(x => x.SourceCommitSha).HasMaxLength(128);
            entity.Property(x => x.ArtifactVersion).HasMaxLength(200); entity.Property(x => x.ArtifactHashSha256).HasMaxLength(64); entity.Property(x => x.ArtifactIdentifier).HasMaxLength(500);
            entity.HasIndex(x => new { x.ReleaseId, x.ProjectComponentId }).IsUnique();
            entity.HasOne(x => x.Release).WithMany(x => x.Components).HasForeignKey(x => x.ReleaseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ProjectComponent).WithMany().HasForeignKey(x => x.ProjectComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseComponentJiraIssue>(entity =>
        {
            entity.HasKey(x => new { x.ReleaseComponentId, x.JiraIssueId }); entity.Property(x => x.IssueKeySnapshot).HasMaxLength(80);
            entity.HasOne(x => x.ReleaseComponent).WithMany(x => x.JiraIssues).HasForeignKey(x => x.ReleaseComponentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.JiraIssue).WithMany().HasForeignKey(x => x.JiraIssueId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseComponentGitHubItem>(entity =>
        {
            entity.HasKey(x => new { x.ReleaseComponentId, x.GitHubItemId }); entity.Property(x => x.ExternalKeySnapshot).HasMaxLength(200).IsRequired();
            entity.HasOne(x => x.ReleaseComponent).WithMany(x => x.GitHubItems).HasForeignKey(x => x.ReleaseComponentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.GitHubItem).WithMany().HasForeignKey(x => x.GitHubItemId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DeploymentAttempt>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.ReleaseNameSnapshot).HasMaxLength(160).IsRequired(); entity.Property(x => x.ComponentNameSnapshot).HasMaxLength(160).IsRequired();
            entity.Property(x => x.EnvironmentNameSnapshot).HasMaxLength(120).IsRequired(); entity.Property(x => x.SourceCommitSha).HasMaxLength(128); entity.Property(x => x.ArtifactVersion).HasMaxLength(200);
            entity.Property(x => x.ArtifactHashSha256).HasMaxLength(64); entity.Property(x => x.ArtifactIdentifier).HasMaxLength(500); entity.Property(x => x.CreationIdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CreationPayloadHash).HasMaxLength(64).IsRequired(); entity.Property(x => x.ResponsiblePerson).HasMaxLength(160).IsRequired(); entity.Property(x => x.Notes).HasMaxLength(2000);
            entity.HasIndex(x => x.CreationIdempotencyKey).IsUnique(); entity.HasIndex(x => new { x.ReleaseComponentId, x.EnvironmentId, x.CreatedAtUtc });
            entity.HasOne(x => x.ReleaseComponent).WithMany().HasForeignKey(x => x.ReleaseComponentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.RollbackSourceDeployment).WithMany().HasForeignKey(x => x.RollbackSourceDeploymentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DeploymentEvent>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.IdempotencyKey).HasMaxLength(110).IsRequired(); entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(160).IsRequired(); entity.Property(x => x.Message).HasMaxLength(2000); entity.HasIndex(x => new { x.DeploymentId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.Deployment).WithMany(x => x.Events).HasForeignKey(x => x.DeploymentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DeploymentEvidence>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Label).HasMaxLength(200).IsRequired(); entity.Property(x => x.Value).HasMaxLength(2048); entity.Property(x => x.RelativePath).HasMaxLength(1024);
            entity.Property(x => x.AddedBy).HasMaxLength(160).IsRequired(); entity.HasIndex(x => new { x.DeploymentId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.Deployment).WithMany(x => x.Evidence).HasForeignKey(x => x.DeploymentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DeploymentVerification>(entity =>
        {
            entity.HasKey(x => x.Id); entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired(); entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.VerifiedBy).HasMaxLength(160).IsRequired(); entity.Property(x => x.ObservedArtifactVersion).HasMaxLength(200); entity.Property(x => x.ObservedArtifactHashSha256).HasMaxLength(64);
            entity.Property(x => x.ObservedArtifactIdentifier).HasMaxLength(500); entity.Property(x => x.Notes).HasMaxLength(2000); entity.HasIndex(x => new { x.DeploymentId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.Deployment).WithMany(x => x.Verifications).HasForeignKey(x => x.DeploymentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<DeploymentVerificationEvidence>(entity =>
        {
            entity.HasKey(x => new { x.VerificationId, x.EvidenceId });
            entity.HasOne(x => x.Verification).WithMany(x => x.Evidence).HasForeignKey(x => x.VerificationId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Evidence).WithMany().HasForeignKey(x => x.EvidenceId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SqlScript>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ScriptKey).UseCollation("NOCASE").HasMaxLength(200).IsRequired();
            entity.Property(x => x.Name).HasMaxLength(200).IsRequired();
            entity.Property(x => x.CreationIdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CreationPayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.ProjectId, x.ScriptKey }).IsUnique();
            entity.HasIndex(x => x.CreationIdempotencyKey).IsUnique();
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ProjectComponent).WithMany().HasForeignKey(x => x.ProjectComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SqlScriptRevision>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Sha256).HasMaxLength(64).IsRequired();
            entity.Property(x => x.EncodingName).HasMaxLength(40).IsRequired();
            entity.Property(x => x.SourcePathSnapshot).HasMaxLength(1024).IsRequired();
            entity.HasIndex(x => new { x.SqlScriptId, x.Sha256 }).IsUnique();
            entity.HasOne(x => x.SqlScript).WithMany(x => x.Revisions).HasForeignKey(x => x.SqlScriptId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SqlScriptRepository>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.RelativePath).UseCollation("NOCASE").HasMaxLength(1024).IsRequired();
            entity.Property(x => x.LastScanMessage).HasMaxLength(300);
            entity.HasIndex(x => new { x.SqlScriptId, x.RepositoryId, x.RelativePath }).IsUnique();
            entity.HasIndex(x => x.RepositoryId);
            entity.HasOne(x => x.SqlScript).WithMany(x => x.Repositories).HasForeignKey(x => x.SqlScriptId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.CurrentRevision).WithMany().HasForeignKey(x => x.CurrentRevisionId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseSqlScript>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ScriptNameSnapshot).HasMaxLength(200).IsRequired();
            entity.Property(x => x.SourcePathSnapshot).HasMaxLength(1024).IsRequired();
            entity.Property(x => x.Sha256Snapshot).HasMaxLength(64).IsRequired();
            entity.Property(x => x.CreationIdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.CreationPayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.ReleaseId, x.SqlScriptId }).IsUnique();
            entity.HasIndex(x => new { x.ReleaseId, x.Order }).IsUnique();
            entity.HasIndex(x => new { x.ReleaseId, x.CreationIdempotencyKey }).IsUnique();
            entity.HasOne(x => x.Release).WithMany().HasForeignKey(x => x.ReleaseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SqlScript).WithMany().HasForeignKey(x => x.SqlScriptId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.SqlScriptRevision).WithMany().HasForeignKey(x => x.SqlScriptRevisionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ProjectComponent).WithMany().HasForeignKey(x => x.ProjectComponentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseSqlScriptDependency>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.ReleaseSqlScriptId, x.PrerequisiteReleaseSqlScriptId }).IsUnique();
            entity.HasIndex(x => new { x.ReleaseSqlScriptId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.ReleaseSqlScript).WithMany(x => x.Prerequisites).HasForeignKey(x => x.ReleaseSqlScriptId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.PrerequisiteReleaseSqlScript).WithMany().HasForeignKey(x => x.PrerequisiteReleaseSqlScriptId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SqlScriptExecution>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => new { x.ReleaseSqlScriptId, x.EnvironmentId, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => new { x.ReleaseSqlScriptId, x.EnvironmentId, x.Sequence }).IsUnique();
            entity.HasOne(x => x.ReleaseSqlScript).WithMany().HasForeignKey(x => x.ReleaseSqlScriptId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SqlScriptExecutionEvent>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Justification).HasMaxLength(2000);
            entity.HasIndex(x => new { x.SqlScriptExecutionId, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => new { x.SqlScriptExecutionId, x.Sequence }).IsUnique();
            entity.HasIndex(x => new { x.SqlScriptExecutionId, x.CapturedAtUtc });
            entity.HasOne(x => x.SqlScriptExecution).WithMany(x => x.Events).HasForeignKey(x => x.SqlScriptExecutionId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<SqlScriptExecutionEvidence>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Label).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Value).HasMaxLength(2048);
            entity.Property(x => x.RelativePath).HasMaxLength(1024);
            entity.Property(x => x.AddedBy).HasMaxLength(160).IsRequired();
            entity.HasIndex(x => new { x.SqlScriptExecutionId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.SqlScriptExecution).WithMany(x => x.Evidence).HasForeignKey(x => x.SqlScriptExecutionId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Repository).WithMany().HasForeignKey(x => x.RepositoryId).OnDelete(DeleteBehavior.Restrict);
        });

        modelBuilder.Entity<AlertRule>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Code).HasMaxLength(80).UseCollation("NOCASE").IsRequired();
            entity.Property(x => x.Name).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(1000).IsRequired();
            entity.HasIndex(x => x.Code).IsUnique();
        });
        modelBuilder.Entity<AlertRuleRevision>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.ParametersJson).HasMaxLength(4000).IsRequired();
            entity.Property(x => x.ChangedBy).HasMaxLength(160).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.HasIndex(x => new { x.AlertRuleId, x.Revision }).IsUnique();
            entity.HasIndex(x => new { x.AlertRuleId, x.IdempotencyKey }).IsUnique();
            entity.HasOne(x => x.AlertRule).WithMany(x => x.Revisions).HasForeignKey(x => x.AlertRuleId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ProjectAlertRuleOverride>(entity =>
        {
            entity.HasKey(x => new { x.ProjectId, x.AlertRuleId });
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.Cascade);
            entity.HasOne(x => x.AlertRule).WithMany().HasForeignKey(x => x.AlertRuleId).OnDelete(DeleteBehavior.Cascade);
        });
        modelBuilder.Entity<AlertEvaluationRun>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SafeError).HasMaxLength(500);
            entity.HasIndex(x => x.StartedAtUtc);
        });
        modelBuilder.Entity<AlertEvaluationCursor>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceCode).HasMaxLength(80).IsRequired();
            entity.Property(x => x.ScopeKey).HasMaxLength(400).IsRequired();
            entity.Property(x => x.Watermark).HasMaxLength(200);
            entity.HasIndex(x => new { x.SourceCode, x.ScopeKey }).IsUnique();
            entity.HasOne(x => x.LastSuccessfulRun).WithMany(x => x.Cursors).HasForeignKey(x => x.LastSuccessfulRunId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<AlertConditionIdentity>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.SourceKey).HasMaxLength(300).IsRequired();
            entity.Property(x => x.ScopeKey).HasMaxLength(300).IsRequired();
            entity.Property(x => x.DeduplicationKey).HasMaxLength(700).IsRequired();
            entity.HasIndex(x => x.DeduplicationKey).IsUnique();
            entity.HasOne(x => x.AlertRule).WithMany().HasForeignKey(x => x.AlertRuleId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Project).WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.SetNull);
        });
        modelBuilder.Entity<Alert>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Title).HasMaxLength(200).IsRequired();
            entity.Property(x => x.Description).HasMaxLength(2000).IsRequired();
            entity.Property(x => x.AcknowledgedBy).HasMaxLength(160);
            entity.Property(x => x.ResolutionReason).HasMaxLength(1000);
            entity.HasIndex(x => new { x.ConditionIdentityId, x.Occurrence }).IsUnique();
            entity.HasIndex(x => x.ConditionIdentityId).IsUnique().HasFilter("\"State\" IN (0, 1)");
            entity.HasIndex(x => new { x.State, x.Severity, x.LastDetectedAtUtc });
            entity.HasOne(x => x.ConditionIdentity).WithMany(x => x.Episodes).HasForeignKey(x => x.ConditionIdentityId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<AlertEvent>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.EventKey).HasMaxLength(180).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.Actor).HasMaxLength(160).IsRequired();
            entity.Property(x => x.Reason).HasMaxLength(1000);
            entity.HasIndex(x => new { x.AlertId, x.EventKey }).IsUnique();
            entity.HasIndex(x => new { x.AlertId, x.OccurredAtUtc });
            entity.HasOne(x => x.Alert).WithMany(x => x.Events).HasForeignKey(x => x.AlertId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<AlertSuppression>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Reason).HasMaxLength(1000).IsRequired();
            entity.Property(x => x.CreatedBy).HasMaxLength(160).IsRequired();
            entity.Property(x => x.IdempotencyKey).HasMaxLength(100).IsRequired();
            entity.Property(x => x.PayloadHash).HasMaxLength(64).IsRequired();
            entity.Property(x => x.EndReason).HasMaxLength(300);
            entity.HasIndex(x => new { x.ConditionIdentityId, x.IdempotencyKey }).IsUnique();
            entity.HasIndex(x => x.ConditionIdentityId).IsUnique().HasFilter("\"EndedAtUtc\" IS NULL");
            entity.HasOne(x => x.ConditionIdentity).WithMany(x => x.Suppressions).HasForeignKey(x => x.ConditionIdentityId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseRolloutPolicy>(entity =>
        {
            entity.HasKey(x => x.Id);
            entity.Property(x => x.Notes).HasMaxLength(1000);
            entity.HasIndex(x => new { x.ReleaseId, x.EnvironmentId }).IsUnique();
            entity.HasOne(x => x.Release).WithMany().HasForeignKey(x => x.ReleaseId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.Environment).WithMany().HasForeignKey(x => x.EnvironmentId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.CompareAgainstEnvironment).WithMany().HasForeignKey(x => x.CompareAgainstEnvironmentId).OnDelete(DeleteBehavior.Restrict);
        });
        modelBuilder.Entity<ReleaseRolloutComponent>(entity =>
        {
            entity.HasKey(x => new { x.RolloutPolicyId, x.ReleaseComponentId });
            entity.HasOne(x => x.RolloutPolicy).WithMany(x => x.RequiredComponents).HasForeignKey(x => x.RolloutPolicyId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne(x => x.ReleaseComponent).WithMany().HasForeignKey(x => x.ReleaseComponentId).OnDelete(DeleteBehavior.Restrict);
        });
    }
}
