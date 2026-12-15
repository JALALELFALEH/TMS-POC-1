using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using TmsPro.Api.Access;
using TmsPro.Api.Features;
using TmsPro.Api.Invoices;
using TmsPro.Infrastructure.Access;
using TmsPro.Infrastructure.Payments;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Payments;

namespace TmsPro.Api.Payments;

internal sealed class PaymentOperations(AccessDb db, AccessRequests access, FeatureStore features)
{
    private Task<IResult> Run(HttpContext http, bool write, Func<Guid, Guid, CancellationToken, Task<IResult>> work) =>
        access.InTenant(http, write ? PaymentPolicy.Create : PaymentPolicy.Read, write, async (scope, tenant, _, ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            if (!await (from s in db.Sessions.AsNoTracking()
                        join u in db.Users.AsNoTracking() on s.UserId equals u.Id
                        where s.Id == scope.SessionId && s.UserId == scope.UserId && s.TenantId == tenant &&
                            s.RevokedAt == null && s.ExpiresAt > now && u.IsActive
                        select s.Id).AnyAsync(ct))
                throw new AccessProblem(403, "Inactive session.");

            db.PaymentTenantId = db.InvoiceTenantId = tenant;
            try { return await work(tenant, scope.UserId, ct); }
            catch (InvalidPayment e) { throw new AccessProblem(400, e.Message); }
            catch (Overpayment e) { throw new AccessProblem(409, e.Message); }
            finally { db.PaymentTenantId = db.InvoiceTenantId = null; }
        }, sharedTenantLock: write);

    private async Task<Payment> Find(Guid id, CancellationToken ct) =>
        await db.Payments.AsNoTracking().SingleOrDefaultAsync(p => p.Id == id, ct)
            ?? throw new AccessProblem(404, "Payment not found.");

    internal Task<IResult> Get(HttpContext http, Guid id) => Run(http, false, async (_, _, ct) =>
        Results.Ok(PaymentView.From(await Find(id, ct))));

    internal Task<IResult> List(HttpContext http, Guid? invoiceId, string? method, DateOnly? from, DateOnly? through,
        int page, int pageSize, bool nested) => Run(http, false, async (_, _, ct) =>
    {
        if (page is < 1 or > 10000 || pageSize is < 1 or > 100 || from > through)
            throw new AccessProblem(400, "Invalid pagination or date range.");
        if (nested && !await db.Invoices.AnyAsync(i => i.Id == invoiceId, ct))
            throw new AccessProblem(404, "Invoice not found.");
        var query = db.Payments.AsNoTracking();
        if (invoiceId.HasValue) query = query.Where(p => p.InvoiceId == invoiceId);
        if (method is not null)
        {
            var filter = PaymentPolicy.Method(method);
            query = query.Where(p => p.PaymentMethod == filter);
        }
        if (from.HasValue) query = query.Where(p => p.PaymentDate >= from.Value);
        if (through.HasValue) query = query.Where(p => p.PaymentDate <= through.Value);
        var rows = await query.OrderByDescending(p => p.PaymentDate).ThenBy(p => p.Id)
            .Skip((page - 1) * pageSize).Take(pageSize + 1).ToArrayAsync(ct);
        return Results.Ok(new PaymentPage(page, pageSize, rows.Length > pageSize,
            rows.Take(pageSize).Select(PaymentView.From).ToArray()));
    });

    private async Task<(Invoice Invoice, decimal Paid, Balance Balance)> ReadBalance(Guid id, CancellationToken ct)
    {
        var row = await db.Invoices.AsNoTracking().Where(i => i.Id == id).Select(i => new
        {
            Invoice = i,
            Paid = db.Payments.Where(p => p.InvoiceId == i.Id && p.TenantId == i.TenantId).Sum(p => p.Amount),
        }).SingleOrDefaultAsync(ct) ?? throw new AccessProblem(404, "Invoice not found.");
        if (row.Invoice.Status != InvoiceStatus.Validated) throw new AccessProblem(409, "Invoice is not validated.");
        return (row.Invoice, row.Paid, new Balance(row.Invoice.TotalIncludingTax, row.Paid));
    }

