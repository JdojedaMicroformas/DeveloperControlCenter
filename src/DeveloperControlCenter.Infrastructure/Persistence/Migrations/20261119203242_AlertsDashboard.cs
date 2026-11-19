using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace DeveloperControlCenter.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AlertsDashboard : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "AlertEvaluationRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    IsFullReconciliation = table.Column<bool>(type: "INTEGER", nullable: false),
                    StartedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    CompletedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    TriggeredCount = table.Column<int>(type: "INTEGER", nullable: false),
                    ClearedCount = table.Column<int>(type: "INTEGER", nullable: false),
                    UnknownCount = table.Column<int>(type: "INTEGER", nullable: false),
                    NotApplicableCount = table.Column<int>(type: "INTEGER", nullable: false),
                    SafeError = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertEvaluationRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "AlertRules",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    Code = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false, collation: "NOCASE"),
                    Name = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: false),
                    CurrentRevision = table.Column<int>(type: "INTEGER", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertRules", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseRolloutPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseId = table.Column<Guid>(type: "TEXT", nullable: false),
                    EnvironmentId = table.Column<Guid>(type: "TEXT", nullable: false),
                    TargetAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    GracePeriodMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    CompareAgainstEnvironmentId = table.Column<Guid>(type: "TEXT", nullable: true),
                    RequireArtifactEquality = table.Column<bool>(type: "INTEGER", nullable: false),
                    IsActive = table.Column<bool>(type: "INTEGER", nullable: false),
                    Notes = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseRolloutPolicies", x => x.Id);
                    table.ForeignKey(
                        name: "FK_ReleaseRolloutPolicies_DeploymentEnvironments_CompareAgainstEnvironmentId",
                        column: x => x.CompareAgainstEnvironmentId,
                        principalTable: "DeploymentEnvironments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseRolloutPolicies_DeploymentEnvironments_EnvironmentId",
                        column: x => x.EnvironmentId,
                        principalTable: "DeploymentEnvironments",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseRolloutPolicies_Releases_ReleaseId",
                        column: x => x.ReleaseId,
                        principalTable: "Releases",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AlertEvaluationCursors",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    SourceCode = table.Column<string>(type: "TEXT", maxLength: 80, nullable: false),
                    ScopeKey = table.Column<string>(type: "TEXT", maxLength: 400, nullable: false),
                    Watermark = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastSuccessfulRunId = table.Column<Guid>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertEvaluationCursors", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertEvaluationCursors_AlertEvaluationRuns_LastSuccessfulRunId",
                        column: x => x.LastSuccessfulRunId,
                        principalTable: "AlertEvaluationRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AlertConditionIdentities",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AlertRuleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: true),
                    SourceKind = table.Column<int>(type: "INTEGER", nullable: false),
                    SourceKey = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    ScopeKey = table.Column<string>(type: "TEXT", maxLength: 300, nullable: false),
                    DeduplicationKey = table.Column<string>(type: "TEXT", maxLength: 700, nullable: false),
                    IsSuppressedUntilClear = table.Column<bool>(type: "INTEGER", nullable: false),
                    SuppressionUntilUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    NextEvaluationAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertConditionIdentities", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertConditionIdentities_AlertRules_AlertRuleId",
                        column: x => x.AlertRuleId,
                        principalTable: "AlertRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_AlertConditionIdentities_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "AlertRuleRevisions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AlertRuleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Revision = table.Column<int>(type: "INTEGER", nullable: false),
                    Severity = table.Column<int>(type: "INTEGER", nullable: false),
                    ThresholdMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    GracePeriodMinutes = table.Column<int>(type: "INTEGER", nullable: false),
                    ParametersJson = table.Column<string>(type: "TEXT", maxLength: 4000, nullable: false),
                    ChangedBy = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertRuleRevisions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertRuleRevisions_AlertRules_AlertRuleId",
                        column: x => x.AlertRuleId,
                        principalTable: "AlertRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "ProjectAlertRuleOverrides",
                columns: table => new
                {
                    ProjectId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AlertRuleId = table.Column<Guid>(type: "TEXT", nullable: false),
                    IsEnabled = table.Column<bool>(type: "INTEGER", nullable: true),
                    Severity = table.Column<int>(type: "INTEGER", nullable: true),
                    ThresholdMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    GracePeriodMinutes = table.Column<int>(type: "INTEGER", nullable: true),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ProjectAlertRuleOverrides", x => new { x.ProjectId, x.AlertRuleId });
                    table.ForeignKey(
                        name: "FK_ProjectAlertRuleOverrides_AlertRules_AlertRuleId",
                        column: x => x.AlertRuleId,
                        principalTable: "AlertRules",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ProjectAlertRuleOverrides_Projects_ProjectId",
                        column: x => x.ProjectId,
                        principalTable: "Projects",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ReleaseRolloutComponents",
                columns: table => new
                {
                    RolloutPolicyId = table.Column<Guid>(type: "TEXT", nullable: false),
                    ReleaseComponentId = table.Column<Guid>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReleaseRolloutComponents", x => new { x.RolloutPolicyId, x.ReleaseComponentId });
                    table.ForeignKey(
                        name: "FK_ReleaseRolloutComponents_ReleaseComponents_ReleaseComponentId",
                        column: x => x.ReleaseComponentId,
                        principalTable: "ReleaseComponents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_ReleaseRolloutComponents_ReleaseRolloutPolicies_RolloutPolicyId",
                        column: x => x.RolloutPolicyId,
                        principalTable: "ReleaseRolloutPolicies",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "Alerts",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ConditionIdentityId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Occurrence = table.Column<int>(type: "INTEGER", nullable: false),
                    State = table.Column<int>(type: "INTEGER", nullable: false),
                    Severity = table.Column<int>(type: "INTEGER", nullable: false),
                    RuleRevision = table.Column<int>(type: "INTEGER", nullable: false),
                    Title = table.Column<string>(type: "TEXT", maxLength: 200, nullable: false),
                    Description = table.Column<string>(type: "TEXT", maxLength: 2000, nullable: false),
                    FirstDetectedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    LastDetectedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    AcknowledgedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    AcknowledgedBy = table.Column<string>(type: "TEXT", maxLength: 160, nullable: true),
                    ResolvedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    ResolutionReason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Alerts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_Alerts_AlertConditionIdentities_ConditionIdentityId",
                        column: x => x.ConditionIdentityId,
                        principalTable: "AlertConditionIdentities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AlertSuppressions",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ConditionIdentityId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: false),
                    CreatedBy = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "TEXT", maxLength: 100, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false),
                    ExpiresAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EndedAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: true),
                    EndReason = table.Column<string>(type: "TEXT", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertSuppressions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertSuppressions_AlertConditionIdentities_ConditionIdentityId",
                        column: x => x.ConditionIdentityId,
                        principalTable: "AlertConditionIdentities",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "AlertEvents",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    AlertId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Kind = table.Column<int>(type: "INTEGER", nullable: false),
                    EventKey = table.Column<string>(type: "TEXT", maxLength: 180, nullable: false),
                    PayloadHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: false),
                    Actor = table.Column<string>(type: "TEXT", maxLength: 160, nullable: false),
                    Reason = table.Column<string>(type: "TEXT", maxLength: 1000, nullable: true),
                    OccurredAtUtc = table.Column<DateTimeOffset>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AlertEvents", x => x.Id);
                    table.ForeignKey(
                        name: "FK_AlertEvents_Alerts_AlertId",
                        column: x => x.AlertId,
                        principalTable: "Alerts",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AlertConditionIdentities_AlertRuleId",
                table: "AlertConditionIdentities",
                column: "AlertRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertConditionIdentities_DeduplicationKey",
                table: "AlertConditionIdentities",
                column: "DeduplicationKey",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertConditionIdentities_ProjectId",
                table: "AlertConditionIdentities",
                column: "ProjectId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertEvaluationCursors_LastSuccessfulRunId",
                table: "AlertEvaluationCursors",
                column: "LastSuccessfulRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AlertEvaluationCursors_SourceCode_ScopeKey",
                table: "AlertEvaluationCursors",
                columns: new[] { "SourceCode", "ScopeKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertEvaluationRuns_StartedAtUtc",
                table: "AlertEvaluationRuns",
                column: "StartedAtUtc");

            migrationBuilder.CreateIndex(
                name: "IX_AlertEvents_AlertId_EventKey",
                table: "AlertEvents",
                columns: new[] { "AlertId", "EventKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertEvents_AlertId_OccurredAtUtc",
                table: "AlertEvents",
                columns: new[] { "AlertId", "OccurredAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertRuleRevisions_AlertRuleId_IdempotencyKey",
                table: "AlertRuleRevisions",
                columns: new[] { "AlertRuleId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertRuleRevisions_AlertRuleId_Revision",
                table: "AlertRuleRevisions",
                columns: new[] { "AlertRuleId", "Revision" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_AlertRules_Code",
                table: "AlertRules",
                column: "Code",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_ConditionIdentityId",
                table: "Alerts",
                column: "ConditionIdentityId",
                unique: true,
                filter: "\"State\" IN (0, 1)");

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_ConditionIdentityId_Occurrence",
                table: "Alerts",
                columns: new[] { "ConditionIdentityId", "Occurrence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_Alerts_State_Severity_LastDetectedAtUtc",
                table: "Alerts",
                columns: new[] { "State", "Severity", "LastDetectedAtUtc" });

            migrationBuilder.CreateIndex(
                name: "IX_AlertSuppressions_ConditionIdentityId",
                table: "AlertSuppressions",
                column: "ConditionIdentityId",
                unique: true,
                filter: "\"EndedAtUtc\" IS NULL");

            migrationBuilder.CreateIndex(
                name: "IX_AlertSuppressions_ConditionIdentityId_IdempotencyKey",
                table: "AlertSuppressions",
                columns: new[] { "ConditionIdentityId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ProjectAlertRuleOverrides_AlertRuleId",
                table: "ProjectAlertRuleOverrides",
                column: "AlertRuleId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseRolloutComponents_ReleaseComponentId",
                table: "ReleaseRolloutComponents",
                column: "ReleaseComponentId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseRolloutPolicies_CompareAgainstEnvironmentId",
                table: "ReleaseRolloutPolicies",
                column: "CompareAgainstEnvironmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseRolloutPolicies_EnvironmentId",
                table: "ReleaseRolloutPolicies",
                column: "EnvironmentId");

            migrationBuilder.CreateIndex(
                name: "IX_ReleaseRolloutPolicies_ReleaseId_EnvironmentId",
                table: "ReleaseRolloutPolicies",
                columns: new[] { "ReleaseId", "EnvironmentId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "AlertEvaluationCursors");

            migrationBuilder.DropTable(
                name: "AlertEvents");

            migrationBuilder.DropTable(
                name: "AlertRuleRevisions");

            migrationBuilder.DropTable(
                name: "AlertSuppressions");

            migrationBuilder.DropTable(
                name: "ProjectAlertRuleOverrides");

            migrationBuilder.DropTable(
                name: "ReleaseRolloutComponents");

            migrationBuilder.DropTable(
                name: "AlertEvaluationRuns");

            migrationBuilder.DropTable(
                name: "Alerts");

            migrationBuilder.DropTable(
                name: "ReleaseRolloutPolicies");

            migrationBuilder.DropTable(
                name: "AlertConditionIdentities");

            migrationBuilder.DropTable(
                name: "AlertRules");
        }
    }
}
