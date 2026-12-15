using Microsoft.EntityFrameworkCore;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.Customers;
using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Infrastructure.Invoices;

internal sealed class InvoiceNumberCounter
{
    public Guid TenantId { get; set; }
    public int NumberingYear { get; set; }
    public int LastAllocatedNumber { get; set; }
}

internal sealed class InvoiceReceipt
{
    public Guid TenantId { get; set; }
    public Guid ActorId { get; set; }
    public string Operation { get; set; } = "";
    public string Key { get; set; } = "";
    public byte[] Fingerprint { get; set; } = [];
    public Guid InvoiceId { get; set; }
    public string Response { get; set; } = "";
    public DateTimeOffset CreatedAtUtc { get; set; }
}

internal static class InvoiceModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<Invoice>(entity =>
        {
            entity.ToTable("invoices", table =>
            {
                table.HasCheckConstraint("ck_invoice_currency", """ "Currency" = 'MAD' """);
                table.HasCheckConstraint("ck_invoice_date", """ "InvoiceDate" BETWEEN DATE '2000-01-01' AND DATE '2099-12-31' """);
                table.HasCheckConstraint("ck_invoice_amounts", """
                    "TotalExcludingTax" BETWEEN 0 AND 99999999890000.00
                    AND "TotalTax" BETWEEN 0 AND "TotalExcludingTax"
                    AND "TotalIncludingTax" = "TotalExcludingTax" + "TotalTax"
                    """);
                table.HasCheckConstraint("ck_invoice_version", """ "ConcurrencyVersion" BETWEEN 1 AND 9007199254740991 """);
                table.HasCheckConstraint("ck_invoice_lifecycle", """
                    ("Status" = 'Draft' AND "InvoiceNumber" IS NULL AND "CustomerBillingSnapshot" IS NULL
                        AND "ValidatedAtUtc" IS NULL AND "ValidatedByUserId" IS NULL)
                    OR ("Status" = 'Validated' AND "InvoiceNumber" IS NOT NULL
                        AND "InvoiceNumber" ~ '^FAC-[0-9]{4}-[0-9]{6}$'
                        AND substring("InvoiceNumber", 5, 4) = to_char("InvoiceDate", 'YYYY')
                        AND right("InvoiceNumber", 6) <> '000000'
                        AND "CustomerBillingSnapshot" IS NOT NULL
                        AND jsonb_typeof("CustomerBillingSnapshot") = 'object'
                        AND "ValidatedAtUtc" IS NOT NULL AND "ValidatedByUserId" IS NOT NULL)
                    """);
            });
            entity.HasKey(row => new { row.TenantId, row.Id });
            entity.HasOne<Customer>().WithMany().HasForeignKey(row => new { row.TenantId, row.CustomerId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.CreatedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.ValidatedByUserId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(row => row.Currency).HasMaxLength(3);
            entity.Property(row => row.Status).HasConversion<string>().HasMaxLength(9);
            entity.Property(row => row.InvoiceNumber).HasMaxLength(15);
            entity.Property(row => row.CustomerBillingSnapshot).HasColumnType("jsonb");
            entity.Property(row => row.TotalExcludingTax).HasPrecision(19, 2);
            entity.Property(row => row.TotalTax).HasPrecision(19, 2);
            entity.Property(row => row.TotalIncludingTax).HasPrecision(19, 2);
            entity.Property(row => row.ConcurrencyVersion).IsConcurrencyToken();
            entity.HasIndex(row => new { row.TenantId, row.InvoiceNumber }).IsUnique().HasFilter(""" "InvoiceNumber" IS NOT NULL """);
            entity.HasIndex(row => new { row.TenantId, row.InvoiceDate, row.Id });
            entity.HasIndex(row => new { row.TenantId, row.CustomerId, row.InvoiceDate, row.Id });
            entity.HasIndex(row => new { row.TenantId, row.Status, row.InvoiceDate, row.Id });
        });

        model.Entity<InvoiceLine>(entity =>
        {
            entity.ToTable("invoice_lines", table =>
            {
                table.HasCheckConstraint("ck_invoice_line_input", """
                    "Position" BETWEEN 1 AND 100 AND length(btrim("Description")) > 0
                    AND "Quantity" BETWEEN 0.001 AND 999999.999
                    AND "UnitPriceExcludingTax" BETWEEN 0 AND 999999.9999
                    AND "TaxRate" BETWEEN 0 AND 100
                    """);
                table.HasCheckConstraint("ck_invoice_line_amounts", """
                    "LineTotalExcludingTax" = round("Quantity" * "UnitPriceExcludingTax", 2)
                    AND "LineTaxAmount" = round("LineTotalExcludingTax" * "TaxRate" / 100, 2)
                    AND "LineTotalIncludingTax" = "LineTotalExcludingTax" + "LineTaxAmount"
                    """);
            });
            entity.HasKey(row => new { row.TenantId, row.Id });
            entity.HasOne<Invoice>().WithMany(row => row.Lines)
                .HasForeignKey(row => new { row.TenantId, row.InvoiceId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasIndex(row => new { row.TenantId, row.InvoiceId, row.Position }).IsUnique();
            entity.Property(row => row.Description).HasMaxLength(InvoiceCalculator.MaximumDescriptionLength);
            entity.Property(row => row.Quantity).HasPrecision(9, 3);
            entity.Property(row => row.UnitPriceExcludingTax).HasPrecision(10, 4);
            entity.Property(row => row.TaxRate).HasPrecision(5, 2);
            entity.Property(row => row.LineTotalExcludingTax).HasPrecision(19, 2);
            entity.Property(row => row.LineTaxAmount).HasPrecision(19, 2);
            entity.Property(row => row.LineTotalIncludingTax).HasPrecision(19, 2);
        });

        model.Entity<InvoiceNumberCounter>(entity =>
        {
            entity.ToTable("invoice_number_counters", table => table.HasCheckConstraint("ck_invoice_counter",
                """ "NumberingYear" BETWEEN 2000 AND 2099 AND "LastAllocatedNumber" BETWEEN 1 AND 999999 """));
            entity.HasKey(row => new { row.TenantId, row.NumberingYear });
            entity.HasOne<Tenant>().WithMany().HasForeignKey(row => row.TenantId).OnDelete(DeleteBehavior.Restrict);
        });

        model.Entity<InvoiceReceipt>(entity =>
        {
            entity.ToTable("invoice_idempotency", table => table.HasCheckConstraint("ck_invoice_receipt", """
                ("Key" COLLATE "C") ~ '^[A-Za-z0-9._~-]{16,128}$' AND octet_length("Fingerprint") = 32
                AND "Operation" IN ('invoices.create', 'invoices.validate') AND jsonb_typeof("Response") = 'object'
                """));
            entity.HasKey(row => new { row.TenantId, row.ActorId, row.Operation, row.Key });
            entity.HasOne<ApplicationUser>().WithMany().HasForeignKey(row => row.ActorId).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<Invoice>().WithMany().HasForeignKey(row => new { row.TenantId, row.InvoiceId }).OnDelete(DeleteBehavior.Restrict);
            entity.Property(row => row.Operation).HasMaxLength(32);
            entity.Property(row => row.Key).HasMaxLength(128).UseCollation("C");
            entity.Property(row => row.Response).HasColumnType("jsonb");
        });
    }
}
