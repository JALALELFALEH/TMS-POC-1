using Xunit;

namespace TmsPro.Payments.IntegrationTests;

public sealed partial class PaymentTests
{
    private async Task Contracts(int test, Guid invoice)
    {
        var path = PathFor(invoice);
        switch (test)
        {
            case 43:
                var before = await Call(admin, $"invoices/{invoice}");
                await Pay(invoice);
                var after = await Call(admin, $"invoices/{invoice}");
                Assert.Equal(before.GetRawText(), after.GetRawText());
                Assert.Equal("Validated", after.GetProperty("invoice").GetProperty("status").GetString());
                await Stored(invoice, 1, 10000);
                break;
            case 44:
                var first = await Pay(invoice, "1");
                var last = await Call(admin, path, 201, Body("5", date: "2026-04-16", method: "Cash"), Key());
                var page = await Call(admin, $"payments?invoiceId={invoice}&pageSize=1");
                Assert.True(page.GetProperty("hasMore").GetBoolean());
                Assert.Equal(Id(last), Id(page.GetProperty("items")[0]));
                var next = await Call(admin, $"{path}?pageSize=1&page=2");
                Assert.False(next.GetProperty("hasMore").GetBoolean());
                Assert.Equal(Id(first), Id(next.GetProperty("items")[0]));
                var filtered = await Call(admin, $"{path}?fromDate=2026-04-16&throughDate=2026-04-16&paymentMethod=Cash");
                Assert.Equal(Id(last), Id(Assert.Single(filtered.GetProperty("items").EnumerateArray())));
                await Call(admin, "payments?pageSize=101", 400);
                await Call(admin, "payments?page=0", 400);
                await Stored(invoice, 2, 6);
                break;
            case 45:
                await Pay(invoice, "345.67");
                await Pay(invoice, "0.01");
                await Summary(invoice, "345.68", "9654.32", "PartiallyPaid");
                await Stored(invoice, 2, 345.68m);
                break;
            case 49:
                await Call(admin, path, 400, Body(), Key(), csrf: false);
                await Call(admin, path, 400, Body());
                await Call(admin, path, 400, Body(), "short");
                await Call(admin, path, 400, Body(), new string('a', 129));
                await Stored(invoice, 0, 0);
                break;
            case 51:
                foreach (var date in new[] { "1999-12-31", "2026-04-14", "2100-01-01", "2026-02-29" })
                    await Call(admin, path, 400, Body(date: date), Key());
                await Stored(invoice, 0, 0);
                foreach (var date in new[] { "2000-01-01", "2099-12-31" })
                {
                    var boundary = await Invoice(admin, date: date);
                    await Call(admin, PathFor(boundary), 201, Body(date: date), Key());
                    await Stored(boundary, 1, 10000);
                }
                break;
            case 58:
                await Call(admin, path, 400, Body(method: "Wire"), Key());
                await Call(admin, path, 400, Body(notes: new string('a', 501)), Key());
                await Call(admin, path, 400, Body(reference: new string('a', 101)), Key());
                await Call(admin, path, 400, new { amount = 1m, currency = "MAD", paymentDate = "2026-04-15", paymentMethod = "Cash" }, Key());
                await Call(admin, path, 400, new { amount = "1", currency = "MAD", paymentDate = "2026-04-15",
                    paymentMethod = "Cash", outstandingBalance = "1" }, Key());
                await Stored(invoice, 0, 0);
                foreach (var method in new[] { "Cheque", "Card", "Other" })
                    await Call(admin, path, 201, Body("1", method: method, reference: "manual", notes: "test"), Key());
                await Stored(invoice, 3, 3);
                break;
            default: throw new ArgumentOutOfRangeException(nameof(test));
        }
    }

    private async Task Recovery(int test)
    {
        if (test == 46)
        {
            var invoice = Guid.Parse(Env("PY_RESTART_INVOICE"));
            var payment = Guid.Parse(Env("PY_RESTART_PAYMENT"));
            Assert.Equal(payment, Id(await Call(admin, $"payments/{payment}")));
            Assert.Equal(payment, Id(await Pay(invoice, "10", Env("PY_RESTART_KEY"))));
            await Stored(invoice, 1, 10);
            await Summary(invoice, "10.00", "9990.00", "PartiallyPaid");
            return;
        }
        // Separate interrupted requests keep PY47 and PY48 independent of test order.
        var interrupted = Guid.Parse(Env($"PY{test}_INVOICE"));
        var key = Env($"PY{test}_KEY");
        Assert.Equal("500", Env($"PY{test}_STATUS"));
        await Stored(interrupted, 0, 0);
        Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.payment_idempotency WHERE "Key"=$1""", key));
        if (test == 48)
        {
            var recovered = await Pay(interrupted, "10", key);
            Assert.Equal(Id(recovered), Id(await Pay(interrupted, "10", key)));
            await Stored(interrupted, 1, 10);
        }
    }
}
