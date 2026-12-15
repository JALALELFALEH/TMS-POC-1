using System;
using Microsoft.EntityFrameworkCore.Migrations;
using TmsPro.Infrastructure.Invoices;

#nullable disable

namespace TmsPro.Infrastructure.Access.Migrations
{
    /// <inheritdoc />
    public partial class InvoiceEngine : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "invoice_number_counters",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    NumberingYear = table.Column<int>(type: "integer", nullable: false),
                    LastAllocatedNumber = table.Column<int>(type: "integer", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoice_number_counters", x => new { x.TenantId, x.NumberingYear });
                    table.CheckConstraint("ck_invoice_counter", " \"NumberingYear\" BETWEEN 2000 AND 2099 AND \"LastAllocatedNumber\" BETWEEN 1 AND 999999 ");
                    table.ForeignKey(
                        name: "FK_invoice_number_counters_tenants_TenantId",
                        column: x => x.TenantId,
                        principalSchema: "tmspro",
                        principalTable: "tenants",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoices",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    CustomerId = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceNumber = table.Column<string>(type: "character varying(15)", maxLength: 15, nullable: true),
                    Currency = table.Column<string>(type: "character varying(3)", maxLength: 3, nullable: false),
                    Status = table.Column<string>(type: "character varying(9)", maxLength: 9, nullable: false),
                    InvoiceDate = table.Column<DateOnly>(type: "date", nullable: false),
                    CustomerBillingSnapshot = table.Column<string>(type: "jsonb", nullable: true),
                    TotalExcludingTax = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalTax = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    TotalIncludingTax = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    UpdatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ValidatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    CreatedByUserId = table.Column<Guid>(type: "uuid", nullable: false),
                    ValidatedByUserId = table.Column<Guid>(type: "uuid", nullable: true),
                    ConcurrencyVersion = table.Column<long>(type: "bigint", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoices", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("ck_invoice_amounts", "\"TotalExcludingTax\" BETWEEN 0 AND 99999999890000.00\nAND \"TotalTax\" BETWEEN 0 AND \"TotalExcludingTax\"\nAND \"TotalIncludingTax\" = \"TotalExcludingTax\" + \"TotalTax\"");
                    table.CheckConstraint("ck_invoice_currency", " \"Currency\" = 'MAD' ");
                    table.CheckConstraint("ck_invoice_date", " \"InvoiceDate\" BETWEEN DATE '2000-01-01' AND DATE '2099-12-31' ");
                    table.CheckConstraint("ck_invoice_lifecycle", "(\"Status\" = 'Draft' AND \"InvoiceNumber\" IS NULL AND \"CustomerBillingSnapshot\" IS NULL\n    AND \"ValidatedAtUtc\" IS NULL AND \"ValidatedByUserId\" IS NULL)\nOR (\"Status\" = 'Validated' AND \"InvoiceNumber\" IS NOT NULL\n    AND \"InvoiceNumber\" ~ '^FAC-[0-9]{4}-[0-9]{6}$'\n    AND substring(\"InvoiceNumber\", 5, 4) = to_char(\"InvoiceDate\", 'YYYY')\n    AND right(\"InvoiceNumber\", 6) <> '000000'\n    AND \"CustomerBillingSnapshot\" IS NOT NULL\n    AND jsonb_typeof(\"CustomerBillingSnapshot\") = 'object'\n    AND \"ValidatedAtUtc\" IS NOT NULL AND \"ValidatedByUserId\" IS NOT NULL)");
                    table.CheckConstraint("ck_invoice_version", " \"ConcurrencyVersion\" BETWEEN 1 AND 9007199254740991 ");
                    table.ForeignKey(
                        name: "FK_invoices_clients_TenantId_CustomerId",
                        columns: x => new { x.TenantId, x.CustomerId },
                        principalSchema: "tmspro",
                        principalTable: "clients",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_invoices_users_CreatedByUserId",
                        column: x => x.CreatedByUserId,
                        principalSchema: "tmspro",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_invoices_users_ValidatedByUserId",
                        column: x => x.ValidatedByUserId,
                        principalSchema: "tmspro",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_idempotency",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    ActorId = table.Column<Guid>(type: "uuid", nullable: false),
                    Operation = table.Column<string>(type: "character varying(32)", maxLength: 32, nullable: false),
                    Key = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false, collation: "C"),
                    Fingerprint = table.Column<byte[]>(type: "bytea", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Response = table.Column<string>(type: "jsonb", nullable: false),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoice_idempotency", x => new { x.TenantId, x.ActorId, x.Operation, x.Key });
                    table.CheckConstraint("ck_invoice_receipt", "(\"Key\" COLLATE \"C\") ~ '^[A-Za-z0-9._~-]{16,128}$' AND octet_length(\"Fingerprint\") = 32\nAND \"Operation\" IN ('invoices.create', 'invoices.validate') AND jsonb_typeof(\"Response\") = 'object'");
                    table.ForeignKey(
                        name: "FK_invoice_idempotency_invoices_TenantId_InvoiceId",
                        columns: x => new { x.TenantId, x.InvoiceId },
                        principalSchema: "tmspro",
                        principalTable: "invoices",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_invoice_idempotency_users_ActorId",
                        column: x => x.ActorId,
                        principalSchema: "tmspro",
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "invoice_lines",
                schema: "tmspro",
                columns: table => new
                {
                    TenantId = table.Column<Guid>(type: "uuid", nullable: false),
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    InvoiceId = table.Column<Guid>(type: "uuid", nullable: false),
                    Position = table.Column<int>(type: "integer", nullable: false),
                    Description = table.Column<string>(type: "character varying(500)", maxLength: 500, nullable: false),
                    Quantity = table.Column<decimal>(type: "numeric(9,3)", precision: 9, scale: 3, nullable: false),
                    UnitPriceExcludingTax = table.Column<decimal>(type: "numeric(10,4)", precision: 10, scale: 4, nullable: false),
                    TaxRate = table.Column<decimal>(type: "numeric(5,2)", precision: 5, scale: 2, nullable: false),
                    LineTotalExcludingTax = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    LineTaxAmount = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false),
                    LineTotalIncludingTax = table.Column<decimal>(type: "numeric(19,2)", precision: 19, scale: 2, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_invoice_lines", x => new { x.TenantId, x.Id });
                    table.CheckConstraint("ck_invoice_line_amounts", "\"LineTotalExcludingTax\" = round(\"Quantity\" * \"UnitPriceExcludingTax\", 2)\nAND \"LineTaxAmount\" = round(\"LineTotalExcludingTax\" * \"TaxRate\" / 100, 2)\nAND \"LineTotalIncludingTax\" = \"LineTotalExcludingTax\" + \"LineTaxAmount\"");
                    table.CheckConstraint("ck_invoice_line_input", "\"Position\" BETWEEN 1 AND 100 AND length(btrim(\"Description\")) > 0\nAND \"Quantity\" BETWEEN 0.001 AND 999999.999\nAND \"UnitPriceExcludingTax\" BETWEEN 0 AND 999999.9999\nAND \"TaxRate\" BETWEEN 0 AND 100");
                    table.ForeignKey(
                        name: "FK_invoice_lines_invoices_TenantId_InvoiceId",
                        columns: x => new { x.TenantId, x.InvoiceId },
                        principalSchema: "tmspro",
                        principalTable: "invoices",
                        principalColumns: new[] { "TenantId", "Id" },
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_invoice_idempotency_ActorId",
                schema: "tmspro",
                table: "invoice_idempotency",
                column: "ActorId");

            migrationBuilder.CreateIndex(
                name: "IX_invoice_idempotency_TenantId_InvoiceId",
                schema: "tmspro",
                table: "invoice_idempotency",
                columns: new[] { "TenantId", "InvoiceId" });

            migrationBuilder.CreateIndex(
                name: "IX_invoice_lines_TenantId_InvoiceId_Position",
                schema: "tmspro",
                table: "invoice_lines",
                columns: new[] { "TenantId", "InvoiceId", "Position" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_invoices_CreatedByUserId",
                schema: "tmspro",
                table: "invoices",
                column: "CreatedByUserId");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_TenantId_CustomerId_InvoiceDate_Id",
                schema: "tmspro",
                table: "invoices",
                columns: new[] { "TenantId", "CustomerId", "InvoiceDate", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_invoices_TenantId_InvoiceDate_Id",
                schema: "tmspro",
                table: "invoices",
                columns: new[] { "TenantId", "InvoiceDate", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_invoices_TenantId_InvoiceNumber",
                schema: "tmspro",
                table: "invoices",
                columns: new[] { "TenantId", "InvoiceNumber" },
                unique: true,
                filter: " \"InvoiceNumber\" IS NOT NULL ");

            migrationBuilder.CreateIndex(
                name: "IX_invoices_TenantId_Status_InvoiceDate_Id",
                schema: "tmspro",
                table: "invoices",
                columns: new[] { "TenantId", "Status", "InvoiceDate", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_invoices_ValidatedByUserId",
                schema: "tmspro",
                table: "invoices",
                column: "ValidatedByUserId");

            migrationBuilder.Sql(InvoiceSql.Install);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            throw new NotSupportedException("Financial data must not be dropped by a downgrade; use a verified isolated restore.");
        }
    }
}
