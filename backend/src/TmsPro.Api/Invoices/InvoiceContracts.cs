using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.Json.Serialization;
using TmsPro.Api.Access;
using TmsPro.Modules.Invoicing;
using static TmsPro.Modules.Invoicing.InvoiceCalculator;

namespace TmsPro.Api.Invoices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record LineRequest(
    string? Description,
    [property: RegularExpression(@"^[0-9]+(\.[0-9]{1,3})?$"), MaxLength(18)] string? Quantity,
    [property: RegularExpression(@"^[0-9]+(\.[0-9]{1,4})?$"), MaxLength(18)] string? UnitPriceExcludingTax,
    [property: RegularExpression(@"^[0-9]+(\.[0-9]{1,2})?$"), MaxLength(18)] string? TaxRate);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CreateInvoice(Guid? CustomerId, string? Currency, DateOnly? InvoiceDate, LineRequest?[]? Lines);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record UpdateInvoice(long? ConcurrencyVersion, Guid? CustomerId, DateOnly? InvoiceDate, LineRequest?[]? Lines);

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ValidateInvoice(long? ConcurrencyVersion);

internal sealed record CalculatedLine(string Description, LineInput Input, Amounts Amounts);

internal sealed record CalculatedDraft(Amounts Total, CalculatedLine[] Lines)
{
    internal static CalculatedDraft From(string? currency, LineRequest?[]? lines)
    {
        if (lines is null || lines.Length is < 1 or > MaximumLines)
            throw new InvalidInvoiceInput("An invoice must have 1 to 100 lines.");
        var descriptions = new string[lines.Length];
        var inputs = new LineInput[lines.Length];
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i] ?? throw new InvalidInvoiceInput("Invoice lines cannot be null.");
            var description = line.Description?.Trim();
            if (string.IsNullOrEmpty(description) || description.Length > MaximumDescriptionLength || description.Any(char.IsControl))
                throw new InvalidInvoiceInput("Line description must contain 1 to 500 characters without control characters.");
            descriptions[i] = description;
            inputs[i] = new LineInput(Parse(line.Quantity, 3, "Quantity"),
                Parse(line.UnitPriceExcludingTax, 4, "Unit price"), Parse(line.TaxRate, 2, "Tax rate"));
        }
        var amounts = Calculate(currency ?? "", inputs);
        return new CalculatedDraft(amounts.Total, inputs.Select((input, i) =>
            new CalculatedLine(descriptions[i], input, amounts.Lines[i])).ToArray());
    }
}

internal sealed record InvoiceHeader(Guid Id, Guid CustomerId, string Currency, string Status, DateOnly InvoiceDate,
    string? InvoiceNumber, string TotalExcludingTax, string TotalTax, string TotalIncludingTax,
    long ConcurrencyVersion, DateTimeOffset CreatedAtUtc, DateTimeOffset UpdatedAtUtc, DateTimeOffset? ValidatedAtUtc,
    Guid CreatedByUserId, Guid? ValidatedByUserId)
{
    internal static InvoiceHeader From(Invoice row) =>
        new(row.Id, row.CustomerId, row.Currency, row.Status.ToString(), row.InvoiceDate, row.InvoiceNumber,
            Format(row.TotalExcludingTax, 2), Format(row.TotalTax, 2), Format(row.TotalIncludingTax, 2),
            row.ConcurrencyVersion, row.CreatedAtUtc, row.UpdatedAtUtc, row.ValidatedAtUtc, row.CreatedByUserId, row.ValidatedByUserId);
}

internal sealed record InvoiceLineView(Guid Id, int Position, string Description, string Quantity, string UnitPriceExcludingTax,
    string TaxRate, string LineTotalExcludingTax, string LineTaxAmount, string LineTotalIncludingTax)
{
    internal static InvoiceLineView From(InvoiceLine row) => new(row.Id, row.Position, row.Description,
        Format(row.Quantity, 3), Format(row.UnitPriceExcludingTax, 4), Format(row.TaxRate, 2),
        Format(row.LineTotalExcludingTax, 2), Format(row.LineTaxAmount, 2), Format(row.LineTotalIncludingTax, 2));
}

internal sealed record InvoiceDetail(InvoiceHeader Invoice, InvoiceLineView[] Lines, BillingSnapshot? CustomerBillingSnapshot)
{
    internal static InvoiceDetail From(Invoice row) => new(InvoiceHeader.From(row),
        row.Lines.OrderBy(line => line.Position).Select(InvoiceLineView.From).ToArray(),
        row.CustomerBillingSnapshot is null ? null : JsonSerializer.Deserialize<BillingSnapshot>(row.CustomerBillingSnapshot, JsonSerializerOptions.Web));
}

internal sealed record InvoicePage(int Page, int PageSize, bool HasMore, InvoiceHeader[] Items);

internal static class InvoiceInputs
{
    internal static DateOnly Date(DateOnly? date)
    {
        if (date is not DateOnly value || value < InvoicePolicy.EarliestDate || value > InvoicePolicy.LatestDate)
            throw new AccessProblem(400, "Invoice date must be between 2000-01-01 and 2099-12-31.");
        return value;
    }

    internal static long Version(long? actual) => actual is >= 1 and <= InvoicePolicy.MaximumVersion
        ? actual.Value : throw new AccessProblem(400, "A valid concurrencyVersion is required.");

    internal static string Key(string? key)
    {
        if (key is null || key.Length is < 16 or > 128 ||
            key.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '~' or '-')))
            throw new AccessProblem(400, "Supply an Idempotency-Key of 16 to 128 ASCII letters, digits, or . _ ~ -.");
        return key;
    }
}
