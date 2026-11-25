using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubSyncJobDurability : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CurrentOperation",
                table: "GitHubSyncRuns",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<long>(
                name: "CurrentRepositoryId",
                table: "GitHubSyncRuns",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastProgressAtUtc",
                table: "GitHubSyncRuns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RateLimitResetAtUtc",
                table: "GitHubSyncRuns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "RepositoriesCancelled",
                table: "GitHubSyncRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RepositoriesInProgress",
                table: "GitHubSyncRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RepositoriesPending",
                table: "GitHubSyncRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RepositoriesSkipped",
                table: "GitHubSyncRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "GitHubSyncJobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Mode = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    ScopeJson = table.Column<string>(type: "TEXT", maxLength: 8192, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    RequestedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CancellationRequestedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    RunId = table.Column<Guid>(type: "TEXT", nullable: true),
                    RepositoriesDiscovered = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesPending = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesSucceeded = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesFailed = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesSkipped = table.Column<int>(type: "INTEGER", nullable: false),
                    RepositoriesCancelled = table.Column<int>(type: "INTEGER", nullable: false),
                    HttpRequestCount = table.Column<int>(type: "INTEGER", nullable: false),
                    LastProgressAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RateLimitResetAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    CurrentRepositoryId = table.Column<long>(type: "INTEGER", nullable: true),
                    CurrentOperation = table.Column<string>(type: "TEXT", maxLength: 80, nullable: true),
                    SafeMessage = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubSyncJobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GitHubSyncJobs_GitHubInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "GitHubInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GitHubSyncJobs_GitHubSyncRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "GitHubSyncRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncJobs_InstallationId",
                table: "GitHubSyncJobs",
                column: "InstallationId",
                unique: true,
                filter: "\"State\" IN (0, 1, 2)");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncJobs_InstallationId_IdempotencyKey",
                table: "GitHubSyncJobs",
                columns: new[] { "InstallationId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncJobs_InstallationId_RequestedAtUtc",
                table: "GitHubSyncJobs",
                columns: new[] { "InstallationId", "RequestedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncJobs_RunId",
                table: "GitHubSyncJobs",
                column: "RunId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GitHubSyncJobs");

            migrationBuilder.DropColumn(
                name: "CurrentOperation",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "CurrentRepositoryId",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "LastProgressAtUtc",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "RateLimitResetAtUtc",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "RepositoriesCancelled",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "RepositoriesInProgress",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "RepositoriesPending",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "RepositoriesSkipped",
                table: "GitHubSyncRuns");
        }
    }
}
