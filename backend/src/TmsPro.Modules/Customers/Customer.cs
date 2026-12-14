namespace TmsPro.Modules.Customers;

public sealed class Customer
{
    public const int ReferenceLimit = 40;
    public const int CompanyNameLimit = 160;
    public const int EmailLimit = 254;
    public const int PhoneLimit = 40;
    public const int BillingAddressLimit = 500;
    public const int TaxIdentifierLimit = 80;
    public const long MaximumVersion = 9_007_199_254_740_991;

    public Guid TenantId { get; init; }
    public Guid Id { get; init; }
    public string Reference { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string? Email { get; set; }
    public string? Phone { get; set; }
    public string? BillingAddress { get; set; }
    public string? TaxIdentifier { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public long ConcurrencyVersion { get; set; } = 1;
}
