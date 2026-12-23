using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class RefundWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WorkflowRunId",
                schema: "payments",
                table: "refunds",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "workflow_commands",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    CommandId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    RequestHash = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    Response = table.Column<string>(type: "text", nullable: false),
                    AppliedAt = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_commands", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "workflow_occurrences",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    TenantId = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    PublicId = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    RefundId = table.Column<int>(type: "integer", nullable: false),
                    Event = table.Column<string>(type: "character varying(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_workflow_occurrences", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_workflow_commands_TenantId",
                schema: "payments",
                table: "workflow_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_commands_TenantId_CommandId",
                schema: "payments",
                table: "workflow_commands",
                columns: new[] { "TenantId", "CommandId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_workflow_occurrences_TenantId",
                schema: "payments",
                table: "workflow_occurrences",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_workflow_occurrences_TenantId_PublicId",
                schema: "payments",
                table: "workflow_occurrences",
                columns: new[] { "TenantId", "PublicId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "workflow_commands",
                schema: "payments");

            migrationBuilder.DropTable(
                name: "workflow_occurrences",
                schema: "payments");

            migrationBuilder.DropColumn(
                name: "WorkflowRunId",
                schema: "payments",
                table: "refunds");
        }
    }
}
