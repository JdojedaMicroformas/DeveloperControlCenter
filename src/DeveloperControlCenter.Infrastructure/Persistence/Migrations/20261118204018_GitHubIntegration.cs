using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class GitHubIntegration : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "GitHubInstallations",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    AppId = table.Column<long>(type: "INTEGER", nullable: false),
                    InstallationId = table.Column<long>(type: "INTEGER", nullable: false),
                    AccountLogin = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 1200, nullable: true),
                    LastTestedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastSuccessfulSyncAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastFullSyncAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    RateLimitResetAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubInstallations", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "RepositoryRemotes",
                columns: table => new
                {
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 128, nullable: false),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: false),
                    IsFetch = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsPush = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepositoryRemotes", x => new { x.RepositoryId, x.Name, x.Url, x.IsFetch, x.IsPush });
                    table.ForeignKey(
                        name: "FK_RepositoryRemotes_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            // Backfill the legacy single-origin field; no existing Repository or its links are replaced.
            migrationBuilder.Sql("INSERT INTO RepositoryRemotes (RepositoryId, Name, Url, IsFetch, IsPush) SELECT Id, 'origin', RemoteUrl, 1, 1 FROM Repositories WHERE RemoteUrl IS NOT NULL AND trim(RemoteUrl) <> '';");

            migrationBuilder.CreateTable(
                name: "GitHubRepositories",
                columns: table => new
                {
                    GitHubId = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    InstallationId = table.Column<Guid>(type: "TEXT", nullable: false),
                    OwnerLogin = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    FullName = table.Column<string>(type: "TEXT", maxLength: 401, nullable: false),
                    DefaultBranch = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    IsPrivate = table.Column<bool>(type: "INTEGER", nullable: false),
                    RemoteUpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    SyncedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastErrorAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    LastError = table.Column<string>(type: "TEXT", maxLength: 1200, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubRepositories", x => x.GitHubId);
                    table.ForeignKey(
                        name: "FK_GitHubRepositories_GitHubInstallations_InstallationId",
                        column: x => x.InstallationId,
                        principalTable: "GitHubInstallations",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GitHubItems",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    GitHubRepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    ExternalKey = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    State = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true),
                    Sha = table.Column<string>(type: "TEXT", maxLength: 128, nullable: true),
                    Branch = table.Column<string>(type: "TEXT", maxLength: 512, nullable: true),
                    Url = table.Column<string>(type: "TEXT", maxLength: 2048, nullable: true),
                    RemoteUpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    SyncedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    IsStale = table.Column<bool>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubItems", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GitHubItems_GitHubRepositories_GitHubRepositoryId",
                        column: x => x.GitHubRepositoryId,
                        principalTable: "GitHubRepositories",
                        principalColumn: "GitHubId",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GitHubJiraAssociations",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    JiraIssueId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GitHubRepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                    JiraKey = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    Evidence = table.Column<string>(type: "TEXT", maxLength: 500, nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GitHubJiraAssociations", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GitHubJiraAssociations_GitHubRepositories_GitHubRepositoryId",
                        column: x => x.GitHubRepositoryId,
                        principalTable: "GitHubRepositories",
                        principalColumn: "GitHubId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GitHubJiraAssociations_JiraIssues_JiraIssueId",
                        column: x => x.JiraIssueId,
                        principalTable: "JiraIssues",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "RepositoryGitHubLinks",
                columns: table => new
                {
                    RepositoryId = table.Column<Guid>(type: "TEXT", nullable: false),
                    GitHubRepositoryId = table.Column<long>(type: "INTEGER", nullable: false),
                    IsManuallyConfirmed = table.Column<bool>(type: "INTEGER", nullable: false),
                    LinkedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RepositoryGitHubLinks", x => new { x.RepositoryId, x.GitHubRepositoryId });
                    table.ForeignKey(
                        name: "FK_RepositoryGitHubLinks_GitHubRepositories_GitHubRepositoryId",
                        column: x => x.GitHubRepositoryId,
                        principalTable: "GitHubRepositories",
                        principalColumn: "GitHubId",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_RepositoryGitHubLinks_Repositories_RepositoryId",
                        column: x => x.RepositoryId,
                        principalTable: "Repositories",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_GitHubInstallations_AppId_InstallationId",
                table: "GitHubInstallations",
                columns: new[] { "AppId", "InstallationId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubItems_GitHubRepositoryId_Kind_ExternalKey",
                table: "GitHubItems",
                columns: new[] { "GitHubRepositoryId", "Kind", "ExternalKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubItems_GitHubRepositoryId_Kind_RemoteUpdatedAtUtc",
                table: "GitHubItems",
                columns: new[] { "GitHubRepositoryId", "Kind", "RemoteUpdatedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_GitHubJiraAssociations_GitHubRepositoryId",
                table: "GitHubJiraAssociations",
                column: "GitHubRepositoryId");

            migrationBuilder.CreateIndex(
                name: "IX_GitHubJiraAssociations_JiraIssueId_GitHubRepositoryId",
                table: "GitHubJiraAssociations",
                columns: new[] { "JiraIssueId", "GitHubRepositoryId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GitHubRepositories_InstallationId_FullName",
                table: "GitHubRepositories",
                columns: new[] { "InstallationId", "FullName" });

            migrationBuilder.CreateIndex(
                name: "IX_RepositoryGitHubLinks_GitHubRepositoryId",
                table: "RepositoryGitHubLinks",
                column: "GitHubRepositoryId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "GitHubItems");

            migrationBuilder.DropTable(
                name: "GitHubJiraAssociations");

            migrationBuilder.DropTable(
                name: "RepositoryGitHubLinks");

            migrationBuilder.DropTable(
                name: "RepositoryRemotes");

            migrationBuilder.DropTable(
                name: "GitHubRepositories");

            migrationBuilder.DropTable(
                name: "GitHubInstallations");
        }
    }
}
