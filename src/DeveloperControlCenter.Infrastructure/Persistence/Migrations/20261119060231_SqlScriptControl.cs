using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SqlScriptControl : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SqlScripts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectComponentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ScriptKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false, collation: "NOCASE"),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    CreationIdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    CreationPayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SqlScripts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SqlScripts_ProjectComponents_ProjectComponentId",
                        column: x => x.ProjectComponentId,
                        principalTable: "ProjectComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SqlScripts_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SqlScriptRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SqlScriptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Sha256 = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    ByteLength = table.Column<long>(type: "INTEGER", nullable: false),
                    EncodingName = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    SourcePathSnapshot = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    RecordedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SqlScriptRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SqlScriptRevisions_SqlScripts_SqlScriptId",
                        column: x => x.SqlScriptId,
                        principalTable: "SqlScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseSqlScripts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SqlScriptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    SqlScriptRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectComponentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ScriptNameSnapshot = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SourcePathSnapshot = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Sha256Snapshot = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Order = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseSqlScripts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReleaseSqlScripts_ProjectComponents_ProjectComponentId",
                        column: x => x.ProjectComponentId,
                        principalTable: "ProjectComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseSqlScripts_Releases_ReleaseId",
                        column: x => x.ReleaseId,
                        principalTable: "Releases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseSqlScripts_SqlScriptRevisions_SqlScriptRevisionId",
                        column: x => x.SqlScriptRevisionId,
                        principalTable: "SqlScriptRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseSqlScripts_SqlScripts_SqlScriptId",
                        column: x => x.SqlScriptId,
                        principalTable: "SqlScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SqlScriptRepositories",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SqlScriptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false, collation: "NOCASE"),
                    CurrentRevisionId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SourceState = table.Column<int>(type: "INTEGER", nullable: false),
                    LastScannedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastScanMessage = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SqlScriptRepositories", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SqlScriptRepositories_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SqlScriptRepositories_SqlScriptRevisions_CurrentRevisionId",
                        column: x => x.CurrentRevisionId,
                        principalTable: "SqlScriptRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SqlScriptRepositories_SqlScripts_SqlScriptId",
                        column: x => x.SqlScriptId,
                        principalTable: "SqlScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseSqlScriptDependencies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseSqlScriptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    PrerequisiteReleaseSqlScriptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseSqlScriptDependencies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReleaseSqlScriptDependencies_ReleaseSqlScripts_PrerequisiteReleaseSqlScriptId",
                        column: x => x.PrerequisiteReleaseSqlScriptId,
                        principalTable: "ReleaseSqlScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseSqlScriptDependencies_ReleaseSqlScripts_ReleaseSqlScriptId",
                        column: x => x.ReleaseSqlScriptId,
                        principalTable: "ReleaseSqlScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SqlScriptExecutions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseSqlScriptId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvironmentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SqlScriptExecutions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SqlScriptExecutions_DeploymentEnvironments_EnvironmentId",
                        column: x => x.EnvironmentId,
                        principalTable: "DeploymentEnvironments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SqlScriptExecutions_ReleaseSqlScripts_ReleaseSqlScriptId",
                        column: x => x.ReleaseSqlScriptId,
                        principalTable: "ReleaseSqlScripts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SqlScriptExecutionEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SqlScriptExecutionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Justification = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    DeclaredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SqlScriptExecutionEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SqlScriptExecutionEvents_SqlScriptExecutions_SqlScriptExecutionId",
                        column: x => x.SqlScriptExecutionId,
                        principalTable: "SqlScriptExecutions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SqlScriptExecutionEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SqlScriptExecutionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Value = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: true),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    AddedBy = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    DeclaredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CapturedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SqlScriptExecutionEvidence", x => x.Id);
                    table.ForeignKey(
                        name: "FK_SqlScriptExecutionEvidence_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_SqlScriptExecutionEvidence_SqlScriptExecutions_SqlScriptExecutionId",
                        column: x => x.SqlScriptExecutionId,
                        principalTable: "SqlScriptExecutions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScriptDependencies_PrerequisiteReleaseSqlScriptId",
                table: "ReleaseSqlScriptDependencies",
                column: "PrerequisiteReleaseSqlScriptId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScriptDependencies_ReleaseSqlScriptId_PrerequisiteReleaseSqlScriptId",
                table: "ReleaseSqlScriptDependencies",
                columns: new[] { "ReleaseSqlScriptId", "PrerequisiteReleaseSqlScriptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScripts_ProjectComponentId",
                table: "ReleaseSqlScripts",
                column: "ProjectComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScripts_ReleaseId_Order",
                table: "ReleaseSqlScripts",
                columns: new[] { "ReleaseId", "Order" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScripts_ReleaseId_SqlScriptId",
                table: "ReleaseSqlScripts",
                columns: new[] { "ReleaseId", "SqlScriptId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScripts_SqlScriptId",
                table: "ReleaseSqlScripts",
                column: "SqlScriptId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScripts_SqlScriptRevisionId",
                table: "ReleaseSqlScripts",
                column: "SqlScriptRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutionEvents_SqlScriptExecutionId_CapturedAtUtc",
                table: "SqlScriptExecutionEvents",
                columns: new[] { "SqlScriptExecutionId", "CapturedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutionEvents_SqlScriptExecutionId_IdempotencyKey",
                table: "SqlScriptExecutionEvents",
                columns: new[] { "SqlScriptExecutionId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutionEvidence_RepositoryId",
                table: "SqlScriptExecutionEvidence",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutionEvidence_SqlScriptExecutionId_IdempotencyKey",
                table: "SqlScriptExecutionEvidence",
                columns: new[] { "SqlScriptExecutionId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutions_EnvironmentId",
                table: "SqlScriptExecutions",
                column: "EnvironmentId");

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutions_ReleaseSqlScriptId_EnvironmentId_IdempotencyKey",
                table: "SqlScriptExecutions",
                columns: new[] { "ReleaseSqlScriptId", "EnvironmentId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptRepositories_CurrentRevisionId",
                table: "SqlScriptRepositories",
                column: "CurrentRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptRepositories_RepositoryId",
                table: "SqlScriptRepositories",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptRepositories_SqlScriptId_RepositoryId_RelativePath",
                table: "SqlScriptRepositories",
                columns: new[] { "SqlScriptId", "RepositoryId", "RelativePath" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptRevisions_SqlScriptId_Sha256",
                table: "SqlScriptRevisions",
                columns: new[] { "SqlScriptId", "Sha256" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScripts_CreationIdempotencyKey",
                table: "SqlScripts",
                column: "CreationIdempotencyKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScripts_ProjectComponentId",
                table: "SqlScripts",
                column: "ProjectComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_SqlScripts_ProjectId_ScriptKey",
                table: "SqlScripts",
                columns: new[] { "ProjectId", "ScriptKey" },
                unique: true);

            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptRevisions_NoUpdate BEFORE UPDATE ON SqlScriptRevisions BEGIN SELECT RAISE(ABORT, 'SQL script revisions are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptRevisions_NoDelete BEFORE DELETE ON SqlScriptRevisions BEGIN SELECT RAISE(ABORT, 'SQL script revisions are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvents_NoUpdate BEFORE UPDATE ON SqlScriptExecutionEvents BEGIN SELECT RAISE(ABORT, 'SQL script execution events are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvents_NoDelete BEFORE DELETE ON SqlScriptExecutionEvents BEGIN SELECT RAISE(ABORT, 'SQL script execution events are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvidence_NoUpdate BEFORE UPDATE ON SqlScriptExecutionEvidence BEGIN SELECT RAISE(ABORT, 'SQL script execution evidence is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvidence_NoDelete BEFORE DELETE ON SqlScriptExecutionEvidence BEGIN SELECT RAISE(ABORT, 'SQL script execution evidence is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScripts_NoInsertClosed BEFORE INSERT ON ReleaseSqlScripts WHEN (SELECT Status FROM Releases WHERE Id = NEW.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL composition is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScripts_NoUpdateClosed BEFORE UPDATE ON ReleaseSqlScripts WHEN (SELECT Status FROM Releases WHERE Id = OLD.ReleaseId) = 2 OR (SELECT Status FROM Releases WHERE Id = NEW.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL composition is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScripts_NoDeleteClosed BEFORE DELETE ON ReleaseSqlScripts WHEN (SELECT Status FROM Releases WHERE Id = OLD.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL composition is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScriptDependencies_NoInsertClosed BEFORE INSERT ON ReleaseSqlScriptDependencies WHEN (SELECT r.Status FROM Releases r JOIN ReleaseSqlScripts s ON s.ReleaseId = r.Id WHERE s.Id = NEW.ReleaseSqlScriptId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL dependencies are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScriptDependencies_NoUpdateClosed BEFORE UPDATE ON ReleaseSqlScriptDependencies WHEN (SELECT r.Status FROM Releases r JOIN ReleaseSqlScripts s ON s.ReleaseId = r.Id WHERE s.Id = OLD.ReleaseSqlScriptId) = 2 OR (SELECT r.Status FROM Releases r JOIN ReleaseSqlScripts s ON s.ReleaseId = r.Id WHERE s.Id = NEW.ReleaseSqlScriptId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL dependencies are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScriptDependencies_NoDeleteClosed BEFORE DELETE ON ReleaseSqlScriptDependencies WHEN (SELECT r.Status FROM Releases r JOIN ReleaseSqlScripts s ON s.ReleaseId = r.Id WHERE s.Id = OLD.ReleaseSqlScriptId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL dependencies are immutable'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScriptDependencies_NoDeleteClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScriptDependencies_NoUpdateClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScriptDependencies_NoInsertClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScripts_NoDeleteClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScripts_NoUpdateClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScripts_NoInsertClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvidence_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvidence_NoUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvents_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvents_NoUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptRevisions_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptRevisions_NoUpdate;");
            migrationBuilder.DropTable(
                name: "ReleaseSqlScriptDependencies");

            migrationBuilder.DropTable(
                name: "SqlScriptExecutionEvents");

            migrationBuilder.DropTable(
                name: "SqlScriptExecutionEvidence");

            migrationBuilder.DropTable(
                name: "SqlScriptRepositories");

            migrationBuilder.DropTable(
                name: "SqlScriptExecutions");

            migrationBuilder.DropTable(
                name: "ReleaseSqlScripts");

            migrationBuilder.DropTable(
                name: "SqlScriptRevisions");

            migrationBuilder.DropTable(
                name: "SqlScripts");
        }
    }
}
