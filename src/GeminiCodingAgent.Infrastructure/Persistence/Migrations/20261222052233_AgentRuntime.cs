using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GeminiCodingAgent.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgentRuntime : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "AgentRunId",
                table: "AIUsageRecords",
                type: "uuid",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "AgentRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Task = table.Column<string>(type: "character varying(20000)", maxLength: 20000, nullable: false),
                    Model = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Iterations = table.Column<int>(type: "integer", nullable: false),
                    InputTokens = table.Column<long>(type: "bigint", nullable: false),
                    OutputTokens = table.Column<long>(type: "bigint", nullable: false),
                    CostUsd = table.Column<decimal>(type: "numeric(18,6)", precision: 18, scale: 6, nullable: true),
                    ActiveMilliseconds = table.Column<long>(type: "bigint", nullable: false),
                    Error = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: true),
                    NextSequence = table.Column<int>(type: "integer", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CompletedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentRuns", x => x.Id);
                    table.CheckConstraint("CK_AgentRuns_Status", "\"Status\" IN ('Queued', 'Running', 'AwaitingApproval', 'Completed', 'Failed', 'Cancelled', 'TimedOut')");
                    table.ForeignKey(
                        name: "FK_AgentRuns_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_AgentRuns_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ToolPermissionPolicies",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToolName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Policy = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ToolPermissionPolicies", x => x.Id);
                    table.CheckConstraint("CK_ToolPermissionPolicies_Policy", "\"Policy\" IN ('Allow', 'RequireApproval', 'Deny')");
                    table.ForeignKey(
                        name: "FK_ToolPermissionPolicies_Users_UserId",
                        column: x => x.UserId,
                        principalTable: "Users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_ToolPermissionPolicies_Workspaces_WorkspaceId",
                        column: x => x.WorkspaceId,
                        principalTable: "Workspaces",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "AgentSteps",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sequence = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Text = table.Column<string>(type: "text", nullable: true),
                    ToolCallId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    ToolName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: true),
                    Data = table.Column<string>(type: "jsonb", nullable: true),
                    ProviderPayload = table.Column<string>(type: "jsonb", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_AgentSteps", x => x.Id);
                    table.CheckConstraint("CK_AgentSteps_Kind", "\"Kind\" IN ('Task', 'ModelTurn', 'ToolResult', 'ApprovalRequested', 'ApprovalDecided', 'Status')");
                    table.ForeignKey(
                        name: "FK_AgentSteps_AgentRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AgentRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FileChangeSets",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    RevertedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileChangeSets", x => x.Id);
                    table.CheckConstraint("CK_FileChangeSets_Status", "\"Status\" IN ('Applied', 'Reverted', 'PartiallyReverted')");
                    table.ForeignKey(
                        name: "FK_FileChangeSets_AgentRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AgentRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ToolApprovals",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ToolCallId = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    ToolName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Arguments = table.Column<string>(type: "jsonb", nullable: false),
                    Summary = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Preview = table.Column<string>(type: "text", nullable: true),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Reason = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    DecidedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    ExecutionStartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ToolApprovals", x => x.Id);
                    table.CheckConstraint("CK_ToolApprovals_Status", "\"Status\" IN ('Pending', 'Approved', 'Rejected', 'Expired')");
                    table.ForeignKey(
                        name: "FK_ToolApprovals_AgentRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AgentRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "ToolExecutionLogs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    WorkspaceId = table.Column<Guid>(type: "uuid", nullable: false),
                    RunId = table.Column<Guid>(type: "uuid", nullable: true),
                    ToolName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    Arguments = table.Column<string>(type: "text", nullable: false),
                    Outcome = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Message = table.Column<string>(type: "text", nullable: true),
                    DurationMs = table.Column<long>(type: "bigint", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ToolExecutionLogs", x => x.Id);
                    table.CheckConstraint("CK_ToolExecutionLogs_Outcome", "\"Outcome\" IN ('Succeeded', 'Failed', 'Blocked', 'Rejected', 'Interrupted')");
                    table.ForeignKey(
                        name: "FK_ToolExecutionLogs_AgentRuns_RunId",
                        column: x => x.RunId,
                        principalTable: "AgentRuns",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "FileChanges",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ChangeSetId = table.Column<Guid>(type: "uuid", nullable: false),
                    Path = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: false),
                    Operation = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    BeforeSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    AfterSha256 = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: true),
                    SnapshotPath = table.Column<string>(type: "character varying(300)", maxLength: 300, nullable: true),
                    Reverted = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_FileChanges", x => x.Id);
                    table.CheckConstraint("CK_FileChanges_Operation", "\"Operation\" IN ('Create', 'Edit', 'Overwrite')");
                    table.ForeignKey(
                        name: "FK_FileChanges_FileChangeSets_ChangeSetId",
                        column: x => x.ChangeSetId,
                        principalTable: "FileChangeSets",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_AIUsageRecords_AgentRunId",
                table: "AIUsageRecords",
                column: "AgentRunId");

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_UserId_CreatedAt",
                table: "AgentRuns",
                columns: new[] { "UserId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_AgentRuns_WorkspaceId_Active",
                table: "AgentRuns",
                column: "WorkspaceId",
                unique: true,
                filter: "\"Status\" IN ('Queued', 'Running', 'AwaitingApproval')");

            migrationBuilder.CreateIndex(
                name: "IX_AgentSteps_RunId_Sequence",
                table: "AgentSteps",
                columns: new[] { "RunId", "Sequence" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FileChanges_ChangeSetId_Path",
                table: "FileChanges",
                columns: new[] { "ChangeSetId", "Path" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FileChangeSets_RunId",
                table: "FileChangeSets",
                column: "RunId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_FileChangeSets_UserId",
                table: "FileChangeSets",
                column: "UserId");

            migrationBuilder.CreateIndex(
                name: "IX_ToolApprovals_RunId_ToolCallId",
                table: "ToolApprovals",
                columns: new[] { "RunId", "ToolCallId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_ToolApprovals_UserId_Status",
                table: "ToolApprovals",
                columns: new[] { "UserId", "Status" });

            migrationBuilder.CreateIndex(
                name: "IX_ToolExecutionLogs_RunId",
                table: "ToolExecutionLogs",
                column: "RunId");

            migrationBuilder.CreateIndex(
                name: "IX_ToolExecutionLogs_WorkspaceId_CreatedAt",
                table: "ToolExecutionLogs",
                columns: new[] { "WorkspaceId", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_ToolPermissionPolicies_UserId_WorkspaceId_ToolName",
                table: "ToolPermissionPolicies",
                columns: new[] { "UserId", "WorkspaceId", "ToolName" },
                unique: true)
                .Annotation("Npgsql:NullsDistinct", false);

            migrationBuilder.CreateIndex(
                name: "IX_ToolPermissionPolicies_WorkspaceId",
                table: "ToolPermissionPolicies",
                column: "WorkspaceId");

            migrationBuilder.AddForeignKey(
                name: "FK_AIUsageRecords_AgentRuns_AgentRunId",
                table: "AIUsageRecords",
                column: "AgentRunId",
                principalTable: "AgentRuns",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_AIUsageRecords_AgentRuns_AgentRunId",
                table: "AIUsageRecords");

            migrationBuilder.DropTable(
                name: "AgentSteps");

            migrationBuilder.DropTable(
                name: "FileChanges");

            migrationBuilder.DropTable(
                name: "ToolApprovals");

            migrationBuilder.DropTable(
                name: "ToolExecutionLogs");

            migrationBuilder.DropTable(
                name: "ToolPermissionPolicies");

            migrationBuilder.DropTable(
                name: "FileChangeSets");

            migrationBuilder.DropTable(
                name: "AgentRuns");

            migrationBuilder.DropIndex(
                name: "IX_AIUsageRecords_AgentRunId",
                table: "AIUsageRecords");

            migrationBuilder.DropColumn(
                name: "AgentRunId",
                table: "AIUsageRecords");
        }
    }
}
