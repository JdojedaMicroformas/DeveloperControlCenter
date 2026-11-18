using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class JiraIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "JiraInstances",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 120, nullable: false),
                    SiteUrl = table.Column<string>(type: "TEXT", maxLength: 512, nullable: false),
                    AuthenticationMode = table.Column<int>(type: "INTEGER", nullable: false),
                    CloudId = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    AccountEmail = table.Column<string>(type: "TEXT", maxLength: 320, nullable: true),
                    JiraAccountId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    JiraDisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    LastTestedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastSuccessfulSyncAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastFullSyncAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    NextSyncAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JiraInstances", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "JiraProjects",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraInstanceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ExternalProjectId = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ProjectKey = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false, collation: "NOCASE"),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    SyncedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JiraProjects", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JiraProjects_JiraInstances_JiraInstanceId",
                        column: x => x.JiraInstanceId,
                        principalTable: "JiraInstances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "JiraIssues",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraInstanceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraProjectId = table.Column<Guid>(type: "TEXT", nullable: true),
                    ExternalIssueId = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    IssueKey = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false, collation: "NOCASE"),
                    Summary = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    DescriptionText = table.Column<string>(type: "TEXT", maxLength: 16000, nullable: true),
                    StatusName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    IssueTypeName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    AssigneeAccountId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    AssigneeDisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    ReporterAccountId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    ReporterDisplayName = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    JiraUpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    SyncedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastObservedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    IsStale = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsAssignedToCurrentUser = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsReportedByCurrentUser = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JiraIssues", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JiraIssues_JiraInstances_JiraInstanceId",
                        column: x => x.JiraInstanceId,
                        principalTable: "JiraInstances",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_JiraIssues_JiraProjects_JiraProjectId",
                        column: x => x.JiraProjectId,
                        principalTable: "JiraProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "ProjectJiraProjects",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraProjectId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectJiraProjects", x => new { x.ProjectId, x.JiraProjectId });
                    table.ForeignKey(
                        name: "FK_ProjectJiraProjects_JiraProjects_JiraProjectId",
                        column: x => x.JiraProjectId,
                        principalTable: "JiraProjects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectJiraProjects_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ProjectJiraIssues",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraIssueId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectJiraIssues", x => new { x.ProjectId, x.JiraIssueId });
                    table.ForeignKey(
                        name: "FK_ProjectJiraIssues_JiraIssues_JiraIssueId",
                        column: x => x.JiraIssueId,
                        principalTable: "JiraIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectJiraIssues_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RepositoryJiraIssues",
                columns: table => new
                {
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraIssueId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepositoryJiraIssues", x => new { x.RepositoryId, x.JiraIssueId });
                    table.ForeignKey(
                        name: "FK_RepositoryJiraIssues_JiraIssues_JiraIssueId",
                        column: x => x.JiraIssueId,
                        principalTable: "JiraIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RepositoryJiraIssues_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "WorkSessionJiraIssues",
                columns: table => new
                {
                    WorkSessionId = table.Column<Guid>(type: "TEXT", nullable: false),
                    JiraIssueId = table.Column<Guid>(type: "TEXT", nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_WorkSessionJiraIssues", x => new { x.WorkSessionId, x.JiraIssueId });
                    table.ForeignKey(
                        name: "FK_WorkSessionJiraIssues_JiraIssues_JiraIssueId",
                        column: x => x.JiraIssueId,
                        principalTable: "JiraIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_WorkSessionJiraIssues_WorkSessions_WorkSessionId",
                        column: x => x.WorkSessionId,
                        principalTable: "WorkSessions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JiraInstances_SiteUrl_AuthenticationMode_CloudId",
                table: "JiraInstances",
                columns: new[] { "SiteUrl", "AuthenticationMode", "CloudId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JiraIssues_JiraInstanceId_ExternalIssueId",
                table: "JiraIssues",
                columns: new[] { "JiraInstanceId", "ExternalIssueId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JiraIssues_JiraInstanceId_IssueKey",
                table: "JiraIssues",
                columns: new[] { "JiraInstanceId", "IssueKey" });

            migrationBuilder.CreateIndex(
                name: "IX_JiraIssues_JiraProjectId",
                table: "JiraIssues",
                column: "JiraProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_JiraProjects_JiraInstanceId_ExternalProjectId",
                table: "JiraProjects",
                columns: new[] { "JiraInstanceId", "ExternalProjectId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectJiraIssues_JiraIssueId",
                table: "ProjectJiraIssues",
                column: "JiraIssueId");

            migrationBuilder.CreateIndex(
                name: "IX_ProjectJiraProjects_JiraProjectId",
                table: "ProjectJiraProjects",
                column: "JiraProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_RepositoryJiraIssues_JiraIssueId",
                table: "RepositoryJiraIssues",
                column: "JiraIssueId");

            migrationBuilder.CreateIndex(
                name: "IX_WorkSessionJiraIssues_JiraIssueId",
                table: "WorkSessionJiraIssues",
                column: "JiraIssueId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ProjectJiraIssues");

            migrationBuilder.DropTable(
                name: "ProjectJiraProjects");

            migrationBuilder.DropTable(
                name: "RepositoryJiraIssues");

            migrationBuilder.DropTable(
                name: "WorkSessionJiraIssues");

            migrationBuilder.DropTable(
                name: "JiraIssues");

            migrationBuilder.DropTable(
                name: "JiraProjects");

            migrationBuilder.DropTable(
                name: "JiraInstances");
        }
    }
}
