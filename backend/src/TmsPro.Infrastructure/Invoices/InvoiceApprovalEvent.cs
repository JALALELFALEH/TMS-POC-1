using Microsoft.EntityFrameworkCore;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.Invoicing;

namespace TmsPro.Infrastructure.Invoices;

internal sealed class InvoiceApprovalEvent
{
    public Guid TenantId { get; init; }
    public Guid InvoiceId { get; init; }
    public long Revision { get; init; }
    public string PolicyVersion { get; init; } = "";
    public bool IsApproval { get; init; }
    public Guid ActorId { get; init; }
    public decimal TotalIncludingTax { get; init; }
    public DateTimeOffset OccurredAtUtc { get; init; }

    internal static void Configure(ModelBuilder model) =>
        model.Entity<InvoiceApprovalEvent>(entity =>
        {
            entity.ToTable("invoice_approval_events", table => table.HasCheckConstraint(
                "ck_invoice_approval_event", """
                "Revision" > 0 AND "TotalIncludingTax" > 0
                AND "PolicyVersion" COLLATE "C" ~ '^[1-9][0-9]*(:[1-9][0-9]*){3}$'
                """));
            entity.HasKey(row => new { row.TenantId, row.InvoiceId, row.Revision, row.PolicyVersion, row.IsApproval });
            entity.Property(row => row.PolicyVersion).HasMaxLength(80);
            entity.Property(row => row.TotalIncludingTax).HasPrecision(19, 2);
            entity.HasOne<Invoice>().WithMany().HasForeignKey(row => new { row.TenantId, Id = row.InvoiceId })
                .OnDelete(DeleteBehavior.Restrict);
            entity.HasOne<TenantMembership>().WithMany().HasForeignKey(row => new { row.TenantId, UserId = row.ActorId })
                .OnDelete(DeleteBehavior.Restrict);
        });
}
