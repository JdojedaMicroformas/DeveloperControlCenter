using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubSelectiveRecovery : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Mode",
                table: "GitHubSyncRuns",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<string>(
                name: "TargetRepositoryIdsJson",
                table: "GitHubSyncRuns",
                type: "TEXT",
                maxLength: 8192,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastSuccessfulSyncAtUtc",
                table: "GitHubRepositories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.Sql("""
                UPDATE "GitHubRepositories"
                SET "LastError" = 'La aplicación se cerró antes de completar esta sincronización; revisa qué repositorios siguen stale.',
                    "LastErrorAtUtc" = strftime('%Y-%m-%dT%H:%M:%fZ', 'now')
                WHERE EXISTS (
                    SELECT 1 FROM "GitHubSyncRuns" run
                    WHERE run."InstallationId" = "GitHubRepositories"."InstallationId"
                      AND run."State" = 0
                      AND (run."Mode" = 0 OR EXISTS (
                          SELECT 1 FROM json_each(run."TargetRepositoryIdsJson") target
                          WHERE CAST(target.value AS INTEGER) = "GitHubRepositories"."GitHubId")));

                UPDATE "GitHubItems"
                SET "IsStale" = 1
                WHERE EXISTS (
                    SELECT 1 FROM "GitHubRepositories" repository
                    WHERE repository."GitHubId" = "GitHubItems"."GitHubRepositoryId"
                      AND EXISTS (
                          SELECT 1 FROM "GitHubSyncRuns" run
                          WHERE run."InstallationId" = repository."InstallationId"
                            AND run."State" = 0
                            AND (run."Mode" = 0 OR EXISTS (
                                SELECT 1 FROM json_each(run."TargetRepositoryIdsJson") target
                                WHERE CAST(target.value AS INTEGER) = repository."GitHubId"))));

                UPDATE "GitHubSyncRuns"
                SET "State" = 5,
                    "CompletedAtUtc" = strftime('%Y-%m-%dT%H:%M:%fZ', 'now'),
                    "DurationMilliseconds" = MAX(0, CAST(strftime('%s', 'now') AS INTEGER) * 1000 - "StartedAtUtc"),
                    "SafeMessage" = 'La aplicación se cerró antes de completar esta sincronización; revisa qué repositorios siguen stale.'
                WHERE "State" = 0;
                """);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncRuns_InstallationId",
                table: "GitHubSyncRuns",
                column: "InstallationId",
                unique: true,
                filter: "\"State\" = 0");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GitHubSyncRuns_InstallationId",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "Mode",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "TargetRepositoryIdsJson",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "LastSuccessfulSyncAtUtc",
                table: "GitHubRepositories");
        }
    }
}
