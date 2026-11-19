using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class ReleaseLifecycleEvents : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReleaseEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 110, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    PreviousStatus = table.Column<int>(type: "INTEGER", nullable: true),
                    NewStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReleaseEvents_Releases_ReleaseId",
                        column: x => x.ReleaseId,
                        principalTable: "Releases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseEvents_ReleaseId_IdempotencyKey",
                table: "ReleaseEvents",
                columns: new[] { "ReleaseId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseEvents_ImmutableUpdate BEFORE UPDATE ON ReleaseEvents BEGIN SELECT RAISE(ABORT, 'Release events are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseEvents_ImmutableDelete BEFORE DELETE ON ReleaseEvents BEGIN SELECT RAISE(ABORT, 'Release events are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponentJira_ClosedInsert BEFORE INSERT ON ReleaseComponentJiraIssues WHEN (SELECT r.Status FROM Releases r JOIN ReleaseComponents c ON c.ReleaseId = r.Id WHERE c.Id = NEW.ReleaseComponentId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponentJira_ClosedDelete BEFORE DELETE ON ReleaseComponentJiraIssues WHEN (SELECT r.Status FROM Releases r JOIN ReleaseComponents c ON c.ReleaseId = r.Id WHERE c.Id = OLD.ReleaseComponentId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponentGitHub_ClosedInsert BEFORE INSERT ON ReleaseComponentGitHubItems WHEN (SELECT r.Status FROM Releases r JOIN ReleaseComponents c ON c.ReleaseId = r.Id WHERE c.Id = NEW.ReleaseComponentId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponentGitHub_ClosedDelete BEFORE DELETE ON ReleaseComponentGitHubItems WHEN (SELECT r.Status FROM Releases r JOIN ReleaseComponents c ON c.ReleaseId = r.Id WHERE c.Id = OLD.ReleaseComponentId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentAttempts_ProtectIdentity BEFORE UPDATE ON DeploymentAttempts WHEN OLD.ReleaseComponentId != NEW.ReleaseComponentId OR OLD.EnvironmentId != NEW.EnvironmentId OR OLD.ReleaseNameSnapshot != NEW.ReleaseNameSnapshot OR OLD.ComponentNameSnapshot != NEW.ComponentNameSnapshot OR OLD.EnvironmentNameSnapshot != NEW.EnvironmentNameSnapshot OR OLD.Kind != NEW.Kind OR OLD.RollbackSourceDeploymentId IS NOT NEW.RollbackSourceDeploymentId OR OLD.SourceCommitSha IS NOT NEW.SourceCommitSha OR OLD.ArtifactVersion IS NOT NEW.ArtifactVersion OR OLD.ArtifactHashSha256 IS NOT NEW.ArtifactHashSha256 OR OLD.ArtifactIdentifier IS NOT NEW.ArtifactIdentifier OR OLD.ResponsiblePerson != NEW.ResponsiblePerson OR OLD.CreatedAtUtc != NEW.CreatedAtUtc BEGIN SELECT RAISE(ABORT, 'Deployment identity is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_VerificationEvidence_SameDeployment BEFORE INSERT ON DeploymentVerificationEvidence WHEN (SELECT DeploymentId FROM DeploymentVerifications WHERE Id = NEW.VerificationId) != (SELECT DeploymentId FROM DeploymentEvidence WHERE Id = NEW.EvidenceId) BEGIN SELECT RAISE(ABORT, 'Verification evidence must belong to the same deployment'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_VerificationEvidence_SameDeployment;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentAttempts_ProtectIdentity;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponentGitHub_ClosedDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponentGitHub_ClosedInsert;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponentJira_ClosedDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponentJira_ClosedInsert;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseEvents_ImmutableDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseEvents_ImmutableUpdate;");
            migrationBuilder.DropTable(
                name: "ReleaseEvents");
        }
    }
}
