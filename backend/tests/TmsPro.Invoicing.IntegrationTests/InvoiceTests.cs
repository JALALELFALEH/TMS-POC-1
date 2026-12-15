using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Infrastructure.Access;
using Xunit;

namespace TmsPro.Invoicing.IntegrationTests;

public sealed class InvoiceTests : IAsyncDisposable
{
    private const string Database = "tmspro_poc01_p4b_test";
    private const string Invoices = "/api/v1/invoices";
    private const string Date = "2026-04-15";
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private readonly NpgsqlDataSource migration = Source("migration");
    private readonly NpgsqlDataSource runtime = Source("runtime");
    private readonly List<Browser> browsers = [];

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
    [InlineData(51)] [InlineData(52)] [InlineData(53)] [InlineData(54)]
    [InlineData(55)] [InlineData(56)] [InlineData(57)] [InlineData(58)] [InlineData(59)]
    public async Task IV(int id)
    {
        switch (id)
        {
            case <= 13:
                await DraftAndAmounts(id);
                break;
            case <= 24:
                await Lifecycle(id);
                break;
            case <= 34:
                await ReceiptAndRollback(id);
                break;
            case <= 46:
                await Security(id);
                break;
            default:
                await Operations(id);
                break;
        }
    }

    private async Task DraftAndAmounts(int test)
    {
        var admin = await Admin();
        var customer = await Customer(admin);
        var body = Draft(customer);
        switch (test)
        {
            case 1:
            case 2:
            case 13:
            {
                var created = await Create(admin, body);
                var id = Id(created);
                var detail = await Detail(admin, id);
                Assert.Equal(customer, detail.GetProperty("invoice").GetProperty("customerId").GetGuid());
                Assert.Equal("Draft", Text(created, "status"));
                Assert.Equal(JsonValueKind.Null, created.GetProperty("invoiceNumber").ValueKind);
                Assert.Equal(JsonValueKind.Null, detail.GetProperty("customerBillingSnapshot").ValueKind);
                Assert.Equal(1L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.invoice_lines WHERE "InvoiceId"=$1""", id));
                Assert.Equal(1L, await Audit(id, "invoice.create"));
                break;
            }
            case 3:
                await RejectedCreate(admin, Draft(Guid.NewGuid()), 404);
                await RejectedCreate(admin, new { currency = "MAD", invoiceDate = Date, lines = new[] { Line() } }, 400);
                break;
            case 4:
                await SetCustomer(admin, customer, false);
                await RejectedCreate(admin, body, 409);
                break;
            case 5:
                var foreign = await Customer(await Admin(B));
                await RejectedCreate(admin, Draft(foreign), 404);
                Assert.Equal(0L, await Sql(runtime, B, """SELECT count(*) FROM tmspro.invoices WHERE "CustomerId"=$1""", foreign));
                break;
            case 6:
                foreach (var line in new[] { Line("-1"), Line("0"), Line(price: "-1"), Line(tax: "-1"), Line(tax: "100.01") })
                    await RejectedCreate(admin, Draft(customer, [line]), 400);
                break;
            case 7:
                foreach (var line in new[] { Line("1.0000"), Line(price: "1.00000"), Line(tax: "20.000"), Line("1000000"), Line(price: "1000000") })
                    await RejectedCreate(admin, Draft(customer, [line]), 400);
                await RejectedCreate(admin, Draft(customer, Enumerable.Repeat(Line(), 101).ToArray()), 400);
                await RejectedCreate(admin, Draft(customer, currency: "EUR"), 400);
                break;
            case 8:
                var totals = await Create(admin, Draft(customer, [Line("2.375", "125.4567", "20"), Line("1", "10.0050", "20"),
                    Line("1", "0.0500", "10"), Line("1", "0.0500", "10"), Line("1", "0.0500", "10")]));
                Assert.Equal("308.12", Text(totals, "totalExcludingTax"));
                Assert.Equal("61.62", Text(totals, "totalTax"));
                Assert.Equal("369.74", Text(totals, "totalIncludingTax"));
                Assert.Equal(369.74m, await Sql(runtime, A, """SELECT sum("LineTotalIncludingTax") FROM tmspro.invoice_lines WHERE "InvoiceId"=$1""", Id(totals)));
                break;
            case 9:
                await RejectedCreate(admin, new { customerId = customer, currency = "MAD", invoiceDate = Date,
                    lines = new[] { Line() }, totalIncludingTax = "0.01" }, 400);
                await RejectedCreate(admin, new { customerId = customer, currency = "MAD", invoiceDate = Date,
                    lines = new[] { new { description = "Fictional service", quantity = "1", unitPriceExcludingTax = "10",
                        taxRate = "20", lineTaxAmount = "0.01" } } }, 400);
                break;
            case 10:
            case 11:
                var createdDraft = await Create(admin, body);
                var draftId = Id(createdDraft);
                var change = new { concurrencyVersion = Version(createdDraft), lines = new[] { Line("3", "1250") } };
                var update = await admin.Expect($"{Invoices}/{draftId}", HttpMethod.Patch, change, 200);
                Assert.Equal("4500.00", Text(update.GetProperty("invoice"), "totalIncludingTax"));
                if (test == 11) Equal(409, await admin.Send($"{Invoices}/{draftId}", HttpMethod.Patch, change));
                Assert.Equal(2L, await Sql(runtime, A, """SELECT "ConcurrencyVersion" FROM tmspro.invoices WHERE "Id"=$1""", draftId));
                Assert.Equal(4500m, await Sql(runtime, A, """SELECT "TotalIncludingTax" FROM tmspro.invoices WHERE "Id"=$1""", draftId));
                Assert.Equal(1L, await Audit(draftId, "invoice.update"));
                break;
            case 12:
                var draft = await Create(admin, body);
                var finalized = await Validate(admin, draft);
                Assert.Equal("Validated", Text(finalized, "status"));
                Assert.Matches(@"^FAC-2026-[0-9]{6}$", Text(finalized, "invoiceNumber"));
                Assert.Equal(Text(draft, "totalIncludingTax"), Text(finalized, "totalIncludingTax"));
                Assert.Equal(2, Version(finalized));
                Assert.NotNull(finalized.GetProperty("validatedAtUtc").GetString());
                Assert.Equal(finalized.GetProperty("createdByUserId").GetGuid(), finalized.GetProperty("validatedByUserId").GetGuid());
                Assert.Equal(1L, await Audit(Id(draft), "invoice.validate"));
                Assert.Equal(Text(finalized, "invoiceNumber"), await Sql(migration, null, """
                    SELECT "NewValue"->>'invoiceNumber' FROM tmspro.audit_log
                    WHERE "Action"='invoice.validate' AND "TargetId"=$1 AND "TenantId"=$2 AND "Outcome"='success'
                      AND "ActorId" IS NOT NULL AND length("CorrelationId")>0
                    """, Id(draft), A));
                break;
        }
    }

    private async Task Lifecycle(int test)
    {
        var admin = await Admin();
        var customer = await Customer(admin);
        var draft = await Create(admin, Draft(customer, date: test == 14 ? "2050-02-01" : Date));
        var id = Id(draft);
        switch (test)
        {
            case 14:
                var other = await Admin(B);
                var otherDraft = await Create(other, Draft(await Customer(other), date: "2050-02-01"));
                var firstBefore = await Counter(A, 2050);
                var secondBefore = await Counter(B, 2050);
                var pair = await Task.WhenAll(Validate(admin, draft), Validate(other, otherDraft));
                Assert.Equal(Text(pair[0], "invoiceNumber"), Text(pair[1], "invoiceNumber"));
                Assert.Equal(firstBefore + 1, await Counter(A, 2050));
                Assert.Equal(secondBefore + 1, await Counter(B, 2050));
                break;
            case 15:
                var secondDraft = await Create(admin, Draft(customer));
                var results = await Task.WhenAll(Validate(admin, draft), Validate(admin, secondDraft));
                Assert.NotEqual(Text(results[0], "invoiceNumber"), Text(results[1], "invoiceNumber"));
                Assert.Equal(1L, await Audit(id, "invoice.validate"));
                Assert.Equal(1L, await Audit(Id(secondDraft), "invoice.validate"));
                break;
            case 16:
                var before = await Counter(A, 2026);
                await using (var requests = await Responses(ValidateRequest(admin, draft), ValidateRequest(admin, draft)))
                    Assert.Equal(new[] { 200, 409 }, requests.Statuses());
                Assert.Equal(before + 1, await Counter(A, 2026));
                Assert.Equal(1L, await Audit(id, "invoice.validate"));
                break;
            case 17:
                var change = admin.Send($"{Invoices}/{id}", HttpMethod.Patch,
                    new { concurrencyVersion = Version(draft), lines = new[] { Line("3", "1250") } });
                await using (var requests = await Responses(ValidateRequest(admin, draft), change))
                {
                    Assert.Equal(new[] { 200, 409 }, requests.Statuses());
                    var header = (await Detail(admin, id)).GetProperty("invoice");
                    Assert.Equal(2, Version(header));
                    Assert.Equal(requests.First.IsSuccessStatusCode ? "Validated" : "Draft", Text(header, "status"));
                    Assert.Equal(requests.First.IsSuccessStatusCode ? "12.00" : "4500.00", Text(header, "totalIncludingTax"));
                }
                break;
            case 18:
                var final = await Validate(admin, draft);
                Equal(409, await admin.Send($"{Invoices}/{id}", HttpMethod.Patch,
                    new { concurrencyVersion = Version(final), lines = new[] { Line("2") } }));
                Equal(405, await admin.Send($"{Invoices}/{id}", HttpMethod.Delete));
                Assert.Equal(Version(final), Version((await Detail(admin, id)).GetProperty("invoice")));
                break;
            case 19:
                await Validate(admin, draft);
                await DeniedSql("23514", """UPDATE tmspro.invoice_lines SET "Description"='Changed' WHERE "InvoiceId"=$1""", id);
                await DeniedSql("23514", """DELETE FROM tmspro.invoice_lines WHERE "InvoiceId"=$1""", id);
                await DeniedSql("23514", """
                    INSERT INTO tmspro.invoice_lines ("TenantId","Id","InvoiceId","Position","Description","Quantity",
                      "UnitPriceExcludingTax","TaxRate","LineTotalExcludingTax","LineTaxAmount","LineTotalIncludingTax")
                    VALUES ($1,$2,$3,2,'Extra',1,10,20,10,2,12)
                    """, A, Guid.NewGuid(), id);
                Assert.Equal("Fictional service", Text(Assert.Single((await Detail(admin, id)).GetProperty("lines").EnumerateArray()), "description"));
                break;
            case 20:
                await Validate(admin, draft);
                await DeniedSql("23514", """UPDATE tmspro.invoices SET "Status"='Draft' WHERE "Id"=$1""", id);
                await DeniedSql("23514", """UPDATE tmspro.invoices SET "TotalTax"=0 WHERE "Id"=$1""", id);
                await DeniedSql("42501", """DELETE FROM tmspro.invoices WHERE "Id"=$1""", id);
                Assert.Equal("Validated", await Sql(runtime, A, """SELECT "Status" FROM tmspro.invoices WHERE "Id"=$1""", id));
                break;
            case 21:
            case 22:
                await Validate(admin, draft);
                var previous = (await Detail(admin, id)).GetProperty("customerBillingSnapshot");
                Assert.Equal("Fictional customer", Text(previous, "companyName"));
                Assert.Equal("Fictional billing address", Text(previous, "billingAddress"));
                Assert.Equal("Fictional-tax-ID", Text(previous, "taxIdentifier"));
                var current = await admin.Expect($"/api/v1/clients/{customer}", HttpMethod.Get, null, 200);
                Assert.Equal(Text(current, "reference"), Text(previous, "reference"));
                await DeniedSql("23514", """UPDATE tmspro.invoices SET "CustomerBillingSnapshot"='{}' WHERE "Id"=$1""", id);
                if (test == 22)
                {
                    await admin.Expect($"/api/v1/clients/{customer}", HttpMethod.Patch,
                        new { concurrencyVersion = Version(current), companyName = "Changed name", billingAddress = "Changed address" }, 200);
                    await SetCustomer(admin, customer, false);
                    Assert.True(JsonElement.DeepEquals(previous, (await Detail(admin, id)).GetProperty("customerBillingSnapshot")));
                }
                break;
            case 23:
                var initial = await Counter(A, 2026);
                await SetCustomer(admin, customer, false);
                Equal(409, await ValidateRequest(admin, draft));
                await Unchanged(id, initial);
                break;
            case 24:
                var original = await Counter(A, 2026);
                var deactivation = SetCustomer(admin, customer, false);
                using (var validation = await ValidateRequest(admin, draft))
                {
                    await deactivation;
                    if (validation.StatusCode == HttpStatusCode.OK)
                    {
                        Assert.Equal(original + 1, await Counter(A, 2026));
                        Assert.Equal("Fictional customer", Text((await Detail(admin, id)).GetProperty("customerBillingSnapshot"), "companyName"));
                    }
                    else
                    {
                        Equal(409, validation);
                        await Unchanged(id, original);
                    }
                }
                break;
        }
    }

    private async Task ReceiptAndRollback(int test)
    {
        var admin = await Admin();
        var customer = await Customer(admin);
        var key = Key();
        switch (test)
        {
            case 25:
            case 26:
            case 30:
            {
                var body = Draft(customer);
                if (test == 30)
                {
                    // Drop the first response at the transport boundary; look up the committed ID before retry.
                    await admin.DiscardResponse(Invoices, body, key);
                    var committed = await Sql(runtime, A, """SELECT "InvoiceId" FROM tmspro.invoice_idempotency WHERE "Key"=$1""", key);
                    var replay = await Create(admin, body, key);
                    Assert.Equal(Id(replay), committed);
                    Assert.Equal(1L, await Audit(Id(replay), "invoice.create"));
                    break;
                }
                var first = await Create(admin, body, key);
                if (test == 25)
                {
                    var replay = await Create(admin, Draft(customer, [Line("1.000", "10.0000", "20.00")]), key);
                    Assert.True(JsonElement.DeepEquals(first, replay));
                }
                else
                {
                    Equal(409, await admin.Send(Invoices, HttpMethod.Post, Draft(customer, [Line("2")]), key));
                }
                Assert.Equal(1L, await InvoiceCount(customer, A));
                Assert.Equal(1L, await Audit(Id(first), "invoice.create"));
                break;
            }
            case 27:
                var creates = await Task.WhenAll(Create(admin, Draft(customer), key), Create(admin, Draft(customer), key));
                Assert.True(JsonElement.DeepEquals(creates[0], creates[1]));
                Assert.Equal(1L, await InvoiceCount(customer, A));
                Assert.Equal(1L, await Audit(Id(creates[0]), "invoice.create"));
                break;
            case 28:
            case 29:
            case 31:
            {
                var draft = await Create(admin, Draft(customer));
                var before = await Counter(A, 2026);
                JsonElement[] results;
                if (test == 28) results = await Task.WhenAll(Validate(admin, draft, key), Validate(admin, draft, key));
                else
                {
                    var final = await Validate(admin, draft, key);
                    if (test == 31)
                    {
                        await Grant(A, false);
                        try { Equal(403, await ValidateRequest(admin, draft, key)); }
                        finally { await Grant(A, true); }
                        var accountant = await Login("accountant-a", "ACCOUNTANT_A");
                        Equal(403, await ValidateRequest(accountant, draft, key));
                    }
                    results = [final, await Validate(admin, draft, key)];
                }
                Assert.True(JsonElement.DeepEquals(results[0], results[1]));
                Assert.Equal(before + 1, await Counter(A, 2026));
                Assert.Equal(1L, await Audit(Id(draft), "invoice.validate"));
                break;
            }
            default:
            {
                var draft = await Create(admin, Draft(customer));
                var id = Id(draft);
                var before = await Counter(A, 2026);
                var (table, expression) = test switch
                {
                    32 => ("invoices", $""" "Id" <> '{id:D}' OR "Status" <> 'Validated' """),
                    33 => ("audit_log", $""" "TargetId" IS DISTINCT FROM '{id:D}' OR "Action" <> 'invoice.validate' """),
                    _ => ("invoice_idempotency", $""" "InvoiceId" <> '{id:D}' OR "Operation" <> 'invoices.validate' """),
                };
                await Sql(migration, null, $"ALTER TABLE tmspro.{table} ADD CONSTRAINT iv_fixture_reject CHECK ({expression}) NOT VALID");
                try
                {
                    Equal(500, await ValidateRequest(admin, draft, key));
                    await Unchanged(id, before);
                    Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.invoice_idempotency WHERE "Key"=$1""", key));
                }
                finally { await Sql(migration, null, $"ALTER TABLE tmspro.{table} DROP CONSTRAINT iv_fixture_reject"); }
                Assert.Equal("Validated", Text(await Validate(admin, draft, key), "status"));
                Assert.Equal(before + 1, await Counter(A, 2026));
                break;
            }
        }
    }

    private async Task Security(int test)
    {
        var admin = await Admin();
        var customer = await Customer(admin);
        var draft = await Create(admin, Draft(customer));
        var id = Id(draft);
        switch (test)
        {
            case 35:
                Equal(403, await (await Login("accountant-a", "ACCOUNTANT_A")).Send(Invoices, HttpMethod.Post, Draft(customer), Key()));
                Assert.Equal(1L, await InvoiceCount(customer, A));
                break;
            case 36:
            case 37:
            case 38:
            case 39:
                if (test is 38 or 39) await Validate(admin, draft);
                await Grant(A, false);
                try
                {
                    if (test == 38)
                    {
                        Assert.Equal("Validated", Text((await Detail(admin, id)).GetProperty("invoice"), "status"));
                        Assert.Contains((await admin.Expect(Invoices, HttpMethod.Get, null, 200)).GetProperty("items").EnumerateArray(),
                            row => Text(row, "status") == "Validated");
                    }
                    else if (test == 39)
                    {
                        Equal(403, await (await Login("accountant-a", "ACCOUNTANT_A")).Send($"{Invoices}/{id}"));
                    }
                    else
                    {
                        var session = test == 36 ? await Login("admin-a", "ADMIN_A") : admin;
                        var before = await Counter(A, 2026);
                        Equal(403, await session.Send(Invoices, HttpMethod.Post, Draft(customer), Key()));
                        Equal(403, await session.Send($"{Invoices}/{id}", HttpMethod.Patch,
                            new { concurrencyVersion = 1, lines = new[] { Line("2") } }));
                        Equal(403, await ValidateRequest(session, draft));
                        await Unchanged(id, before);
                    }
                }
                finally { await Grant(A, true); }
                break;
            case 40:
            case 41:
            case 42:
            case 43:
            case 44:
            case 45:
            {
                var other = await Admin(B);
                var foreign = Id(await Create(other, Draft(await Customer(other))));
                if (test == 40) Equal(404, await admin.Send($"{Invoices}/{foreign}"));
                if (test == 41)
                {
                    Equal(404, await admin.Send($"{Invoices}/{foreign}", HttpMethod.Patch,
                        new { concurrencyVersion = 1, lines = new[] { Line("2") } }));
                    Assert.Equal(1, Version((await Detail(other, foreign)).GetProperty("invoice")));
                }
                if (test == 42)
                    await DeniedSql("23503", """
                        INSERT INTO tmspro.invoice_lines ("TenantId","Id","InvoiceId","Position","Description","Quantity",
                            "UnitPriceExcludingTax","TaxRate","LineTotalExcludingTax","LineTaxAmount","LineTotalIncludingTax")
                        VALUES ($1,$2,$3,1,'Foreign',1,10,20,10,2,12)
                        """, A, Guid.NewGuid(), foreign);
                if (test == 43)
                {
                    await using var db = new AccessDb(new DbContextOptionsBuilder<AccessDb>().UseNpgsql(runtime).Options);
                    await using var transaction = await db.Database.BeginTransactionAsync();
                    await db.Database.ExecuteSqlInterpolatedAsync($"SELECT set_config('app.tenant_id',{A.ToString("D")},true)");
                    Assert.Empty(await db.Invoices.ToArrayAsync());
                    Assert.Contains(await db.Invoices.IgnoreQueryFilters().Select(row => row.Id).ToArrayAsync(), value => value == id);
                    Assert.False(await db.Invoices.IgnoreQueryFilters().AnyAsync(row => row.Id == foreign));
                    Assert.False(await db.InvoiceLines.IgnoreQueryFilters().AnyAsync(row => row.InvoiceId == foreign));
                }
                if (test == 44)
                    await Task.WhenAll(Enumerable.Range(0, 16).SelectMany(_ => new[]
                    {
                        CheckCrossRead(admin, id, foreign), CheckCrossRead(other, foreign, id),
                    }));
                if (test == 45)
                {
                    await using var pool = Source("runtime", 1);
                    Assert.Equal(1L, await Sql(pool, A, """SELECT count(*) FROM tmspro.invoices WHERE "Id"=$1""", id));
                    Assert.Equal(0L, await Sql(pool, null, "SELECT count(*) FROM tmspro.invoices"));
                    Assert.Equal(0L, await Sql(pool, B, """SELECT count(*) FROM tmspro.invoices WHERE "Id"=$1""", id));
                    Assert.Equal(1L, await Sql(pool, B, """SELECT count(*) FROM tmspro.invoices WHERE "Id"=$1""", foreign));
                }
                break;
            }
            case 46:
                var platform = await Login("platform", "PLATFORM");
                Equal(403, await platform.Send(Invoices));
                Equal(403, await platform.Send($"{Invoices}/{id}"));
                Equal(403, await ValidateRequest(platform, draft));
                Assert.Equal(0L, await Audit(id, "invoice.validate"));
                break;
        }
    }

    private async Task Operations(int test)
    {
        if (test == 50)
        {
            Assert.Equal(true, await Sql(runtime, null, """
                SELECT NOT rolsuper AND NOT rolbypassrls AND NOT pg_has_role(current_user,'tmspro_poc_migration','MEMBER')
                 AND (SELECT count(*) = 4 AND bool_and(relrowsecurity AND relforcerowsecurity AND relowner <> current_user::regrole)
                       FROM pg_class WHERE relnamespace='tmspro'::regnamespace AND relname IN
                       ('invoices','invoice_lines','invoice_number_counters','invoice_idempotency'))
                FROM pg_roles WHERE rolname=current_user
                """));
            await DeniedSql("42501", "ALTER TABLE tmspro.invoices DISABLE ROW LEVEL SECURITY");
            await DeniedSql("42501", "ALTER TABLE tmspro.invoice_lines DISABLE TRIGGER ALL");
            await DeniedSql("42501", "TRUNCATE tmspro.invoice_lines");
            await DeniedSql("42501", "DELETE FROM tmspro.invoice_idempotency");
            await DeniedSql("42501", "UPDATE tmspro.audit_log SET \"Outcome\"='changed'");
            return;
        }
        if (test == 48)
        {
            var id = Guid.Parse(Env("POC_IV_RESTART_ID"));
            var restarted = New();
            restarted.AuthenticationCookie = Env("POC_IV_RESTART_COOKIE");
            var persisted = (await Detail(restarted, id)).GetProperty("invoice");
            Assert.Equal("Validated", Text(persisted, "status"));
            Assert.Equal(Env("POC_IV_RESTART_NUMBER"), Text(persisted, "invoiceNumber"));
            Assert.Equal(int.Parse(Env("POC_IV_RESTART_COUNTER")), await Counter(A, 2088));
            Assert.Equal(1L, await Audit(id, "invoice.validate"));
            return;
        }
        var admin = await Admin();
        if (test == 49)
        {
            Assert.Equal("500", Env("POC_IV_OUTAGE_HTTP"));
            var id = Guid.Parse(Env("POC_IV_OUTAGE_ID"));
            var before = int.Parse(Env("POC_IV_OUTAGE_COUNTER"));
            await Unchanged(id, before, 2089);
            var key = Env("POC_IV_OUTAGE_KEY");
            Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.invoice_idempotency WHERE "Key"=$1""", key));
            var draft = (await Detail(admin, id)).GetProperty("invoice");
            var recovered = await Validate(admin, draft, key);
            Assert.True(JsonElement.DeepEquals(recovered, await Validate(admin, draft, key)));
            Assert.Equal(before + 1, await Counter(A, 2089));
            Assert.Equal(1L, await Audit(id, "invoice.validate"));
            return;
        }
        var customer = await Customer(admin);
        switch (test)
        {
            case 47:
                var match = await Validate(admin, await Create(admin, Draft(customer, date: "2051-07-09")));
                await Create(admin, Draft(customer, date: "2051-07-10"));
                var query = $"{Invoices}?customerId={customer}&fromDate=2051-07-09&throughDate=2051-07-10&pageSize=1";
                var first = await admin.Expect(query, HttpMethod.Get, null, 200);
                Assert.True(first.GetProperty("hasMore").GetBoolean());
                Assert.Equal("2051-07-10", Text(Assert.Single(first.GetProperty("items").EnumerateArray()), "invoiceDate"));
                var second = await admin.Expect(query + "&page=2", HttpMethod.Get, null, 200);
                Assert.False(second.GetProperty("hasMore").GetBoolean());
                Assert.Equal(Id(match), Id(Assert.Single(second.GetProperty("items").EnumerateArray())));
                var filtered = await admin.Expect(query + $"&status=Validated&invoiceNumber={Text(match, "invoiceNumber")}", HttpMethod.Get, null, 200);
                Assert.Equal(Id(match), Id(Assert.Single(filtered.GetProperty("items").EnumerateArray())));
                Equal(400, await admin.Send(Invoices + "?pageSize=101"));
                Equal(400, await admin.Send(Invoices + "?fromDate=2052-01-01&throughDate=2051-01-01"));
                break;
            case 51:
                foreach (var year in new[] { 2060, 2061 })
                {
                    var yearCounter = await Counter(A, year);
                    var finalized = await Validate(admin, await Create(admin, Draft(customer, date: $"{year}-01-01")));
                    Assert.Equal($"FAC-{year}-{yearCounter + 1:D6}", Text(finalized, "invoiceNumber"));
                    Assert.Equal(yearCounter + 1, await Counter(A, year));
                }
                break;
            case 52:
                await Sql(migration, A, """
                    INSERT INTO tmspro.invoice_number_counters ("TenantId","NumberingYear","LastAllocatedNumber")
                    VALUES ($1,2062,999999) ON CONFLICT ("TenantId","NumberingYear") DO UPDATE SET "LastAllocatedNumber"=999999
                    """, A);
                var exhausted = await Create(admin, Draft(customer, date: "2062-01-01"));
                Equal(409, await ValidateRequest(admin, exhausted));
                await Unchanged(Id(exhausted), 999999, 2062);
                break;
            case 53:
                await RejectedCreate(admin, Draft(customer, date: "1999-12-31"), 400);
                await RejectedCreate(admin, Draft(customer, date: "2100-01-01"), 400);
                var boundary = await Create(admin, Draft(customer, Enumerable.Repeat(Line("999999.999", "999999.9999", "100.00"), 100).ToArray(),
                    date: "2099-12-31"));
                Assert.Equal("199999999780000.00", Text(boundary, "totalIncludingTax"));
                Assert.Equal("199999999780000.00", Text(await Validate(admin, boundary), "totalIncludingTax"));
                break;
            case 54:
                var draft = await Create(admin, Draft(customer, [Line(), Line()]));
                var id = Id(draft);
                await DeniedSql("23514", """UPDATE tmspro.invoices SET "TotalIncludingTax"=99 WHERE "Id"=$1""", id);
                await DeniedSql("23514", """UPDATE tmspro.invoices SET "InvoiceNumber"='FAC-2026-123456' WHERE "Id"=$1""", id);
                await DeniedSql("23514", """DELETE FROM tmspro.invoice_lines WHERE "InvoiceId"=$1 AND "Position"=1""", id);
                Assert.Equal(2, (await Detail(admin, id)).GetProperty("lines").GetArrayLength());
                break;
            case 55:
            case 56:
                if (test == 55) await Grant(A, false);
                else await Sql(migration, null, """DELETE FROM tmspro.feature_permissions WHERE "PermissionCode"='invoices.create'""");
                try
                {
                    var role = Id(await admin.Expect("/api/v1/roles", HttpMethod.Post, new { name = Key() }, 201));
                    Equal(403, await admin.Send($"/api/v1/roles/{role}/permissions", HttpMethod.Put,
                        new { permissions = new[] { "invoices.create" } }));
                    Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.role_permissions WHERE "RoleId"=$1""", role));
                    await RejectedCreate(admin, Draft(customer), 403);
                }
                finally
                {
                    if (test == 55) await Grant(A, true);
                    else await Sql(migration, null, """
                        INSERT INTO tmspro.feature_permissions ("FeatureId","PermissionCode")
                        SELECT "Id",'invoices.create' FROM tmspro.features WHERE "Code"='INVOICING'
                        """);
                }
                break;
            case 57:
                var historical = await Validate(admin, await Create(admin, Draft(customer)));
                var platform = await Login("platform", "PLATFORM");
                var company = $"/api/v1/admin/tenants/{A}";
                await Grant(A, false);
                await platform.Expect(company + "/deactivate", HttpMethod.Post, null, 200);
                try { Equal(403, await admin.Send($"{Invoices}/{Id(historical)}")); }
                finally
                {
                    await platform.Expect(company + "/activate", HttpMethod.Post, null, 200);
                    await Grant(A, true);
                }
                Assert.Equal("Validated", Text((await Detail(admin, Id(historical))).GetProperty("invoice"), "status"));
                break;
            case 58:
                Equal(400, await admin.Send(Invoices, HttpMethod.Post, Draft(customer), Key(), csrf: false));
                Equal(400, await admin.Send(Invoices, HttpMethod.Post, Draft(customer)));
                Equal(400, await admin.Send(Invoices, HttpMethod.Post, Draft(customer), "short"));
                Assert.Equal(0L, await InvoiceCount(customer, A));
                break;
            case 59:
                var firstDraft = await Create(admin, Draft(customer));
                var secondDraft = await Create(admin, Draft(customer));
                var key = Key();
                await Validate(admin, firstDraft, key);
                var before = await Counter(A, 2026);
                Equal(409, await ValidateRequest(admin, secondDraft, key));
                await Unchanged(Id(secondDraft), before);
                break;
        }
    }

    private static async Task CheckCrossRead(Browser browser, Guid local, Guid foreign)
    {
        Assert.Equal(local, Id((await Detail(browser, local)).GetProperty("invoice")));
        Equal(404, await browser.Send($"{Invoices}/{foreign}"));
    }

    private async Task Unchanged(Guid id, int before, int year = 2026)
    {
        Assert.Equal("Draft", await Sql(runtime, A, """SELECT "Status" FROM tmspro.invoices WHERE "Id"=$1 AND "InvoiceNumber" IS NULL AND "ConcurrencyVersion"=1""", id));
        Assert.Equal(before, await Counter(A, year));
        Assert.Equal(0L, await Audit(id, "invoice.validate"));
    }

    private async Task<int> Counter(Guid tenant, int year) =>
        (int?)await Sql(runtime, tenant, """SELECT "LastAllocatedNumber" FROM tmspro.invoice_number_counters WHERE "NumberingYear"=$1""", year) ?? 0;

    private Task<object?> Audit(Guid invoice, string action) => Sql(migration, null, """
        SELECT count(*) FROM tmspro.audit_log WHERE "TargetId"=$1 AND "Action"=$2 AND "Outcome"='success'
        """, invoice, action);

    private Task<object?> InvoiceCount(Guid customer, Guid tenant) =>
        Sql(runtime, tenant, """SELECT count(*) FROM tmspro.invoices WHERE "CustomerId"=$1""", customer);

    private async Task RejectedCreate(Browser browser, object body, int status)
    {
        var key = Key();
        var before = await Sql(runtime, A, "SELECT count(*) FROM tmspro.invoices");
        Equal(status, await browser.Send(Invoices, HttpMethod.Post, body, key));
        Assert.Equal(before, await Sql(runtime, A, "SELECT count(*) FROM tmspro.invoices"));
        Assert.Equal(0L, await Sql(runtime, A, """SELECT count(*) FROM tmspro.invoice_idempotency WHERE "Key"=$1""", key));
    }

    private async Task<Browser> Admin(Guid? tenant = null)
    {
        var b = tenant == B;
        await Grant(b ? B : A, true);
        return await Login(b ? "admin-b" : "admin-a", b ? "ADMIN_B" : "ADMIN_A");
    }

    private async Task Grant(Guid tenant, bool enabled)
    {
        var platform = await Login("platform", "PLATFORM");
        var path = $"/api/v1/admin/tenants/{tenant}/features";
        var all = await platform.Expect(path, HttpMethod.Get, null, 200);
        var row = all.EnumerateArray().Single(item => Text(item.GetProperty("definition"), "code") == "INVOICING");
        if (row.GetProperty("configured").GetBoolean() != enabled)
            await platform.Expect(path + "/INVOICING", HttpMethod.Put, new { enabled, version = row.GetProperty("version").GetInt64() }, 200);
    }

    private static async Task<Guid> Customer(Browser browser) => Id(await browser.Expect("/api/v1/clients", HttpMethod.Post,
        new { reference = Key(), companyName = "Fictional customer", billingAddress = "Fictional billing address", taxIdentifier = "Fictional-tax-ID" }, 201));

    private static async Task SetCustomer(Browser browser, Guid id, bool active)
    {
        var route = $"/api/v1/clients/{id}";
        var customer = await browser.Expect(route, HttpMethod.Get, null, 200);
        await browser.Expect(route + (active ? "/activate" : "/deactivate"), HttpMethod.Post,
            new { concurrencyVersion = Version(customer) }, 200);
    }

    private static object Draft(Guid customer, object[]? lines = null, string date = Date, string currency = "MAD") =>
        new { customerId = customer, currency, invoiceDate = date, lines = lines ?? [Line()] };
    private static object Line(string quantity = "1", string price = "10", string tax = "20") =>
        new { description = "Fictional service", quantity, unitPriceExcludingTax = price, taxRate = tax };
    private static Task<JsonElement> Create(Browser admin, object body, string? key = null) =>
        admin.Expect(Invoices, HttpMethod.Post, body, 201, key ?? Key());
    private static Task<JsonElement> Detail(Browser browser, Guid id) =>
        browser.Expect($"{Invoices}/{id}", HttpMethod.Get, null, 200);
    private static Task<HttpResponseMessage> ValidateRequest(Browser browser, JsonElement draft, string? key = null) =>
        browser.Send($"{Invoices}/{Id(draft)}/validate", HttpMethod.Post, new { concurrencyVersion = Version(draft) }, key ?? Key());
    private static async Task<JsonElement> Validate(Browser browser, JsonElement draft, string? key = null)
    {
        using var response = await ValidateRequest(browser, draft, key);
        Equal(200, response);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task<Browser> Login(string login, string fixture)
    {
        var browser = New();
        Equal(204, await browser.Send("/api/v1/auth/login", HttpMethod.Post,
            new { email = $"{login}@example.test", password = Env($"POC_SEED_{fixture}_PASSWORD") }));
        return browser;
    }

    private Browser New()
    {
        var result = new Browser();
        browsers.Add(result);
        return result;
    }

    private async Task DeniedSql(string code, string sql, params object[] arguments)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(() => Sql(runtime, A, sql, arguments));
        Assert.Equal(code, failure.SqlState);
    }

    private static async Task<object?> Sql(NpgsqlDataSource source, Guid? tenant, string sql, params object[] args)
    {
        await using var conn = await source.OpenConnectionAsync();
        await using var tx = await conn.BeginTransactionAsync();
        if (tenant is Guid id)
        {
            await using var set = new NpgsqlCommand("SELECT set_config('app.tenant_id',$1,true)", conn, tx);
            set.Parameters.Add(new NpgsqlParameter { Value = id.ToString("D") });
            await set.ExecuteNonQueryAsync();
        }
        await using var cmd = new NpgsqlCommand(sql, conn, tx);
        foreach (var arg in args) cmd.Parameters.Add(new NpgsqlParameter { Value = arg });
        var value = await cmd.ExecuteScalarAsync();
        await tx.CommitAsync();
        return value;
    }

    private static NpgsqlDataSource Source(string role, int pool = 4) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
    {
        Host = "postgres", Database = Database, Username = $"tmspro_poc_{role}", MaxPoolSize = pool,
        Password = Env($"POC_DB_{role.ToUpperInvariant()}_PASSWORD"), SslMode = SslMode.Disable,
    }.ConnectionString);

    private static string Env(string variable) => Environment.GetEnvironmentVariable(variable)
        ?? throw new InvalidOperationException($"Missing isolated test fixture variable {variable}.");
    private static string Key() => Guid.NewGuid().ToString("N");
    private static string Text(JsonElement row, string field) => row.GetProperty(field).GetString()!;
    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
    private static long Version(JsonElement row) => row.GetProperty("concurrencyVersion").GetInt64();
    private static void Equal(int expected, HttpResponseMessage response) => Assert.Equal(expected, (int)response.StatusCode);

    private static async Task<ResponsePair> Responses(Task<HttpResponseMessage> first, Task<HttpResponseMessage> second)
    {
        var result = await Task.WhenAll(first, second);
        return new ResponsePair(result[0], result[1]);
    }

    private sealed record ResponsePair(HttpResponseMessage First, HttpResponseMessage Second) : IAsyncDisposable
    {
        internal int[] Statuses() => new[] { (int)First.StatusCode, (int)Second.StatusCode }.Order().ToArray();
        public ValueTask DisposeAsync()
        {
            First.Dispose();
            Second.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var browser in browsers) browser.Dispose();
        await runtime.DisposeAsync();
        await migration.DisposeAsync();
    }

    private sealed class Browser : IDisposable
    {
        private readonly HttpClient client = new(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("http://p4b-api:8080"), Timeout = TimeSpan.FromSeconds(20),
        };

        internal string? AuthenticationCookie { get; set; }

        internal async Task<HttpResponseMessage> Send(string path, HttpMethod? method = null, object? body = null, string? key = null,
            HttpCompletionOption completion = HttpCompletionOption.ResponseContentRead, bool csrf = true)
        {
            using var request = new HttpRequestMessage(method ?? HttpMethod.Get, path);
            request.Headers.Host = "127.0.0.1";
            if (AuthenticationCookie is not null) request.Headers.Add("Cookie", AuthenticationCookie);
            if (body is not null) request.Content = JsonContent.Create(body);
            if (key is not null) request.Headers.Add("Idempotency-Key", key);
            if (csrf && request.Method != HttpMethod.Get)
            {
                using var tokenRequest = new HttpRequestMessage(HttpMethod.Get, "/api/v1/auth/csrf");
                tokenRequest.Headers.Host = "127.0.0.1";
                using var response = await client.SendAsync(tokenRequest);
                Equal(200, response);
                request.Headers.Add("X-CSRF-TOKEN", Text(await response.Content.ReadFromJsonAsync<JsonElement>(), "token"));
            }
            return await client.SendAsync(request, completion);
        }

        internal async Task<JsonElement> Expect(string path, HttpMethod method, object? body, int status, string? key = null)
        {
            using var response = await Send(path, method, body, key);
            Equal(status, response);
            return await response.Content.ReadFromJsonAsync<JsonElement>();
        }

        internal async Task DiscardResponse(string path, object body, string key)
        {
            using var response = await Send(path, HttpMethod.Post, body, key, HttpCompletionOption.ResponseHeadersRead);
            // The initiating caller never inspects the status or reads the response body.
        }

        public void Dispose() => client.Dispose();
    }
}
