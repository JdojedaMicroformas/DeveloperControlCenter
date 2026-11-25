using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubRepositoryMonitoring : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "ScopeProjectId",
                table: "GitHubSyncRuns",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "HtmlUrl",
                table: "GitHubRepositories",
                type: "TEXT",
                maxLength: 2048,
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsArchived",
                table: "GitHubRepositories",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "IsAvailableInInstallation",
                table: "GitHubRepositories",
                type: "INTEGER",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "IsMonitored",
                table: "GitHubRepositories",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "LastDiscoveredAtUtc",
                table: "GitHubRepositories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemoteCreatedAtUtc",
                table: "GitHubRepositories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "RemotePushedAtUtc",
                table: "GitHubRepositories",
                type: "TEXT",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubSyncRuns_ScopeProjectId",
                table: "GitHubSyncRuns",
                column: "ScopeProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubRepositories_InstallationId_IsMonitored_IsAvailableInInstallation",
                table: "GitHubRepositories",
                columns: new[] { "InstallationId", "IsMonitored", "IsAvailableInInstallation" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_GitHubSyncRuns_ScopeProjectId",
                table: "GitHubSyncRuns");

            migrationBuilder.DropIndex(
                name: "IX_GitHubRepositories_InstallationId_IsMonitored_IsAvailableInInstallation",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "ScopeProjectId",
                table: "GitHubSyncRuns");

            migrationBuilder.DropColumn(
                name: "HtmlUrl",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "IsArchived",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "IsAvailableInInstallation",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "IsMonitored",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "LastDiscoveredAtUtc",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "RemoteCreatedAtUtc",
                table: "GitHubRepositories");

            migrationBuilder.DropColumn(
                name: "RemotePushedAtUtc",
                table: "GitHubRepositories");
        }
    }
}
