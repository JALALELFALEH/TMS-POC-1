using System.Globalization;
using System.Text.Json;
using TmsPro.Api.Invoices;
using TmsPro.Modules.Invoicing;
using Xunit;
using static TmsPro.Modules.Invoicing.InvoiceCalculator;

namespace TmsPro.Invoicing.UnitTests;

public sealed class InvoiceCalculatorTests
{
    [Theory]
    [InlineData("3", "1250", "20", "3750.00", "750.00", "4500.00")]
    [InlineData("2.375", "125.4567", "20", "297.96", "59.59", "357.55")]
    [InlineData("1", "10.0050", "20", "10.01", "2.00", "12.01")]
    [InlineData("1", "0.0500", "10", "0.05", "0.01", "0.06")]
    [InlineData("2", "100", "0", "200.00", "0.00", "200.00")]
    [InlineData("3", "0", "20", "0.00", "0.00", "0.00")]
    public void ApprovedVectors(string quantity, string unitPrice, string tax, string net, string taxAmount, string gross)
    {
        var calculation = Calculate("MAD", [new(Parse(quantity, 3, "Quantity"), Parse(unitPrice, 4, "Price"), Parse(tax, 2, "Tax"))]);
        var expected = new Amounts(Decimal(net), Decimal(taxAmount), Decimal(gross));
        Assert.Equal(expected, Assert.Single(calculation.Lines));
        Assert.Equal(expected, calculation.Total);
        Assert.Equal(gross, Format(calculation.Total.IncludingTax, 2));
    }

    [Fact]
    public void ThreeTaxMidpointsRoundPerLine()
    {
        var result = Calculate("MAD", [new(1, 0.05m, 10), new(1, 0.05m, 10), new(1, 0.05m, 10)]);
        Assert.Equal(new Amounts(0.15m, 0.03m, 0.18m), result.Total);
        Assert.NotEqual(decimal.Round(0.15m * 0.1m, 2, MidpointRounding.AwayFromZero), result.Total.Tax);
    }

    [Fact]
    public void MultipleTaxRatesCrossFootWithLines()
    {
        var result = Calculate("MAD", [new(2, 100, 20), new(0.500m, 10, 10), new(1, 20, 0)]);
        Assert.Equal(new Amounts(225m, 40.50m, 265.50m), result.Total);
        Assert.Equal(result.Total.ExcludingTax, result.Lines.Sum(line => line.ExcludingTax));
        Assert.Equal(result.Total.Tax, result.Lines.Sum(line => line.Tax));
        Assert.Equal(result.Total.IncludingTax, result.Lines.Sum(line => line.IncludingTax));
    }

    [Fact]
    public void AllMaximumLinesFitTheStorageContract()
    {
        var max = new LineInput(999999.999m, 999999.9999m, 100.00m);
        var result = Calculate("MAD", Enumerable.Repeat(max, 100).ToArray());
        Assert.Equal(100, result.Lines.Count);
        Assert.All(result.Lines, line => Assert.Equal(new Amounts(999999998900m, 999999998900m, 1999999997800m), line));
        Assert.Equal(new Amounts(99999999890000m, 99999999890000m, 199999999780000m), result.Total);
        Assert.True(result.Total.IncludingTax <= 99999999999999999.99m);
    }

    [Theory]
    [InlineData("-1", "1", "20")]
    [InlineData("0", "1", "20")]
    [InlineData("1", "-1", "20")]
    [InlineData("1", "1", "-1")]
    [InlineData("1", "1", "100.01")]
    [InlineData("1.0000", "1", "20")]
    [InlineData("1", "1.00000", "20")]
    [InlineData("1", "1", "20.000")]
    [InlineData("1000000", "1", "20")]
    [InlineData("1", "1000000", "20")]
    [InlineData("79228162514264337593543950335", "1000000", "20")]
    public void RejectsInvalidValuesBeforeMultiplication(string quantity, string price, string rate) =>
        Assert.Throws<InvalidInvoiceInput>(() => Calculate("MAD", [new(Decimal(quantity), Decimal(price), Decimal(rate))]));

    [Theory]
    [InlineData("1.0000", 3)]
    [InlineData("1.00000", 4)]
    [InlineData("20.000", 2)]
    [InlineData("9999999999999999999999999999999999999", 3)]
    [InlineData("1e1", 3)]
    [InlineData("1,25", 3)]
    [InlineData("+1", 3)]
    [InlineData("-0", 3)]
    [InlineData(" 1", 3)]
    [InlineData(".1", 3)]
    [InlineData("1.", 3)]
    public void RejectsInvalidDecimalStrings(string value, int scale) =>
        Assert.Throws<InvalidInvoiceInput>(() => Parse(value, scale, "Value"));

    [Theory]
    [InlineData(0)]
    [InlineData(101)]
    public void RejectsLineCountsOutsideBound(int count) =>
        Assert.Throws<InvalidInvoiceInput>(() => Calculate("MAD", Enumerable.Repeat(new LineInput(1, 1, 0), count).ToArray()));

    [Fact]
    public void RejectsUnsupportedCurrency() => Assert.Throws<InvalidInvoiceInput>(() => Calculate("EUR", [new(1, 2, 0)]));

    [Theory]
    [InlineData("""{"totalIncludingTax":"0.01"}""")]
    [InlineData("""{"lines":[{"description":"Service","quantity":"1","unitPriceExcludingTax":"2","taxRate":"0","lineTaxAmount":"100.00"}]}""")]
    [InlineData("""{"lines":[{"quantity":1}]}""")]
    public void WriteContractRejectsSuppliedTotalsOrNumericLiterals(string json) =>
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<CreateInvoice>(json, JsonSerializerOptions.Web));

    private static decimal Decimal(string input) => decimal.Parse(input, CultureInfo.InvariantCulture);
}
