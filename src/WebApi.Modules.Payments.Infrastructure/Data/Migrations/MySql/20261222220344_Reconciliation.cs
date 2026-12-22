using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Migrations.MySql
{
    /// <inheritdoc />
    public partial class Reconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payments_differences",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "varchar(30)", maxLength: 30, nullable: false),
                    State = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ProviderRef = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    IntentId = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: true),
                    LocalAmountMinor = table.Column<long>(type: "bigint", nullable: true),
                    RemoteAmountMinor = table.Column<long>(type: "bigint", nullable: true),
                    LocalCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    RemoteCurrency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: true),
                    DetectedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    DetectedBy = table.Column<string>(type: "varchar(148)", maxLength: 148, nullable: false),
                    ResolvedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: true),
                    ResolvedAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Note = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_differences", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_payments_differences_Provider_ProviderRef_Kind",
                table: "payments_differences",
                columns: new[] { "Provider", "ProviderRef", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_differences_State_DetectedAt",
                table: "payments_differences",
                columns: new[] { "State", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_differences_TenantId",
                table: "payments_differences",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payments_differences");
        }
    }
}
