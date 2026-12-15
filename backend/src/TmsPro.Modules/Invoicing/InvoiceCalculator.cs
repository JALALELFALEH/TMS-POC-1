using System.Globalization;

namespace TmsPro.Modules.Invoicing;

public sealed record LineInput(decimal Quantity, decimal UnitPriceExcludingTax, decimal TaxRate);
public sealed record Amounts(decimal ExcludingTax, decimal Tax, decimal IncludingTax);
public sealed record Calculation(Amounts Total, IReadOnlyList<Amounts> Lines);
public sealed class InvalidInvoiceInput(string message) : Exception(message);

public static class InvoiceCalculator
{
    public const string Currency = "MAD";
    public const int MaximumLines = 100;
    public const decimal MaximumQuantity = 999_999.999m;
    public const decimal MaximumUnitPrice = 999_999.9999m;
    public const int MaximumDescriptionLength = 500;

    public static Calculation Calculate(string currency, IReadOnlyList<LineInput> inputs)
    {
        if (!string.Equals(currency, Currency, StringComparison.Ordinal))
            throw new InvalidInvoiceInput("Currency must be MAD.");
        if (inputs.Count is < 1 or > MaximumLines)
            throw new InvalidInvoiceInput("An invoice must have 1 to 100 lines.");

        var lines = new Amounts[inputs.Count];
        decimal net = 0;
        decimal tax = 0;
        for (var i = 0; i < inputs.Count; i++)
        {
            var input = inputs[i];
            Check(input.Quantity, 0.001m, MaximumQuantity, 3, "Quantity");
            Check(input.UnitPriceExcludingTax, 0, MaximumUnitPrice, 4, "Unit price");
            Check(input.TaxRate, 0, 100, 2, "Tax rate");
            var lineNet = Round(input.Quantity * input.UnitPriceExcludingTax);
            var lineTax = Round(lineNet * input.TaxRate / 100m);
            lines[i] = new Amounts(lineNet, lineTax, lineNet + lineTax);
            net += lineNet;
            tax += lineTax;
        }
        return new Calculation(new Amounts(net, tax, net + tax), lines);
    }

    public static decimal Parse(string? value, int maximumScale, string name)
    {
        if (string.IsNullOrEmpty(value) || value.Length > 18)
            throw new InvalidInvoiceInput($"{name} must be an invariant decimal string.");
        var point = value.IndexOf('.');
        if (point == 0 || point == value.Length - 1 ||
            (point >= 0 && value.Length - point - 1 > maximumScale) ||
            value.Any(c => c != '.' && !char.IsAsciiDigit(c)) ||
            !decimal.TryParse(value, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var amount))
            throw new InvalidInvoiceInput($"{name} must be an invariant decimal string with at most {maximumScale} fractional digits.");
        return amount;
    }

    public static string Format(decimal value, int scale) =>
        value.ToString($"F{scale}", CultureInfo.InvariantCulture);

    private static void Check(decimal value, decimal minimum, decimal maximum, int scale, string name)
    {
        var actualScale = (decimal.GetBits(value)[3] >> 16) & 0xff;
        if (value < minimum || value > maximum || actualScale > scale)
            throw new InvalidInvoiceInput($"{name} is outside the permitted range or precision.");
    }

    private static decimal Round(decimal value) => decimal.Round(value, 2, MidpointRounding.AwayFromZero);
}
