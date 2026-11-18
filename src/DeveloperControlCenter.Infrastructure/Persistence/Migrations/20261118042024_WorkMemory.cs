using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class WorkMemory : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "WorkSessions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ProjectNameSnapshot = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    CreationKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    CreationPayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    EndedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSessions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkSessions_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "Checkpoints",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    WorkSessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Sequence = table.Column<int>(type: "INTEGER", nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Checkpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Checkpoints_WorkSessions_WorkSessionId",
                        column: x => x.WorkSessionId,
                        principalTable: "WorkSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkSessionRepositories",
                columns: table => new
                {
                    WorkSessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSessionRepositories", x => new { x.WorkSessionId, x.RepositoryId });
                    table.ForeignKey(
                        name: "FK_WorkSessionRepositories_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_WorkSessionRepositories_WorkSessions_WorkSessionId",
                        column: x => x.WorkSessionId,
                        principalTable: "WorkSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "CheckpointRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CheckpointId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Revision = table.Column<int>(type: "INTEGER", nullable: false),
                    FormatVersion = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    ContentMarkdown = table.Column<string>(type: "TEXT", maxLength: 65536, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CheckpointRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_CheckpointRevisions_Checkpoints_CheckpointId",
                        column: x => x.CheckpointId,
                        principalTable: "Checkpoints",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkDecisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CheckpointRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    Rationale = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkDecisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkDecisions_CheckpointRevisions_CheckpointRevisionId",
                        column: x => x.CheckpointRevisionId,
                        principalTable: "CheckpointRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkEvidence",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CheckpointRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    Label = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: true),
                    RelativePath = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    Value = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkEvidence", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkEvidence_CheckpointRevisions_CheckpointRevisionId",
                        column: x => x.CheckpointRevisionId,
                        principalTable: "CheckpointRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WorkEvidence_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "WorkPendingItems",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    CheckpointRevisionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Priority = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkPendingItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_WorkPendingItems_CheckpointRevisions_CheckpointRevisionId",
                        column: x => x.CheckpointRevisionId,
                        principalTable: "CheckpointRevisions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CheckpointRevisions_CheckpointId_Revision",
                table: "CheckpointRevisions",
                columns: new[] { "CheckpointId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Checkpoints_WorkSessionId_IdempotencyKey",
                table: "Checkpoints",
                columns: new[] { "WorkSessionId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Checkpoints_WorkSessionId_Sequence",
                table: "Checkpoints",
                columns: new[] { "WorkSessionId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkDecisions_CheckpointRevisionId",
                table: "WorkDecisions",
                column: "CheckpointRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkEvidence_CheckpointRevisionId",
                table: "WorkEvidence",
                column: "CheckpointRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkEvidence_RepositoryId",
                table: "WorkEvidence",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkPendingItems_CheckpointRevisionId",
                table: "WorkPendingItems",
                column: "CheckpointRevisionId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessionRepositories_RepositoryId",
                table: "WorkSessionRepositories",
                column: "RepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessions_CreationKey",
                table: "WorkSessions",
                column: "CreationKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessions_ProjectId_StartedAtUtc",
                table: "WorkSessions",
                columns: new[] { "ProjectId", "StartedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessions_Status_UpdatedAtUtc",
                table: "WorkSessions",
                columns: new[] { "Status", "UpdatedAtUtc" });

            migrationBuilder.Sql("CREATE TRIGGER TR_CheckpointRevisions_NoUpdate BEFORE UPDATE ON CheckpointRevisions BEGIN SELECT RAISE(ABORT, 'Checkpoint revisions are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_CheckpointRevisions_NoDelete BEFORE DELETE ON CheckpointRevisions BEGIN SELECT RAISE(ABORT, 'Checkpoint revisions are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_WorkDecisions_NoUpdate BEFORE UPDATE ON WorkDecisions BEGIN SELECT RAISE(ABORT, 'Checkpoint revision details are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_WorkDecisions_NoDelete BEFORE DELETE ON WorkDecisions BEGIN SELECT RAISE(ABORT, 'Checkpoint revision details are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_WorkPendingItems_NoUpdate BEFORE UPDATE ON WorkPendingItems BEGIN SELECT RAISE(ABORT, 'Checkpoint revision details are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_WorkPendingItems_NoDelete BEFORE DELETE ON WorkPendingItems BEGIN SELECT RAISE(ABORT, 'Checkpoint revision details are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_WorkEvidence_NoUpdate BEFORE UPDATE ON WorkEvidence BEGIN SELECT RAISE(ABORT, 'Checkpoint revision details are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_WorkEvidence_NoDelete BEFORE DELETE ON WorkEvidence BEGIN SELECT RAISE(ABORT, 'Checkpoint revision details are immutable'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "WorkDecisions");

            migrationBuilder.DropTable(
                name: "WorkEvidence");

            migrationBuilder.DropTable(
                name: "WorkPendingItems");

            migrationBuilder.DropTable(
                name: "WorkSessionRepositories");

            migrationBuilder.DropTable(
                name: "CheckpointRevisions");

            migrationBuilder.DropTable(
                name: "Checkpoints");

            migrationBuilder.DropTable(
                name: "WorkSessions");
        }
    }
}
