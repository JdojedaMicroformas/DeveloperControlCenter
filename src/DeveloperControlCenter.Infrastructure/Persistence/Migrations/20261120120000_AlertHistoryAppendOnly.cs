using DeveloperControlCenter.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations;

[DbContext(typeof(ControlCenterDbContext))]
[Migration("20261120120000_AlertHistoryAppendOnly")]
public sealed class AlertHistoryAppendOnly : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("CREATE TRIGGER TR_AlertEvents_ImmutableUpdate BEFORE UPDATE ON AlertEvents BEGIN SELECT RAISE(ABORT, 'Alert events are append-only'); END;");
        migrationBuilder.Sql("CREATE TRIGGER TR_AlertEvents_ImmutableDelete BEFORE DELETE ON AlertEvents BEGIN SELECT RAISE(ABORT, 'Alert events are append-only'); END;");
        migrationBuilder.Sql("CREATE TRIGGER TR_AlertRuleRevisions_ImmutableUpdate BEFORE UPDATE ON AlertRuleRevisions BEGIN SELECT RAISE(ABORT, 'Alert rule revisions are append-only'); END;");
        migrationBuilder.Sql("CREATE TRIGGER TR_AlertRuleRevisions_ImmutableDelete BEFORE DELETE ON AlertRuleRevisions BEGIN SELECT RAISE(ABORT, 'Alert rule revisions are append-only'); END;");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.Sql("DROP TRIGGER TR_AlertRuleRevisions_ImmutableDelete;");
        migrationBuilder.Sql("DROP TRIGGER TR_AlertRuleRevisions_ImmutableUpdate;");
        migrationBuilder.Sql("DROP TRIGGER TR_AlertEvents_ImmutableDelete;");
        migrationBuilder.Sql("DROP TRIGGER TR_AlertEvents_ImmutableUpdate;");
    }
}
