using System;
using Microsoft.EntityFrameworkCore.Migrations;
using MySql.EntityFrameworkCore.Metadata;

#nullable disable

namespace soft.square.net.WebApi.Modules.Payments.Infrastructure.Migrations.MySql
{
    /// <inheritdoc />
    public partial class Initial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterDatabase()
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_audit",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    At = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Actor = table.Column<string>(type: "varchar(148)", maxLength: 148, nullable: false),
                    Action = table.Column<string>(type: "varchar(60)", maxLength: 60, nullable: false),
                    Subject = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Detail = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_audit", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_integration_inbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    Source = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    ProcessedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_integration_inbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_integration_outbox",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "char(36)", nullable: false),
                    Type = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Envelope = table.Column<string>(type: "longtext", nullable: false),
                    OccurredAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    SentAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    Attempts = table.Column<int>(type: "int", nullable: false),
                    LastError = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_integration_outbox", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_intents",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    PublicId = table.Column<string>(type: "varchar(32)", maxLength: 32, nullable: false),
                    SourceModule = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    SourceKind = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    SourceId = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    DescriptionAr = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    DescriptionEn = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: true),
                    Currency = table.Column<string>(type: "varchar(3)", maxLength: 3, nullable: false),
                    SubtotalMinor = table.Column<long>(type: "bigint", nullable: false),
                    TaxMinor = table.Column<long>(type: "bigint", nullable: false),
                    TotalMinor = table.Column<long>(type: "bigint", nullable: false),
                    State = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    IdempotencyKey = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    PayerRef = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    CreatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    ExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PaidAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ReceiptNumber = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: true),
                    RefundedMinor = table.Column<long>(type: "bigint", nullable: false),
                    LatePayment = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Version = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_intents", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_provider_accounts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    Live = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Enabled = table.Column<bool>(type: "tinyint(1)", nullable: false),
                    Methods = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    SecretProtected = table.Column<string>(type: "varchar(2000)", maxLength: 2000, nullable: true),
                    SecretHint = table.Column<string>(type: "varchar(8)", maxLength: 8, nullable: true),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_provider_accounts", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_webhook_events",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    EventId = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: false),
                    BodySha256 = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    Outcome = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_webhook_events", x => x.Id);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_attempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Provider = table.Column<string>(type: "varchar(40)", maxLength: 40, nullable: false),
                    Method = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    State = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ProviderRef = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    RedirectUrl = table.Column<string>(type: "varchar(1000)", maxLength: 1000, nullable: true),
                    VoucherRef = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: true),
                    VoucherExpiresAt = table.Column<DateTime>(type: "datetime(6)", nullable: true),
                    ProviderCode = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PaymentIntentId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_attempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_payments_attempts_payments_intents_PaymentIntentId",
                        column: x => x.PaymentIntentId,
                        principalTable: "payments_intents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_intent_lines",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    Ref = table.Column<string>(type: "varchar(100)", maxLength: 100, nullable: false),
                    Name = table.Column<string>(type: "varchar(300)", maxLength: 300, nullable: false),
                    Quantity = table.Column<int>(type: "int", nullable: false),
                    UnitPriceMinor = table.Column<long>(type: "bigint", nullable: false),
                    TaxRateBasisPoints = table.Column<int>(type: "int", nullable: false),
                    NetMinor = table.Column<long>(type: "bigint", nullable: false),
                    TaxMinor = table.Column<long>(type: "bigint", nullable: false),
                    PaymentIntentId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_intent_lines", x => x.Id);
                    table.ForeignKey(
                        name: "FK_payments_intent_lines_payments_intents_PaymentIntentId",
                        column: x => x.PaymentIntentId,
                        principalTable: "payments_intents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateTable(
                name: "payments_refunds",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("MySQL:ValueGenerationStrategy", MySQLValueGenerationStrategy.IdentityColumn),
                    TenantId = table.Column<string>(type: "varchar(64)", maxLength: 64, nullable: false),
                    AmountMinor = table.Column<long>(type: "bigint", nullable: false),
                    Reason = table.Column<string>(type: "varchar(500)", maxLength: 500, nullable: false),
                    RequestedBy = table.Column<string>(type: "varchar(128)", maxLength: 128, nullable: false),
                    State = table.Column<string>(type: "varchar(20)", maxLength: 20, nullable: false),
                    ProviderRef = table.Column<string>(type: "varchar(200)", maxLength: 200, nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "datetime(6)", nullable: false),
                    PaymentIntentId = table.Column<int>(type: "int", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments_refunds", x => x.Id);
                    table.ForeignKey(
                        name: "FK_payments_refunds_payments_intents_PaymentIntentId",
                        column: x => x.PaymentIntentId,
                        principalTable: "payments_intents",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                })
                .Annotation("MySQL:Charset", "utf8mb4");

            migrationBuilder.CreateIndex(
                name: "IX_payments_attempts_PaymentIntentId",
                table: "payments_attempts",
                column: "PaymentIntentId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_attempts_ProviderRef",
                table: "payments_attempts",
                column: "ProviderRef");

            migrationBuilder.CreateIndex(
                name: "IX_payments_attempts_TenantId",
                table: "payments_attempts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_audit_At",
                table: "payments_audit",
                column: "At");

            migrationBuilder.CreateIndex(
                name: "IX_payments_audit_TenantId",
                table: "payments_audit",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_integration_inbox_ProcessedAt",
                table: "payments_integration_inbox",
                column: "ProcessedAt");

            migrationBuilder.CreateIndex(
                name: "IX_payments_integration_outbox_SentAt_OccurredAt",
                table: "payments_integration_outbox",
                columns: new[] { "SentAt", "OccurredAt" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_intent_lines_PaymentIntentId",
                table: "payments_intent_lines",
                column: "PaymentIntentId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_intent_lines_TenantId",
                table: "payments_intent_lines",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_intents_PublicId",
                table: "payments_intents",
                column: "PublicId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_intents_SourceModule_SourceKind_SourceId",
                table: "payments_intents",
                columns: new[] { "SourceModule", "SourceKind", "SourceId" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_intents_State_CreatedAt",
                table: "payments_intents",
                columns: new[] { "State", "CreatedAt" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_intents_TenantId",
                table: "payments_intents",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_intents_TenantId_IdempotencyKey",
                table: "payments_intents",
                columns: new[] { "TenantId", "IdempotencyKey" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_provider_accounts_TenantId",
                table: "payments_provider_accounts",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_provider_accounts_TenantId_Provider",
                table: "payments_provider_accounts",
                columns: new[] { "TenantId", "Provider" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_refunds_PaymentIntentId",
                table: "payments_refunds",
                column: "PaymentIntentId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_refunds_TenantId",
                table: "payments_refunds",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_webhook_events_TenantId",
                table: "payments_webhook_events",
                column: "TenantId");

            migrationBuilder.CreateIndex(
                name: "IX_payments_webhook_events_TenantId_Provider_EventId",
                table: "payments_webhook_events",
                columns: new[] { "TenantId", "Provider", "EventId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "payments_attempts");

            migrationBuilder.DropTable(
                name: "payments_audit");

            migrationBuilder.DropTable(
                name: "payments_integration_inbox");

            migrationBuilder.DropTable(
                name: "payments_integration_outbox");

            migrationBuilder.DropTable(
                name: "payments_intent_lines");

            migrationBuilder.DropTable(
                name: "payments_provider_accounts");

            migrationBuilder.DropTable(
                name: "payments_refunds");

            migrationBuilder.DropTable(
                name: "payments_webhook_events");

            migrationBuilder.DropTable(
                name: "payments_intents");
        }
    }
}
