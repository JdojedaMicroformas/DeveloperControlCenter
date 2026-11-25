using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubSyncJobProgressDetails : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FailureKind",
                table: "GitHubSyncJobs",
                type: "TEXT",
                maxLength: 80,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "ItemsProcessed",
                table: "GitHubSyncJobs",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<int>(
                name: "RepositoriesInProgress",
                table: "GitHubSyncJobs",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FailureKind",
                table: "GitHubSyncJobs");

            migrationBuilder.DropColumn(
                name: "ItemsProcessed",
                table: "GitHubSyncJobs");

            migrationBuilder.DropColumn(
                name: "RepositoriesInProgress",
                table: "GitHubSyncJobs");
        }
    }
}
