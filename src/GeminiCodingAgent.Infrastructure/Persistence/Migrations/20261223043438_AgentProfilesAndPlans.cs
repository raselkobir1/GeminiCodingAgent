using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GeminiCodingAgent.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AgentProfilesAndPlans : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Plan",
                table: "AgentRuns",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "Profile",
                table: "AgentRuns",
                type: "character varying(30)",
                maxLength: 30,
                nullable: false,
                defaultValue: "general");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Plan",
                table: "AgentRuns");

            migrationBuilder.DropColumn(
                name: "Profile",
                table: "AgentRuns");
        }
    }
}