    internal Task<IResult> Summary(HttpContext http, Guid id) => Run(http, false, async (_, _, ct) =>
    {
        var (invoice, paid, balance) = await ReadBalance(id, ct);
        return Results.Ok(new PaymentSummary(id, invoice.Currency, Money(invoice.TotalIncludingTax), Money(paid),
            Money(balance.Outstanding), balance.Status));
    });

    internal Task<IResult> Post(HttpContext http, Guid id, CreatePayment input, string? key) =>
        Run(http, true, async (tenant, actor, ct) =>
        {
            var grants = await features.Read(tenant, ct);
            if (!grants.Allows(PaymentPolicy.Create, PaymentPolicy.Feature))
                throw new AccessProblem(403, "Payments unavailable.");
            var requestKey = InvoiceInputs.Key(key);
            var amount = PaymentPolicy.Parse(input.Amount, input.Currency);
            var method = PaymentPolicy.Method(input.PaymentMethod);
            var date = input.PaymentDate;
            if (!date.HasValue || date < InvoicePolicy.EarliestDate || date > InvoicePolicy.LatestDate)
                throw new AccessProblem(400, "Payment date must be between 2000-01-01 and 2099-12-31.");
            var reference = Optional(input.ExternalReference, PaymentPolicy.ReferenceLength);
            var notes = Optional(input.Notes, PaymentPolicy.NotesLength);
            var hash = SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new
            {
                version = 1, id, amount = Money(amount), input.Currency, method, date, reference, notes,
            }));
            var lockKey = $"{tenant:D}:{actor:D}:{PaymentPolicy.Create}:{requestKey}";
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT pg_advisory_xact_lock(hashtextextended({lockKey}, 5101))", ct);
            var receipt = await db.PaymentReceipts.AsNoTracking()
                .SingleOrDefaultAsync(r => r.ActorId == actor && r.Key == requestKey, ct);
            if (receipt is not null)
            {
                CheckPartial(grants, receipt.WasPartial);
                if (!CryptographicOperations.FixedTimeEquals(hash, receipt.Fingerprint))
                    throw new AccessProblem(409, "This idempotency key was already used for a different payment.");
                return Created(await Find(receipt.PaymentId, ct));
            }

            await db.Database.ExecuteSqlInterpolatedAsync(
                $"""SELECT 1 FROM tmspro.invoices WHERE "TenantId"={tenant} AND "Id"={id} FOR UPDATE""", ct);
            var (invoice, _, balance) = await ReadBalance(id, ct);
            if (date < invoice.InvoiceDate || input.Currency != invoice.Currency)
                throw new AccessProblem(400, "Check the payment date and invoice currency.");
            var partial = balance.IsPartial(amount);
            CheckPartial(grants, partial);

            var pid = Guid.NewGuid();
            await db.Database.ExecuteSqlInterpolatedAsync(
                $"SELECT tmspro.post_payment({pid},{id},{amount},{invoice.Currency},{date.Value},{method},{reference}::text,{notes}::text)", ct);
            var payment = await Find(pid, ct);
            access.Audit(http, "payment.create", "success", pid, newValue: JsonSerializer.Serialize(new
            {
                invoiceId = id, paymentId = pid, amount = Money(payment.Amount), currency = payment.Currency,
            }));
            db.PaymentReceipts.Add(new PaymentReceipt(tenant, actor, requestKey, hash, pid, partial, payment.CreatedAtUtc));
            await db.SaveChangesAsync(ct);
            return Created(payment);
        });

    private static void CheckPartial(FeatureAvailability grants, bool partial)
    {
        if (partial && !grants.Definitions.Any(f => f.Code == PaymentPolicy.Partial &&
            f.IsImplemented && grants.Evaluate(f.Id).Available))
            throw new AccessProblem(403, "Partial payments unavailable.");
    }

    private static string? Optional(string? value, int limit)
    {
        if (value is null) return null;
        if (value.Length > limit || value.Any(char.IsControl))
            throw new AccessProblem(400, $"Use at most {limit} characters without control characters.");
        return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
    }

    private static string Money(decimal value) => InvoiceCalculator.Format(value, 2);
    private static IResult Created(Payment p) => Results.Created($"/api/v1/payments/{p.Id:D}", PaymentView.From(p));
}
