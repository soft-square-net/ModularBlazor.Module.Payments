using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Migrations.MySql
{
    /// <inheritdoc />
    public partial class RefundWorkflow : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "WorkflowRunId",
                table: "payments_refunds",
                type: "varchar(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "payments_workflow_commands",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    CommandId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    RequestHash = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Response = table.Column<string>(type: "longtext", nullable: false),
                    AppliedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_workflow_commands", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_workflow_occurrences",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PublicId = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    RefundId = table.Column<int>(type: "int", nullable: false),
                    Event = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    RunId = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_workflow_occurrences", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_payments_workflow_commands_TenantId",
                table: "payments_workflow_commands",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_workflow_commands_TenantId_CommandId",
                table: "payments_workflow_commands",
                columns: new[] { "TenantId", "CommandId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_workflow_occurrences_TenantId",
                table: "payments_workflow_occurrences",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_workflow_occurrences_TenantId_PublicId",
                table: "payments_workflow_occurrences",
                columns: new[] { "TenantId", "PublicId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payments_workflow_commands");

            migrationBuilder.DropTable(
                name: "payments_workflow_occurrences");

            migrationBuilder.DropColumn(
                name: "WorkflowRunId",
                table: "payments_refunds");
        }
    }
}
