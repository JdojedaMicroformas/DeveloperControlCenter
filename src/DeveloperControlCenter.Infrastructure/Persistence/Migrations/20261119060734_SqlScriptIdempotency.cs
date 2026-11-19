using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SqlScriptIdempotency : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "CreationIdempotencyKey",
                table: "ReleaseSqlScripts",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "CreationPayloadHash",
                table: "ReleaseSqlScripts",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "IdempotencyKey",
                table: "ReleaseSqlScriptDependencies",
                type: "TEXT",
                maxLength: 100,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "PayloadHash",
                table: "ReleaseSqlScriptDependencies",
                type: "TEXT",
                maxLength: 64,
                nullable: false,
                defaultValue: "");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScripts_ReleaseId_CreationIdempotencyKey",
                table: "ReleaseSqlScripts",
                columns: new[] { "ReleaseId", "CreationIdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseSqlScriptDependencies_ReleaseSqlScriptId_IdempotencyKey",
                table: "ReleaseSqlScriptDependencies",
                columns: new[] { "ReleaseSqlScriptId", "IdempotencyKey" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_ReleaseSqlScripts_ReleaseId_CreationIdempotencyKey",
                table: "ReleaseSqlScripts");

            migrationBuilder.DropIndex(
                name: "IX_ReleaseSqlScriptDependencies_ReleaseSqlScriptId_IdempotencyKey",
                table: "ReleaseSqlScriptDependencies");

            migrationBuilder.DropColumn(
                name: "CreationIdempotencyKey",
                table: "ReleaseSqlScripts");

            migrationBuilder.DropColumn(
                name: "CreationPayloadHash",
                table: "ReleaseSqlScripts");

            migrationBuilder.DropColumn(
                name: "IdempotencyKey",
                table: "ReleaseSqlScriptDependencies");

            migrationBuilder.DropColumn(
                name: "PayloadHash",
                table: "ReleaseSqlScriptDependencies");
        }
    }
}
