using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Migrations.Oracle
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
                    Id = table.Column<int>(type: "NUMBER(10)", nullable: false)
                        .Annotation("Oracle:Identity", "START WITH 1 INCREMENT BY 1"),
                    TenantId = table.Column<string>(type: "NVARCHAR2(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "NVARCHAR2(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "NVARCHAR2(30)", maxLength: 30, nullable: false),
                    State = table.Column<string>(type: "NVARCHAR2(20)", maxLength: 20, nullable: false),
                    ProviderRef = table.Column<string>(type: "NVARCHAR2(200)", maxLength: 200, nullable: false),
                    IntentId = table.Column<string>(type: "NVARCHAR2(32)", maxLength: 32, nullable: true),
                    LocalAmountMinor = table.Column<long>(type: "NUMBER(19)", nullable: true),
                    RemoteAmountMinor = table.Column<long>(type: "NUMBER(19)", nullable: true),
                    LocalCurrency = table.Column<string>(type: "NVARCHAR2(3)", maxLength: 3, nullable: true),
                    RemoteCurrency = table.Column<string>(type: "NVARCHAR2(3)", maxLength: 3, nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: false),
                    DetectedBy = table.Column<string>(type: "NVARCHAR2(148)", maxLength: 148, nullable: false),
                    ResolvedBy = table.Column<string>(type: "NVARCHAR2(128)", maxLength: 128, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "TIMESTAMP(7) WITH TIME ZONE", nullable: true),
                    Note = table.Column<string>(type: "NVARCHAR2(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_differences", x => x.Id);
                });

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
