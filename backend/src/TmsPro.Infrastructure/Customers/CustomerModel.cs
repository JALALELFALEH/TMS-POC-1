using Microsoft.EntityFrameworkCore;
using TmsPro.Modules.Customers;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Infrastructure.Customers;

internal static class CustomerModel
{
    internal static void Configure(ModelBuilder model)
    {
        model.Entity<Customer>(entity =>
        {
            entity.ToTable("clients", table =>
            {
                table.HasCheckConstraint("ck_clients_reference", """("Reference" COLLATE "C") ~ '^[A-Z0-9][A-Z0-9._-]*$'""");
                table.HasCheckConstraint("ck_clients_company_name", """length(btrim("CompanyName")) > 0""");
                table.HasCheckConstraint("ck_clients_version", $""" "ConcurrencyVersion" BETWEEN 1 AND {Customer.MaximumVersion} """);
            });
            entity.HasKey(row => new { row.TenantId, row.Id });
            entity.Property(row => row.Id).ValueGeneratedNever();
            entity.HasOne<Tenant>().WithMany().HasForeignKey(row => row.TenantId).OnDelete(DeleteBehavior.Restrict);
            entity.Property(row => row.Reference).HasMaxLength(Customer.ReferenceLimit).UseCollation("C");
            entity.Property(row => row.CompanyName).HasMaxLength(Customer.CompanyNameLimit);
            entity.Property(row => row.Email).HasMaxLength(Customer.EmailLimit);
            entity.Property(row => row.Phone).HasMaxLength(Customer.PhoneLimit);
            entity.Property(row => row.BillingAddress).HasMaxLength(Customer.BillingAddressLimit);
            entity.Property(row => row.TaxIdentifier).HasMaxLength(Customer.TaxIdentifierLimit);
            entity.Property(row => row.ConcurrencyVersion).IsConcurrencyToken();
            entity.HasIndex(row => new { row.TenantId, row.Reference }).IsUnique();
            entity.HasIndex(row => new { row.TenantId, row.CompanyName, row.Id });
            entity.HasIndex(row => new { row.TenantId, row.IsActive, row.Reference, row.Id });
        });
    }
}
