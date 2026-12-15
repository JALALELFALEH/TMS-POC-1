using Microsoft.EntityFrameworkCore;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Payments;

namespace TmsPro.Infrastructure.Payments;

internal sealed record PaymentReceipt(Guid TenantId, Guid ActorId, string Key, byte[] Fingerprint,
    Guid PaymentId, bool WasPartial, DateTimeOffset CreatedAtUtc);

internal static class PaymentModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<Payment>(entity =>
        {
            entity.ToTable("payments", table =>
            {
                table.HasCheckConstraint("ck_payment_amount", """ "Amount" > 0 AND "Amount" <= 199999999780000 """);
                table.HasCheckConstraint("ck_payment_currency", """ "Currency" = 'MAD' """);
                table.HasCheckConstraint("ck_payment_method", """ "PaymentMethod" IN ('Cash','BankTransfer','Cheque','Card','Other') """);
                table.HasCheckConstraint("ck_payment_date", """ "PaymentDate" BETWEEN DATE '2000-01-01' AND DATE '2099-12-31' """);
            });
            entity.HasKey(p => new { p.TenantId, p.Id });
            entity.HasOne<Invoice>().WithMany().HasForeignKey(p => new { p.TenantId, p.InvoiceId }).OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TenantMembership>().WithMany().HasForeignKey(p => new { p.TenantId, p.CreatedByUserId }).OnDelete(DeleteBehavior.Restrict);
            entity.Property(p => p.Amount).HasPrecision(19, 2);
            entity.Property(p => p.Currency).HasMaxLength(3);
            entity.Property(p => p.PaymentMethod).HasMaxLength(16);
            entity.Property(p => p.ExternalReference).HasMaxLength(PaymentPolicy.ReferenceLength);
            entity.Property(p => p.Notes).HasMaxLength(PaymentPolicy.NotesLength);
            entity.HasIndex(p => new { p.TenantId, p.InvoiceId, p.PaymentDate, p.Id }).IsDescending(false, false, true, false);
            entity.HasIndex(p => new { p.TenantId, p.PaymentDate, p.Id }).IsDescending(false, true, false);
        });

        // Operation scope is implicit: this table contains only payments.create.
        model.Entity<PaymentReceipt>(entity =>
        {
            entity.ToTable("payment_idempotency", table => table.HasCheckConstraint("ck_payment_receipt",
                """ ("Key" COLLATE "C") ~ '^[A-Za-z0-9._~-]{16,128}$' AND octet_length("Fingerprint") = 32 """));
            entity.HasKey(r => new { r.TenantId, r.ActorId, r.Key });
            entity.Property(r => r.Key).HasMaxLength(128).UseCollation("C");
            entity.HasOne<Payment>().WithOne().HasForeignKey<PaymentReceipt>(r => new { r.TenantId, r.PaymentId })
                .OnDelete(DeleteBehavior.Restrict);
        });
    }
}
