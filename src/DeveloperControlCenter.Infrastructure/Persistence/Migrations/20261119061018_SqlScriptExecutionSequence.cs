using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class SqlScriptExecutionSequence : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateIndex(
                name: "IX_SqlScriptExecutionEvents_SqlScriptExecutionId_Sequence",
                table: "SqlScriptExecutionEvents",
                columns: new[] { "SqlScriptExecutionId", "Sequence" },
                unique: true);

            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptRevisions_NoUpdate BEFORE UPDATE ON SqlScriptRevisions BEGIN SELECT RAISE(ABORT, 'SQL script revisions are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptRevisions_NoDelete BEFORE DELETE ON SqlScriptRevisions BEGIN SELECT RAISE(ABORT, 'SQL script revisions are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutions_NoUpdate BEFORE UPDATE ON SqlScriptExecutions BEGIN SELECT RAISE(ABORT, 'SQL script execution records are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutions_NoDelete BEFORE DELETE ON SqlScriptExecutions BEGIN SELECT RAISE(ABORT, 'SQL script execution records are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvents_NoUpdate BEFORE UPDATE ON SqlScriptExecutionEvents BEGIN SELECT RAISE(ABORT, 'SQL script execution events are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvents_NoDelete BEFORE DELETE ON SqlScriptExecutionEvents BEGIN SELECT RAISE(ABORT, 'SQL script execution events are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvents_Sequence BEFORE INSERT ON SqlScriptExecutionEvents WHEN NEW.Sequence != COALESCE((SELECT MAX(Sequence) + 1 FROM SqlScriptExecutionEvents WHERE SqlScriptExecutionId = NEW.SqlScriptExecutionId), 1) BEGIN SELECT RAISE(ABORT, 'SQL script event sequence must be append-only'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvidence_NoUpdate BEFORE UPDATE ON SqlScriptExecutionEvidence BEGIN SELECT RAISE(ABORT, 'SQL script execution evidence is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_SqlScriptExecutionEvidence_NoDelete BEFORE DELETE ON SqlScriptExecutionEvidence BEGIN SELECT RAISE(ABORT, 'SQL script execution evidence is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScripts_Validate BEFORE INSERT ON ReleaseSqlScripts BEGIN SELECT CASE WHEN (SELECT Status FROM Releases WHERE Id = NEW.ReleaseId) = 2 THEN RAISE(ABORT, 'Closed release SQL composition is immutable') END; SELECT CASE WHEN (SELECT SqlScriptId FROM SqlScriptRevisions WHERE Id = NEW.SqlScriptRevisionId) != NEW.SqlScriptId THEN RAISE(ABORT, 'Revision belongs to a different SQL script') END; SELECT CASE WHEN (SELECT Sha256 FROM SqlScriptRevisions WHERE Id = NEW.SqlScriptRevisionId) != NEW.Sha256Snapshot THEN RAISE(ABORT, 'Release SQL hash snapshot does not match revision') END; SELECT CASE WHEN (SELECT ProjectId FROM Releases WHERE Id = NEW.ReleaseId) != (SELECT ProjectId FROM SqlScripts WHERE Id = NEW.SqlScriptId) THEN RAISE(ABORT, 'SQL script and release belong to different projects') END; END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScripts_NoUpdateClosed BEFORE UPDATE ON ReleaseSqlScripts WHEN (SELECT Status FROM Releases WHERE Id = OLD.ReleaseId) = 2 OR (SELECT Status FROM Releases WHERE Id = NEW.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL composition is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScripts_NoDeleteClosed BEFORE DELETE ON ReleaseSqlScripts WHEN (SELECT Status FROM Releases WHERE Id = OLD.ReleaseId) = 2 BEGIN SELECT RAISE(ABORT, 'Closed release SQL composition is immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScriptDependencies_Validate BEFORE INSERT ON ReleaseSqlScriptDependencies BEGIN SELECT CASE WHEN (SELECT ReleaseId FROM ReleaseSqlScripts WHERE Id = NEW.ReleaseSqlScriptId) != (SELECT ReleaseId FROM ReleaseSqlScripts WHERE Id = NEW.PrerequisiteReleaseSqlScriptId) THEN RAISE(ABORT, 'SQL dependencies must be within one release') END; SELECT CASE WHEN (SELECT Status FROM Releases JOIN ReleaseSqlScripts ON Releases.Id = ReleaseSqlScripts.ReleaseId WHERE ReleaseSqlScripts.Id = NEW.ReleaseSqlScriptId) = 2 THEN RAISE(ABORT, 'Closed release SQL dependencies are immutable') END; SELECT CASE WHEN (SELECT [Order] FROM ReleaseSqlScripts WHERE Id = NEW.PrerequisiteReleaseSqlScriptId) >= (SELECT [Order] FROM ReleaseSqlScripts WHERE Id = NEW.ReleaseSqlScriptId) THEN RAISE(ABORT, 'SQL prerequisite must precede dependent in release order') END; SELECT CASE WHEN EXISTS (WITH RECURSIVE reachable(Id) AS (SELECT PrerequisiteReleaseSqlScriptId FROM ReleaseSqlScriptDependencies WHERE ReleaseSqlScriptId = NEW.PrerequisiteReleaseSqlScriptId UNION SELECT d.PrerequisiteReleaseSqlScriptId FROM ReleaseSqlScriptDependencies d JOIN reachable r ON d.ReleaseSqlScriptId = r.Id) SELECT 1 FROM reachable WHERE Id = NEW.ReleaseSqlScriptId) THEN RAISE(ABORT, 'SQL dependency graph cannot contain a cycle') END; END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScriptDependencies_NoUpdate BEFORE UPDATE ON ReleaseSqlScriptDependencies BEGIN SELECT RAISE(ABORT, 'SQL release dependencies are immutable'); END;");
            migrationBuilder.Sql("CREATE TRIGGER TR_ReleaseSqlScriptDependencies_NoDelete BEFORE DELETE ON ReleaseSqlScriptDependencies BEGIN SELECT RAISE(ABORT, 'SQL release dependencies are immutable'); END;");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScriptDependencies_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScriptDependencies_NoUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScriptDependencies_Validate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScripts_NoDeleteClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScripts_NoUpdateClosed;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_ReleaseSqlScripts_Validate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvidence_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvidence_NoUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvents_Sequence;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvents_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutionEvents_NoUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutions_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptExecutions_NoUpdate;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptRevisions_NoDelete;");
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS TR_SqlScriptRevisions_NoUpdate;");
            migrationBuilder.DropIndex(
                name: "IX_SqlScriptExecutionEvents_SqlScriptExecutionId_Sequence",
                table: "SqlScriptExecutionEvents");
        }
    }
}
