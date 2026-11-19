using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class DeploymentControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "DeploymentEnvironments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false, collation: "NOCASE"),
                    SortOrder = table.Column<int>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentEnvironments", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeploymentEnvironments_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectComponents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectComponents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ProjectComponents_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Releases",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    CreationIdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    CreationPayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ClosedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Releases", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Releases_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectComponentRepositories",
                columns: table => new
                {
                    ComponentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectComponentRepositories", x => new { x.ComponentId, x.RepositoryId });
                    table.ForeignKey(
                        name: "FK_ProjectComponentRepositories_ProjectComponents_ComponentId",
                        column: x => x.ComponentId,
                        principalTable: "ProjectComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ProjectComponentRepositories_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseComponents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectComponentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ComponentNameSnapshot = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    ComponentKindSnapshot = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceCommitSha = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ArtifactVersion = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ArtifactHashSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ArtifactIdentifier = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseComponents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReleaseComponents_ProjectComponents_ProjectComponentId",
                        column: x => x.ProjectComponentId,
                        principalTable: "ProjectComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseComponents_Releases_ReleaseId",
                        column: x => x.ReleaseId,
                        principalTable: "Releases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeploymentAttempts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseComponentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvironmentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseNameSnapshot = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    ComponentNameSnapshot = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    EnvironmentNameSnapshot = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    RollbackSourceDeploymentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SourceCommitSha = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ArtifactVersion = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ArtifactHashSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ArtifactIdentifier = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    CreationIdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    CreationPayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ResponsiblePerson = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    DeclaredStatus = table.Column<int>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EndedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeploymentAttempts_DeploymentAttempts_RollbackSourceDeploymentId",
                        column: x => x.RollbackSourceDeploymentId,
                        principalTable: "DeploymentAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentAttempts_DeploymentEnvironments_EnvironmentId",
                        column: x => x.EnvironmentId,
                        principalTable: "DeploymentEnvironments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentAttempts_ReleaseComponents_ReleaseComponentId",
                        column: x => x.ReleaseComponentId,
                        principalTable: "ReleaseComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseComponentGitHubItems",
                columns: table => new
                {
                    ReleaseComponentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GitHubItemId = table.Column<long>(type: "INTEGER", nullable: false),
                    ExternalKeySnapshot = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseComponentGitHubItems", x => new { x.ReleaseComponentId, x.GitHubItemId });
                    table.ForeignKey(
                        name: "FK_ReleaseComponentGitHubItems_GitHubItems_GitHubItemId",
                        column: x => x.GitHubItemId,
                        principalTable: "GitHubItems",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseComponentGitHubItems_ReleaseComponents_ReleaseComponentId",
                        column: x => x.ReleaseComponentId,
                        principalTable: "ReleaseComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseComponentJiraIssues",
                columns: table => new
                {
                    ReleaseComponentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraIssueId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IssueKeySnapshot = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseComponentJiraIssues", x => new { x.ReleaseComponentId, x.JiraIssueId });
                    table.ForeignKey(
                        name: "FK_ReleaseComponentJiraIssues_JiraIssues_JiraIssueId",
                        column: x => x.JiraIssueId,
                        principalTable: "JiraIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseComponentJiraIssues_ReleaseComponents_ReleaseComponentId",
                        column: x => x.ReleaseComponentId,
                        principalTable: "ReleaseComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeploymentEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DeploymentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 110, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    DeclaredStatus = table.Column<int>(type: "INTEGER", nullable: true),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Message = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeploymentEvents_DeploymentAttempts_DeploymentId",
                        column: x => x.DeploymentId,
                        principalTable: "DeploymentAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeploymentEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DeploymentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Value = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: true),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    AddedBy = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    AddedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentEvidence", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeploymentEvidence_DeploymentAttempts_DeploymentId",
                        column: x => x.DeploymentId,
                        principalTable: "DeploymentAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentEvidence_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeploymentVerifications",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    DeploymentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Outcome = table.Column<int>(type: "INTEGER", nullable: false),
                    VerifiedBy = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    ObservedArtifactVersion = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ObservedArtifactHashSha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    ObservedArtifactIdentifier = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    VerifiedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentVerifications", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeploymentVerifications_DeploymentAttempts_DeploymentId",
                        column: x => x.DeploymentId,
                        principalTable: "DeploymentAttempts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "DeploymentVerificationEvidence",
                columns: table => new
                {
                    VerificationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EvidenceId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeploymentVerificationEvidence", x => new { x.VerificationId, x.EvidenceId });
                    table.ForeignKey(
                        name: "FK_DeploymentVerificationEvidence_DeploymentEvidence_EvidenceId",
                        column: x => x.EvidenceId,
                        principalTable: "DeploymentEvidence",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_DeploymentVerificationEvidence_DeploymentVerifications_VerificationId",
                        column: x => x.VerificationId,
                        principalTable: "DeploymentVerifications",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentAttempts_CreationIdempotencyKey",
                table: "DeploymentAttempts",
                column: "CreationIdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentAttempts_EnvironmentId",
                table: "DeploymentAttempts",
                column: "EnvironmentId");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentAttempts_ReleaseComponentId_EnvironmentId_CreatedAtUtc",
                table: "DeploymentAttempts",
                columns: new[] { "ReleaseComponentId", "EnvironmentId", "CreatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentAttempts_RollbackSourceDeploymentId",
                table: "DeploymentAttempts",
                column: "RollbackSourceDeploymentId");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentEnvironments_ProjectId_Code",
                table: "DeploymentEnvironments",
                columns: new[] { "ProjectId", "Code" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentEvents_DeploymentId_IdempotencyKey",
                table: "DeploymentEvents",
                columns: new[] { "DeploymentId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentEvidence_DeploymentId_IdempotencyKey",
                table: "DeploymentEvidence",
                columns: new[] { "DeploymentId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentEvidence_RepositoryId",
                table: "DeploymentEvidence",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentVerificationEvidence_EvidenceId",
                table: "DeploymentVerificationEvidence",
                column: "EvidenceId");

            migrationBuilder.CreateIndex(
                name: "IX_DeploymentVerifications_DeploymentId_IdempotencyKey",
                table: "DeploymentVerifications",
                columns: new[] { "DeploymentId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectComponentRepositories_RepositoryId",
                table: "ProjectComponentRepositories",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectComponents_ProjectId_Name",
                table: "ProjectComponents",
                columns: new[] { "ProjectId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseComponentGitHubItems_GitHubItemId",
                table: "ReleaseComponentGitHubItems",
                column: "GitHubItemId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseComponentJiraIssues_JiraIssueId",
                table: "ReleaseComponentJiraIssues",
                column: "JiraIssueId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseComponents_ProjectComponentId",
                table: "ReleaseComponents",
                column: "ProjectComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseComponents_ReleaseId_ProjectComponentId",
                table: "ReleaseComponents",
                columns: new[] { "ReleaseId", "ProjectComponentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Releases_CreationIdempotencyKey",
                table: "Releases",
                column: "CreationIdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Releases_ProjectId_CreatedAtUtc",
                table: "Releases",
                columns: new[] { "ProjectId", "CreatedAtUtc" });

            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentEvents_ImmutableUpdate BEFORE UPDATE ON DeploymentEvents BEGIN SELECT RAISE(ABORT, 'Deployment events are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentEvents_ImmutableDelete BEFORE DELETE ON DeploymentEvents BEGIN SELECT RAISE(ABORT, 'Deployment events are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentEvidence_ImmutableUpdate BEFORE UPDATE ON DeploymentEvidence BEGIN SELECT RAISE(ABORT, 'Deployment evidence is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentEvidence_ImmutableDelete BEFORE DELETE ON DeploymentEvidence BEGIN SELECT RAISE(ABORT, 'Deployment evidence is append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentVerifications_ImmutableUpdate BEFORE UPDATE ON DeploymentVerifications BEGIN SELECT RAISE(ABORT, 'Deployment verifications are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentVerifications_ImmutableDelete BEFORE DELETE ON DeploymentVerifications BEGIN SELECT RAISE(ABORT, 'Deployment verifications are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentVerificationEvidence_ImmutableUpdate BEFORE UPDATE ON DeploymentVerificationEvidence BEGIN SELECT RAISE(ABORT, 'Verification evidence links are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentVerificationEvidence_ImmutableDelete BEFORE DELETE ON DeploymentVerificationEvidence BEGIN SELECT RAISE(ABORT, 'Verification evidence links are append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_DeploymentAttempts_ImmutableDelete BEFORE DELETE ON DeploymentAttempts BEGIN SELECT RAISE(ABORT, 'Deployment attempts cannot be deleted'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_Releases_ClosedImmutable BEFORE UPDATE ON Releases WHEN OLD.Status = 2 BEGIN SELECT RAISE(ABORT, 'Closed releases are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_Releases_NoDelete BEFORE DELETE ON Releases BEGIN SELECT RAISE(ABORT, 'Releases cannot be deleted'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponents_ClosedInsert BEFORE INSERT ON ReleaseComponents WHEN (SELECT Status FROM Releases WHERE Id = NEW.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponents_ClosedUpdate BEFORE UPDATE ON ReleaseComponents WHEN (SELECT Status FROM Releases WHERE Id = OLD.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseComponents_ClosedDelete BEFORE DELETE ON ReleaseComponents WHEN (SELECT Status FROM Releases WHERE Id = OLD.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release contents are immutable'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponents_ClosedDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponents_ClosedUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseComponents_ClosedInsert;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_Releases_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_Releases_ClosedImmutable;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentAttempts_ImmutableDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentVerificationEvidence_ImmutableDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentVerificationEvidence_ImmutableUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentVerifications_ImmutableDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentVerifications_ImmutableUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentEvidence_ImmutableDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentEvidence_ImmutableUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentEvents_ImmutableDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_DeploymentEvents_ImmutableUpdate;");
            migrationBuilder.DropTable(
                name: "DeploymentEvents");

            migrationBuilder.DropTable(
                name: "DeploymentVerificationEvidence");

            migrationBuilder.DropTable(
                name: "ProjectComponentRepositories");

            migrationBuilder.DropTable(
                name: "ReleaseComponentGitHubItems");

            migrationBuilder.DropTable(
                name: "ReleaseComponentJiraIssues");

            migrationBuilder.DropTable(
                name: "DeploymentEvidence");

            migrationBuilder.DropTable(
                name: "DeploymentVerifications");

            migrationBuilder.DropTable(
                name: "DeploymentAttempts");

            migrationBuilder.DropTable(
                name: "DeploymentEnvironments");

            migrationBuilder.DropTable(
                name: "ReleaseComponents");

            migrationBuilder.DropTable(
                name: "ProjectComponents");

            migrationBuilder.DropTable(
                name: "Releases");
        }
    }
}
