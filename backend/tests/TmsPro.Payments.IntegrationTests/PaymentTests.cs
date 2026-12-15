using Xunit;

namespace TmsPro.Payments.IntegrationTests;

public sealed partial class PaymentTests
{
    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)]
    [InlineData(6)] [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)]
    [InlineData(11)] [InlineData(12)] [InlineData(13)] [InlineData(14)] [InlineData(15)]
    [InlineData(16)] [InlineData(17)] [InlineData(18)] [InlineData(19)] [InlineData(20)]
    [InlineData(21)] [InlineData(22)] [InlineData(23)] [InlineData(24)] [InlineData(25)]
    [InlineData(26)] [InlineData(27)] [InlineData(28)] [InlineData(29)] [InlineData(30)]
    [InlineData(31)] [InlineData(32)] [InlineData(33)] [InlineData(34)] [InlineData(35)]
    [InlineData(36)] [InlineData(37)] [InlineData(38)] [InlineData(39)] [InlineData(40)]
    [InlineData(41)] [InlineData(42)] [InlineData(43)] [InlineData(44)] [InlineData(45)]
    [InlineData(46)] [InlineData(47)] [InlineData(48)] [InlineData(49)] [InlineData(50)]
    [InlineData(51)] [InlineData(52)] [InlineData(53)] [InlineData(54)] [InlineData(55)]
    [InlineData(56)] [InlineData(57)] [InlineData(58)]
    public async Task PY(int id)
    {
        platform = await Login("platform");
        await Enable(A);
        admin = await Login("admin-a");
        actor = Id(await Call(admin, "auth/me"));
        if (id is 46 or 47 or 48)
        {
            await Recovery(id);
            return;
        }
        var invoice = id == 11 ? Guid.NewGuid() : await Invoice(admin, id == 10, id == 14 ? "0" : "10000");
        switch (id)
        {
            case <= 14: await Financial(id, invoice); break;
            case 15 or 16 or 17 or 20: await Concurrent(id, invoice); break;
            case 18 or 19 or 21: await Replay(id, invoice); break;
            case 23 or 24 or 25: await Failure(id, invoice); break;
            case 22 or >= 26 and <= 34 or 52 or 53 or 54 or 55: await Authorization(id, invoice); break;
            case >= 35 and <= 39: await Isolation(id, invoice); break;
            case 40 or 41 or 42 or 50 or 56 or 57: await DatabaseRules(id, invoice); break;
            default: await Contracts(id, invoice); break;
        }
    }

    private async Task Financial(int test, Guid invoice)
    {
        if (test == 1)
        {
            await Summary(invoice, "0.00", "10000.00", "Unpaid");
            var payment = await Pay(invoice);
            Assert.Equal("10000.00", payment.GetProperty("amount").GetString());
            Assert.Equal(actor, payment.GetProperty("createdByUserId").GetGuid());
            Assert.Equal(1L, await Sql(migration, A, """
                SELECT count(*) FROM tmspro.audit_log WHERE "TargetId"=$1 AND "TenantId"=$2 AND "ActorId"=$3
                AND "Action"='payment.create' AND "Outcome"='success' AND length("CorrelationId")>0
                AND "OccurredAt" IS NOT NULL AND "NewValue"->>'paymentId'=$4 AND "NewValue"->>'amount'='10000.00'
                """, Id(payment), A, actor, Id(payment).ToString()));
            await Stored(invoice, 1, 10000);
            await Summary(invoice, "10000.00", "0.00", "Paid");
            return;
        }
        if (test is 2 or 3 or 4)
        {
            await Pay(invoice, "0.10");
            if (test >= 3) await Pay(invoice, "0.20");
            if (test == 4) await Pay(invoice, "9999.70");
            await Stored(invoice, test - 1, test == 2 ? .10m : test == 3 ? .30m : 10000m);
            await Summary(invoice, test == 2 ? "0.10" : test == 3 ? "0.30" : "10000.00",
                test == 2 ? "9999.90" : test == 3 ? "9999.70" : "0.00", test == 4 ? "Paid" : "PartiallyPaid");
            return;
        }
        if (test == 5) await Pay(invoice, "8000");
        if (test == 13) await Pay(invoice);
        if (test == 14) await Summary(invoice, "0.00", "0.00", "Paid", "0.00");
        if (test == 10) await Call(admin, $"invoices/{invoice}/payment-summary", 409);
        if (test == 12)
        {
            await Enable(B);
            await Call(await Login("admin-b"), PathFor(invoice), 404, Body(), Key());
            await Stored(invoice, 0, 0, B);
        }
        else
        {
            var amount = test switch { 5 => "2000.01", 6 => "0", 7 => "-1", 8 => "0.001", _ => "1" };
            var status = test switch { >= 6 and <= 9 => 400, 11 => 404, _ => 409 };
            await Call(admin, PathFor(invoice), status, Body(amount, test == 9 ? "EUR" : "MAD"), Key());
        }
        await Stored(invoice, test is 5 or 13 ? 1 : 0, test == 5 ? 8000 : test == 13 ? 10000 : 0);
    }

    private async Task<(HttpClient Client, Guid User, Guid Role)> Member(params string[] permissions)
    {
        var alias = "py-" + Key();
        var password = Key() + "Z9!";
        var user = Id(await Call(admin, "users", 201, new { email = $"{alias}@example.test", displayName = alias, password }));
        var role = Id(await Call(admin, "roles", 201, new { name = alias }));
        await Call(admin, $"roles/{role}/permissions", 204, new { permissions }, method: HttpMethod.Put);
        await Call(admin, $"users/{user}/roles", 204, new { roleIds = new[] { role } }, method: HttpMethod.Put);
        return (await Login(alias, password), user, role);
    }

    private async Task Concurrent(int test, Guid invoice)
    {
        var peer = test == 20 ? await Login("admin-a") : (await Member("payments.create")).Client;
        var other = test == 17 ? await Invoice(admin) : invoice;
        if (test is 15 or 16) await Pay(invoice, "8000");
        var amount = test switch { 15 => "1500", 16 => "1000", 20 => "10", _ => "10000" };
        var key = Key();
        var responses = await Task.WhenAll(Send(admin, PathFor(invoice), Body(amount), key),
            Send(peer, PathFor(other), Body(amount), test == 20 ? key : Key()));
        using var left = responses[0];
        using var right = responses[1];
        Assert.Equal(new[] { 201, test == 15 ? 409 : 201 }, responses.Select(r => (int)r.StatusCode).Order());
        if (test == 20) Assert.Equal(await left.Content.ReadAsStringAsync(), await right.Content.ReadAsStringAsync());
        await Stored(invoice, test == 15 ? 2 : test == 16 ? 3 : 1, test == 15 ? 9500 : test == 20 ? 10 : 10000);
        if (test == 17) await Stored(other, 1, 10000);
    }

    private async Task Replay(int test, Guid invoice)
    {
        var key = Key();
        if (test == 21)
        {
            using (await Send(admin, PathFor(invoice), Body("12.30"), key, discard: true)) { }
            await Stored(invoice, 1, 12.30m);
            var recovered = await Pay(invoice, "12.30", key);
            Assert.Equal(Id(recovered), await Sql(runtime, A, """SELECT "PaymentId" FROM tmspro.payment_idempotency WHERE "Key"=$1""", key));
        }
        else
        {
            var original = await Pay(invoice, "12.30", key);
            if (test == 18)
                Assert.Equal(original.GetRawText(), (await Pay(invoice, "012.3", key)).GetRawText());
            else
            {
                await Call(admin, PathFor(invoice), 409, Body("12.31"), key);
                var second = await Invoice(admin);
                await Call(admin, PathFor(second), 409, Body("12.30"), key);
                await Stored(second, 0, 0);
            }
        }
        await Stored(invoice, 1, 12.30m);
    }

    private async Task Failure(int test, Guid invoice)
    {
        var table = test switch { 23 => "audit_log", 24 => "payment_idempotency", _ => "payments" };
        var key = Key();
        var trigger = test == 25 ? "AFTER" : "BEFORE";
        await Sql(migration, null, $"""
            CREATE FUNCTION tmspro.py_fault() RETURNS trigger LANGUAGE plpgsql AS $$
            BEGIN RAISE EXCEPTION 'isolated test fault'; END $$;
            CREATE TRIGGER py_fault {trigger} INSERT ON tmspro.{table} FOR EACH ROW EXECUTE FUNCTION tmspro.py_fault()
            """);
        try
        {
            await Call(admin, PathFor(invoice), 500, Body(), key);
            await Stored(invoice, 0, 0);
            Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.payment_idempotency WHERE "Key"=$1""", key));
        }
        finally { await Sql(migration, null, $"DROP TRIGGER py_fault ON tmspro.{table}; DROP FUNCTION tmspro.py_fault()"); }
        await Pay(invoice, key: key);
        await Stored(invoice, 1, 10000);
    }
}
