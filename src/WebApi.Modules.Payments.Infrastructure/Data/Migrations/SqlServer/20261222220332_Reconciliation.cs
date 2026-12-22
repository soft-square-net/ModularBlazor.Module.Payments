using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Migrations.SqlServer
{
    /// <inheritdoc />
    public partial class Reconciliation : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "differences",
                schema: "payments",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    TenantId = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    Kind = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    State = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    ProviderRef = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    IntentId = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    LocalAmountMinor = table.Column<long>(type: "bigint", nullable: true),
                    RemoteAmountMinor = table.Column<long>(type: "bigint", nullable: true),
                    LocalCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    RemoteCurrency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: true),
                    DetectedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    DetectedBy = table.Column<string>(type: "nvarchar(148)", maxLength: 148, nullable: false),
                    ResolvedBy = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: true),
                    ResolvedAt = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true),
                    Note = table.Column<string>(type: "nvarchar(300)", maxLength: 300, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_differences", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_differences_Provider_ProviderRef_Kind",
                schema: "payments",
                table: "differences",
                columns: new[] { "Provider", "ProviderRef", "Kind" });

            migrationBuilder.CreateIndex(
                name: "IX_differences_State_DetectedAt",
                schema: "payments",
                table: "differences",
                columns: new[] { "State", "DetectedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_differences_TenantId",
                schema: "payments",
                table: "differences",
                column: "TenantId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "differences",
                schema: "payments");
        }
    }
}
