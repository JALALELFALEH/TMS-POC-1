namespace TmsPro.Modules.Invoicing;

public enum InvoiceStatus { Draft, Validated }

public static class InvoicePolicy
{
    public const string Feature = "INVOICING";
    public const string Read = "invoices.read";
    public const string Create = "invoices.create";
    public const string Update = "invoices.update";
    public const string Validate = "invoices.validate";
    public const long MaximumVersion = 9_007_199_254_740_991;
    public const int MaximumCounter = 999_999;
    public static readonly DateOnly EarliestDate = new(2000, 1, 1);
    public static readonly DateOnly LatestDate = new(2099, 12, 31);
}

public sealed record BillingSnapshot(string Reference, string CompanyName, string? BillingAddress, string? TaxIdentifier);

public sealed class Invoice
{
    public Guid TenantId { get; init; }
    public Guid Id { get; init; }
    public Guid CustomerId { get; set; }
    public string? InvoiceNumber { get; set; }
    public string Currency { get; init; } = InvoiceCalculator.Currency;
    public InvoiceStatus Status { get; set; }
    public DateOnly InvoiceDate { get; set; }
    public string? CustomerBillingSnapshot { get; set; }
    public decimal TotalExcludingTax { get; set; }
    public decimal TotalTax { get; set; }
    public decimal TotalIncludingTax { get; set; }
    public DateTimeOffset CreatedAtUtc { get; init; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
    public DateTimeOffset? ValidatedAtUtc { get; set; }
    public Guid CreatedByUserId { get; init; }
    public Guid? ValidatedByUserId { get; set; }
    public long ConcurrencyVersion { get; set; } = 1;
    public List<InvoiceLine> Lines { get; } = [];
}

public sealed class InvoiceLine
{
    public Guid TenantId { get; init; }
    public Guid Id { get; init; }
    public Guid InvoiceId { get; init; }
    public int Position { get; init; }
    public string Description { get; set; } = "";
    public decimal Quantity { get; set; }
    public decimal UnitPriceExcludingTax { get; set; }
    public decimal TaxRate { get; set; }
    public decimal LineTotalExcludingTax { get; set; }
    public decimal LineTaxAmount { get; set; }
    public decimal LineTotalIncludingTax { get; set; }
}
