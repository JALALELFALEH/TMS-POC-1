using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TmsPro.Infrastructure.Access.Migrations
{
    /// <inheritdoc />
    public partial class PaymentEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "payments",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Amount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    PaymentDate = table.Column<DateOnly>(type: "date", nullable: false),
                    PaymentMethod = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    ExternalReference = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: true),
                    Notes = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payments", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("ck_payment_amount", " \"Amount\" > 0 AND \"Amount\" <= 199999999780000 ");
                    table.CheckConstraint("ck_payment_currency", " \"Currency\" = 'MAD' ");
                    table.CheckConstraint("ck_payment_date", " \"PaymentDate\" BETWEEN DATE '2000-01-01' AND DATE '2099-12-31' ");
                    table.CheckConstraint("ck_payment_method", " \"PaymentMethod\" IN ('Cash','BankTransfer','Cheque','Card','Other') ");
                    table.ForeignKey(
                        name: "FK_payments_invoices_TenantId_InvoiceId",
                        columns: x => new { x.TenantId, x.InvoiceId },
                        principalSchema: "tmspro",
                        principalTable: "invoices",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_payments_memberships_TenantId_CreatedByUserId",
                        columns: x => new { x.TenantId, x.CreatedByUserId },
                        principalSchema: "tmspro",
                        principalTable: "memberships",
                        principalColumns: new[] { "TenantId", "UserId" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "payment_idempotency",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, collation: "C"),
                    Fingerprint = table.Column<byte[]>(type: "bytea", nullable: false),
                    PaymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    WasPartial = table.Column<bool>(type: "boolean", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_payment_idempotency", x => new { x.TenantId, x.ActorId, x.Key });
                    table.CheckConstraint("ck_payment_receipt", " (\"Key\" COLLATE \"C\") ~ '^[A-Za-z0-9._~-]{16,128}$' AND octet_length(\"Fingerprint\") = 32 ");
                    table.ForeignKey(
                        name: "FK_payment_idempotency_payments_TenantId_PaymentId",
                        columns: x => new { x.TenantId, x.PaymentId },
                        principalSchema: "tmspro",
                        principalTable: "payments",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_payment_idempotency_TenantId_PaymentId",
                schema: "tmspro",
                table: "payment_idempotency",
                columns: new[] { "TenantId", "PaymentId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_payments_TenantId_CreatedByUserId",
                schema: "tmspro",
                table: "payments",
                columns: new[] { "TenantId", "CreatedByUserId" });

            migrationBuilder.CreateIndex(
                name: "IX_payments_TenantId_InvoiceId_PaymentDate_Id",
                schema: "tmspro",
                table: "payments",
                columns: new[] { "TenantId", "InvoiceId", "PaymentDate", "Id" },
                descending: new[] { false, false, true, false });

            migrationBuilder.CreateIndex(
                name: "IX_payments_TenantId_PaymentDate_Id",
                schema: "tmspro",
                table: "payments",
                columns: new[] { "TenantId", "PaymentDate", "Id" },
                descending: new[] { false, true, false });

            migrationBuilder.Sql(Payments.PaymentSql.Install);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Preserve posted payments. Use a verified isolated restore.");
        }
    }
}
