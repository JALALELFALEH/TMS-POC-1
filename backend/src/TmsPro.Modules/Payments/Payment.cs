using TmsPro.Modules.Invoicing;

namespace TmsPro.Modules.Payments;

public sealed record Payment(Guid TenantId, Guid Id, Guid InvoiceId, decimal Amount, string Currency,
    DateOnly PaymentDate, string PaymentMethod, string? ExternalReference, string? Notes,
    DateTimeOffset CreatedAtUtc, Guid CreatedByUserId);

public sealed class InvalidPayment(string message) : Exception(message);
public sealed class Overpayment() : Exception("The amount exceeds the outstanding balance.");

public static class PaymentPolicy
{
    public const string Read = "payments.read";
    public const string Create = "payments.create";
    public const string Feature = "PAYMENTS";
    public const string Partial = "PARTIAL_PAYMENTS";
    public const int ReferenceLength = 100;
    public const int NotesLength = 500;
    public const decimal Maximum = 199_999_999_780_000m;

    public static decimal Parse(string? input, string? currency)
    {
        if (currency != InvoiceCalculator.Currency) throw new InvalidPayment("Currency must be MAD.");
        decimal value;
        try { value = InvoiceCalculator.Parse(input, 2, "Amount"); }
        catch (InvalidInvoiceInput e) { throw new InvalidPayment(e.Message); }
        if (value is <= 0 or > Maximum) throw new InvalidPayment("Amount is outside the supported range.");
        return value;
    }

    public static string Method(string? value) => value is "Cash" or "BankTransfer" or "Cheque" or "Card" or "Other"
        ? value : throw new InvalidPayment("Unsupported payment method.");
}

public sealed class Balance
{
    public decimal Outstanding { get; }
    public string Status { get; }

    public Balance(decimal total, decimal paid)
    {
        if (paid < 0 || paid > total) throw new InvalidOperationException("Inconsistent posted payment total.");
        Outstanding = total - paid;
        Status = Outstanding == 0 ? "Paid" : paid == 0 ? "Unpaid" : "PartiallyPaid";
    }

    public bool IsPartial(decimal amount)
    {
        if (amount <= 0) throw new InvalidPayment("Amount must be positive.");
        if (amount > Outstanding) throw new Overpayment();
        return amount < Outstanding;
    }
}
