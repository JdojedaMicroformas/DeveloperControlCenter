using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SqlScriptAttemptOrdering : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "Sequence",
                table: "SqlScriptExecutions",
                type: "INTEGER",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutions_ReleaseSqlScriptId_EnvironmentId_Sequence",
                table: "SqlScriptExecutions",
                columns: new[] { "ReleaseSqlScriptId", "EnvironmentId", "Sequence" },
                unique: true);
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutions_Sequence BEFORE INSERT ON SqlScriptExecutions WHEN NEW.Sequence != COALESCE((SELECT MAX(Sequence) + 1 FROM SqlScriptExecutions WHERE ReleaseSqlScriptId = NEW.ReleaseSqlScriptId AND EnvironmentId = NEW.EnvironmentId), 1) BEGIN SELECT RAISE(ABORT, 'SQL script execution sequence must be append-only'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutions_Sequence;");
            migrationBuilder.DropIndex(
                name: "IX_SqlScriptExecutions_ReleaseSqlScriptId_EnvironmentId_Sequence",
                table: "SqlScriptExecutions");

            migrationBuilder.DropColumn(
                name: "Sequence",
                table: "SqlScriptExecutions");
        }
    }
}
