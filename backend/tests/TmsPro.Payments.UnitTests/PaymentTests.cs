using TmsPro.Modules.Payments;
using Xunit;

namespace TmsPro.Payments.UnitTests;

public class PaymentTests
{
    [Theory]
    [InlineData("-1")]
    [InlineData("0")]
    [InlineData("0.00")]
    [InlineData("0.001")]
    [InlineData("1.000")]
    [InlineData("1e1")]
    [InlineData("1,2")]
    [InlineData("199999999780000.01")]
    [InlineData(null)]
    public void InvalidAmount(string? amount) =>
        Assert.Throws<InvalidPayment>(() => PaymentPolicy.Parse(amount, "MAD"));

    [Fact]
    public void CurrencyMismatch() => Assert.Throws<InvalidPayment>(() => PaymentPolicy.Parse("1", "EUR"));

    [Fact]
    public void MaximumInvoice() =>
        Assert.Equal(199999999780000m, PaymentPolicy.Parse("199999999780000.00", "MAD"));

    [Theory]
    [InlineData(0, 0, "Paid", 0)]
    [InlineData(100, 0, "Unpaid", 100)]
    [InlineData(100, 90, "PartiallyPaid", 10)]
    [InlineData(100, 100, "Paid", 0)]
    public void DerivedStatus(int total, int paid, string status, int due)
    {
        var balance = new Balance(total, paid);
        Assert.Equal(status, balance.Status);
        Assert.Equal(due, balance.Outstanding);
    }

    [Fact]
    public void ExactMultiplePayments()
    {
        var paid = new[] { "0.1", "0.20", "0.03" }.Sum(s => PaymentPolicy.Parse(s, "MAD"));
        Assert.Equal(0.33m, paid);
        var balance = new Balance(1m, paid);
        Assert.Equal(0.67m, balance.Outstanding);
        Assert.False(balance.IsPartial(0.67m));
        Assert.True(balance.IsPartial(0.66m));
        Assert.Equal("Paid", new Balance(1m, paid + 0.67m).Status);
    }

    [Fact]
    public void RejectNegativeOutstanding() => Assert.Throws<InvalidOperationException>(() => new Balance(5m, 5.01m));

    [Fact]
    public void RejectExcessAfterPartial() =>
        Assert.Throws<Overpayment>(() => new Balance(10000m, 9500m).IsPartial(1500m));
}
