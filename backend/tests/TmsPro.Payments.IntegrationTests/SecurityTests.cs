using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Infrastructure.Access;
using Xunit;

namespace TmsPro.Payments.IntegrationTests;

public sealed partial class PaymentTests
{
    private async Task Authorization(int test, Guid invoice)
    {
        var path = PathFor(invoice);
        var key = Key();
        var count = 0;
        decimal paid = 0;
        if (test is 22 or 52)
        {
            var (client, user, role) = await Member("payments.create", "payments.read");
            await Pay(invoice, "1", key, client);
            if (test == 22)
                await Call(admin, $"roles/{role}/permissions", 204, new { permissions = Array.Empty<string>() }, method: HttpMethod.Put);
            else
                await Call(admin, $"users/{user}/disable", 204, method: HttpMethod.Post);
            await Call(client, path, 403, Body("1"), key);
            await Call(client, path, 403);
            count = 1;
            paid = 1;
        }
        else if (test is 26 or 33 or 34)
        {
            var payment = await Pay(invoice, "1", key);
            var user = test == 34 ? platform : test == 33 ? (await Member("invoices.read")).Client : await Login("accountant-a");
            await Call(user, path, 403, Body("1"), key);
            await Call(user, "payments", 403);
            await Call(user, $"payments/{Id(payment)}", 403);
            await Call(user, path, 403);
            await Call(user, $"invoices/{invoice}/payment-summary", 403);
            if (test == 33)
            {
                var detail = await Call(user, $"invoices/{invoice}");
                Assert.DoesNotContain("totalPaid", detail.GetRawText());
                Assert.DoesNotContain("outstandingBalance", detail.GetRawText());
            }
            count = 1;
            paid = 1;
        }
        else if (test == 53)
        {
            await Call(platform, $"admin/tenants/{A}/deactivate", method: HttpMethod.Post);
            try
            {
                await Call(admin, path, 403, Body(), key);
                await Call(admin, path, 403);
            }
            finally { await Call(platform, $"admin/tenants/{A}/activate", method: HttpMethod.Post); }
        }
        else
        {
            var feature = test switch { 28 or 29 or 55 => "PARTIAL_PAYMENTS", 30 => "INVOICING", _ => "PAYMENTS" };
            if (test is 29 or 31 or 32 or 55)
            {
                await Pay(invoice, "8000", key);
                count = 1;
                paid = 8000;
            }
            await Grant(A, feature, false);
            try
            {
                switch (test)
                {
                    case 29:
                        await Call(admin, path, 403, Body("1"), Key());
                        await Pay(invoice, "2000");
                        await Summary(invoice, "10000.00", "0.00", "Paid");
                        count = 2;
                        paid = 10000;
                        break;
                    case 32:
                        var history = await Call(admin, path);
                        var item = Assert.Single(history.GetProperty("items").EnumerateArray());
                        await Call(admin, $"payments/{Id(item)}");
                        await Summary(invoice, "8000.00", "2000.00", "PartiallyPaid");
                        break;
                    case 54:
                        var role = Id(await Call(admin, "roles", 201, new { name = Key() }));
                        await Call(admin, $"roles/{role}/permissions", 403,
                            new { permissions = new[] { "payments.create" } }, method: HttpMethod.Put);
                        Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.role_permissions WHERE "RoleId"=$1""", role));
                        break;
                    case 55:
                        await Call(admin, path, 403, Body("8000"), key);
                        break;
                    default:
                        await Call(admin, path, 403, Body(test == 28 ? "1" : test == 31 ? "2000" : "10000"), Key());
                        if (test == 31) await Call(admin, path, 403, Body("8000"), key);
                        break;
                }
            }
            finally { await Grant(A, feature, true); }
        }
        await Stored(invoice, count, paid);
    }

    private async Task Isolation(int test, Guid invoice)
    {
        await Enable(B);
        var other = await Login("admin-b");
        var foreign = await Invoice(other);
        var localId = Id(await Pay(invoice, "1"));
        var foreignId = Id(await Pay(foreign, "2", user: other));
        switch (test)
        {
            case 35:
                await Call(admin, $"payments/{foreignId}", 404);
                await Call(admin, PathFor(foreign), 404);
                await Call(admin, $"invoices/{foreign}/payment-summary", 404);
                Assert.Empty((await Call(admin, $"payments?invoiceId={foreign}")).GetProperty("items").EnumerateArray());
                break;
            case 36:
                await using (var db = new AccessDb(new DbContextOptionsBuilder<AccessDb>().UseNpgsql(runtime).Options))
                {
                    await using var tx = await db.Database.BeginTransactionAsync();
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.tenant_id',{A.ToString()},true)");
                    Assert.Empty(await db.Payments.ToArrayAsync());
                    Assert.True(await db.Payments.IgnoreQueryFilters().AnyAsync(p => p.Id == localId));
                    Assert.False(await db.Payments.IgnoreQueryFilters().AnyAsync(p => p.Id == foreignId));
                    Assert.False(await db.PaymentReceipts.IgnoreQueryFilters().AnyAsync(p => p.PaymentId == foreignId));
                }
                break;
            case 37:
                await using (var pool = Source("runtime", 1))
                {
                    const string sql = """SELECT count(*) FROM tmspro.payments WHERE "Id"=$1""";
                    Assert.Equal(1L, await Sql(pool, A, sql, localId));
                    Assert.Equal(0L, await Sql(pool, null, "SELECT count(*) FROM tmspro.payments"));
                    Assert.Equal(0L, await Sql(pool, B, sql, localId));
                    Assert.Equal(1L, await Sql(pool, B, sql, foreignId));
                }
                break;
            case 38:
                var key = Key();
                await Task.WhenAll(Pay(invoice, "3", key), Pay(foreign, "4", key, other),
                    Call(admin, $"payments/{foreignId}", 404), Call(other, $"payments/{localId}", 404),
                    Call(admin, $"payments/{localId}"), Call(other, $"payments/{foreignId}"));
                break;
            case 39:
                await Denied("23514", PostSql, foreign, 1m);
                var failure = await Assert.ThrowsAsync<PostgresException>(() => Sql(migration, A, """
                    INSERT INTO tmspro.payments ("TenantId","Id","InvoiceId","Amount","Currency","PaymentDate",
                        "PaymentMethod","CreatedAtUtc","CreatedByUserId")
                    VALUES ($1,gen_random_uuid(),$2,1,'MAD','2026-04-15','Cash',now(),$3)
                    """, A, foreign, actor));
                Assert.Equal("23503", failure.SqlState);
                break;
        }
        await Stored(invoice, test == 38 ? 2 : 1, test == 38 ? 4 : 1);
        await Stored(foreign, test == 38 ? 2 : 1, test == 38 ? 6 : 2, B);
    }

    private const string PostSql = "SELECT tmspro.post_payment(gen_random_uuid(),$1,$2,'MAD','2026-04-15','Cash',null,null)";

    private async Task<PostgresException> Denied(string expected, string sql, params object[] args)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => Sql(runtime, A, sql, args));
        Assert.Equal(expected, failure.SqlState);
        return failure;
    }

    private async Task DatabaseRules(int test, Guid invoice)
    {
        var pid = Id(await Pay(invoice, "8000"));
        switch (test)
        {
            case 40 or 41:
                var sql = test == 40 ? """UPDATE tmspro.payments SET "Amount"=1 WHERE "Id"=$1"""
                                     : """DELETE FROM tmspro.payments WHERE "Id"=$1""";
                await Denied("42501", sql, pid);
                var trigger = await Assert.ThrowsAsync<PostgresException>(() => Sql(migration, A, sql, pid));
                Assert.Equal("23514", trigger.SqlState);
                break;
            case 42:
                Assert.Equal("Payment exceeds balance", (await Denied("23514", PostSql, invoice, 2001m)).MessageText);
                await Denied("42501", "INSERT INTO tmspro.payments DEFAULT VALUES");
                break;
            case 50:
                Assert.Equal(true, await Sql(runtime, A, """
                    SELECT NOT rolsuper AND NOT rolbypassrls AND NOT pg_has_role(current_user,'tmspro_poc_migration','MEMBER')
                    AND NOT has_schema_privilege('tmspro','CREATE') AND
                    (SELECT count(*)=2 AND bool_and(relrowsecurity AND relforcerowsecurity
                        AND relowner='tmspro_poc_migration'::regrole
                        AND NOT has_table_privilege(oid,'UPDATE,DELETE,TRUNCATE,TRIGGER'))
                    FROM pg_class WHERE oid IN ('tmspro.payments'::regclass,'tmspro.payment_idempotency'::regclass))
                    FROM pg_roles WHERE rolname=current_user
                    """));
                await Denied("42501", "ALTER TABLE tmspro.payments DISABLE TRIGGER ALL");
                await Denied("42501", "DELETE FROM tmspro.payment_idempotency");
                await Denied("42501", "TRUNCATE tmspro.payments CASCADE");
                break;
            case 56:
                Assert.Equal("Invalid posting conditions", (await Denied("23514", PostSql, invoice, 1.001m)).MessageText);
                await Denied("23514", PostSql, invoice, 0m);
                await Denied("23514", PostSql.Replace("'Cash'", "'Wire'"), invoice, 1m);
                await Denied("23514", PostSql.Replace("'MAD'", "'EUR'"), invoice, 1m);
                Assert.Equal("Missing payment evidence", (await Denied("23514", PostSql, invoice, 1m)).MessageText);
                break;
            case 57:
                await Denied("23514", """UPDATE tmspro.invoices SET "TotalIncludingTax"=0 WHERE "Id"=$1""", invoice);
                await Denied("23514", """DELETE FROM tmspro.invoice_lines WHERE "InvoiceId"=$1""", invoice);
                break;
        }
        await Stored(invoice, 1, 8000);
    }
}
