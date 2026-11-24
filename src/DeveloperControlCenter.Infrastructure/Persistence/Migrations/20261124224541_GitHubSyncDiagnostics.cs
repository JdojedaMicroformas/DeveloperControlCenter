using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubSyncDiagnostics : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GitHubSyncRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    CorrelationId = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    StartedAtUtc = table.Column<long>(type: "INTEGER", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    DurationMilliseconds = table.Column<long>(type: "INTEGER", nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesDiscovered = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesSucceeded = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesFailed = table.Column<int>(type: "INTEGER", nullable: false),
                    ItemsProcessed = table.Column<int>(type: "INTEGER", nullable: false),
                    HttpRequestCount = table.Column<int>(type: "INTEGER", nullable: false),
                    SafeMessage = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubSyncRuns", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GitHubSyncRuns_GitHubInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "GitHubInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GitHubSyncOperationResults",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    RunId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GitHubRepositoryId = table.Column<long>(type: "INTEGER", nullable: true),
                    Operation = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    HttpMethod = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    RequestCount = table.Column<int>(type: "INTEGER", nullable: false),
                    RetryCount = table.Column<int>(type: "INTEGER", nullable: false),
                    DurationMilliseconds = table.Column<long>(type: "INTEGER", nullable: false),
                    Result = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    HttpStatusCode = table.Column<int>(type: "INTEGER", nullable: true),
                    ErrorCategory = table.Column<int>(type: "INTEGER", nullable: true),
                    SafeMessage = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    GitHubRequestId = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    RateLimitLimit = table.Column<long>(type: "INTEGER", nullable: true),
                    RateLimitRemaining = table.Column<long>(type: "INTEGER", nullable: true),
                    RateLimitResetAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RateLimitUsed = table.Column<long>(type: "INTEGER", nullable: true),
                    RateLimitResource = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    RetryAfterSeconds = table.Column<int>(type: "INTEGER", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubSyncOperationResults", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GitHubSyncOperationResults_GitHubSyncRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "GitHubSyncRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncOperationResults_RunId_GitHubRepositoryId_Operation",
                table: "GitHubSyncOperationResults",
                columns: new[] { "RunId", "GitHubRepositoryId", "Operation" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncRuns_InstallationId_StartedAtUtc",
                table: "GitHubSyncRuns",
                columns: new[] { "InstallationId", "StartedAtUtc" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GitHubSyncOperationResults");

            migrationBuilder.DropTable(
                name: "GitHubSyncRuns");
        }
    }
}
