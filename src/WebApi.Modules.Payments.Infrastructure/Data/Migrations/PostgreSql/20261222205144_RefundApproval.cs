using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Data.Migrations.PostgreSql
{
    /// <inheritdoc />
    public partial class RefundApproval : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "DecidedBy",
                schema: "payments",
                table: "refunds",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ProviderTxnRef",
                schema: "payments",
                table: "attempts",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "DecidedBy",
                schema: "payments",
                table: "refunds");

            migrationBuilder.DropColumn(
                name: "ProviderTxnRef",
                schema: "payments",
                table: "attempts");
        }
    }
}
