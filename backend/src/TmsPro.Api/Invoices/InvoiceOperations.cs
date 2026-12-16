using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TmsPro.Api.Access;
using TmsPro.Api.Features;
using TmsPro.Infrastructure.Access;
using TmsPro.Infrastructure.Invoices;
using TmsPro.Modules.Customers;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Invoicing;
using static TmsPro.Modules.Invoicing.InvoiceCalculator;

namespace TmsPro.Api.Invoices;

internal sealed partial class InvoiceOperations(AccessDb db, AccessRequests access, FeatureStore features)
{
    internal Task<IResult> Run(HttpContext http, string permission, bool write,
        Func<Guid, Guid, CancellationToken, Task<IResult>> work) =>
        RunScoped(http, permission, write, false, (tenant, actor, _, _, ct) => work(tenant, actor, ct));

    private Task<IResult> RunScoped(HttpContext http, string permission, bool write, bool approvalPolicy,
        Func<Guid, Guid, HashSet<string>, FeatureAvailability?, CancellationToken, Task<IResult>> work) =>
        access.InTenant(http, permission, write, async (scope, tenant, effective, ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var sessionActive = await (from session in db.Sessions.AsNoTracking()
                join user in db.Users.AsNoTracking() on session.UserId equals user.Id
                where session.Id == scope.SessionId && session.UserId == scope.UserId &&
                    session.TenantId == tenant && session.RevokedAt == null && session.ExpiresAt > now && user.IsActive
                select session.Id).AnyAsync(ct);
            if (!sessionActive) throw new AccessProblem(403, "The session is no longer active.");

            if (write && approvalPolicy) await features.LockCatalog(false, ct);
            var availability = write || approvalPolicy ? await features.Read(tenant, ct) : null;
            var feature = permission == InvoiceApproval.Permission ? InvoiceApproval.Feature : InvoicePolicy.Feature;
            if (write && !availability!.Allows(permission, feature))
                throw new AccessProblem(403, "Invoicing is not available for this operation.");

            db.CustomerTenantId = tenant;
            db.InvoiceTenantId = tenant;
            try { return await work(tenant, scope.UserId, effective, availability, ct); }
            catch (InvalidInvoiceInput error) { throw new AccessProblem(400, error.Message); }
            finally
            {
                db.InvoiceTenantId = null;
                db.CustomerTenantId = null;
            }
        });

    internal IQueryable<Invoice> Query() => db.Invoices.AsNoTracking();

    internal async Task<Invoice> Find(Guid id, bool tracked, CancellationToken ct)
    {
        var query = tracked ? db.Invoices : Query();
        return await query.Include(row => row.Lines).SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new AccessProblem(404, "Invoice not found.");
    }

    internal Task<IResult> Create(HttpContext http, CreateInvoice input, string? key) =>
        Run(http, InvoicePolicy.Create, true, async (tenant, actor, ct) =>
        {
            var requestKey = InvoiceInputs.Key(key);
            var date = InvoiceInputs.Date(input.InvoiceDate);
            var customer = input.CustomerId ?? throw new AccessProblem(400, "Customer is required.");
            var draft = CalculatedDraft.From(input.Currency, input.Lines);
            var fingerprint = Fingerprint(new
            {
                customer, date, currency = input.Currency,
                lines = draft.Lines.Select(line => new
                {
                    line.Description, quantity = Format(line.Input.Quantity, 3),
                    unitPrice = Format(line.Input.UnitPriceExcludingTax, 4), taxRate = Format(line.Input.TaxRate, 2),
                }),
            });
            var replay = await Replay(actor, InvoicePolicy.Create, requestKey, fingerprint, ct);
            if (replay is not null) return Created(replay);

            await ActiveCustomer(customer, ct);
            var now = DateTimeOffset.UtcNow;
            var row = new Invoice
            {
                Id = Guid.NewGuid(), TenantId = tenant, CustomerId = customer, InvoiceDate = date,
                CreatedAtUtc = now, UpdatedAtUtc = now, CreatedByUserId = actor,
            };
            db.Invoices.Add(row);
            ReplaceLines(row, draft);
            access.Audit(http, "invoice.create", "success", row.Id);
            var receipt = StoreReceipt(row, actor, InvoicePolicy.Create, requestKey, fingerprint);
            await db.SaveChangesAsync(ct);
            return Created(receipt);
        });

    internal Task<IResult> Update(HttpContext http, Guid id, UpdateInvoice input) =>
        Run(http, InvoicePolicy.Update, true, async (_, _, ct) =>
        {
            var row = await Find(id, true, ct);
            CheckDraft(row, InvoiceInputs.Version(input.ConcurrencyVersion));
            if (input.CustomerId is null && input.InvoiceDate is null && input.Lines is null)
                throw new AccessProblem(400, "Supply at least one editable invoice field.");

            row.CustomerId = input.CustomerId ?? row.CustomerId;
            await ActiveCustomer(row.CustomerId, ct);
            if (input.InvoiceDate.HasValue) row.InvoiceDate = InvoiceInputs.Date(input.InvoiceDate);
            if (input.Lines is not null) ReplaceLines(row, CalculatedDraft.From(row.Currency, input.Lines));
            else SetTotals(row, Recalculate(row).Total);
            AdvanceVersion(row);
            access.Audit(http, "invoice.update", "success", row.Id);
            await db.SaveChangesAsync(ct);
            return Results.Ok(InvoiceDetail.From(row));
        });

    internal Task<IResult> Validate(HttpContext http, Guid id, ValidateInvoice input, string? key) =>
        RunScoped(http, InvoicePolicy.Validate, true, true, async (tenant, actor, _, availability, ct) =>
        {
            var requestKey = InvoiceInputs.Key(key);
            var version = InvoiceInputs.Version(input.ConcurrencyVersion);
            var fingerprint = Fingerprint(new { id, version });
            var replay = await Replay(actor, InvoicePolicy.Validate, requestKey, fingerprint, ct);
            if (replay is not null) return Results.Ok(replay);

            var row = await Find(id, true, ct);
            CheckDraft(row, version);
            var customer = await ActiveCustomer(row.CustomerId, ct);
            var check = Recalculate(row);
            VerifyAmounts(row, check);
            await RequireApproval(row, availability!, ct);
            AdvanceVersion(row);
            var year = InvoiceInputs.Date(row.InvoiceDate).Year;
            var number = await Allocate(tenant, year, ct);
            row.InvoiceNumber = FormattableString.Invariant($"FAC-{year:D4}-{number:D6}");
            row.CustomerBillingSnapshot = JsonSerializer.Serialize(new BillingSnapshot(customer.Reference,
                customer.CompanyName, customer.BillingAddress, customer.TaxIdentifier), JsonSerializerOptions.Web);
            row.Status = InvoiceStatus.Validated;
            row.ValidatedAtUtc = row.UpdatedAtUtc;
            row.ValidatedByUserId = actor;
            SetTotals(row, check.Total);
            access.Audit(http, "invoice.validate", "success", row.Id,
                newValue: JsonSerializer.Serialize(new { invoiceNumber = row.InvoiceNumber }, JsonSerializerOptions.Web));
            var receipt = StoreReceipt(row, actor, InvoicePolicy.Validate, requestKey, fingerprint);
            await db.SaveChangesAsync(ct);
            return Results.Ok(receipt);
        });

    private async Task<Customer> ActiveCustomer(Guid id, CancellationToken ct)
    {
        var customer = await db.Clients.AsNoTracking().SingleOrDefaultAsync(row => row.Id == id, ct);
        if (customer is null) throw new AccessProblem(404, "Customer not found.");
        if (!customer.IsActive) throw new AccessProblem(409, "The customer is inactive.");
        return customer;
    }

    private static void CheckDraft(Invoice row, long version)
    {
        if (row.Status != InvoiceStatus.Draft) throw new AccessProblem(409, "The invoice is already validated.");
        if (row.ConcurrencyVersion != version) throw new AccessProblem(409, "The draft has changed.");
    }

    private static void AdvanceVersion(Invoice row)
    {
        if (row.ConcurrencyVersion >= InvoicePolicy.MaximumVersion)
            throw new AccessProblem(409, "The invoice version cannot be incremented.");
        row.ConcurrencyVersion++;
        row.UpdatedAtUtc = DateTimeOffset.UtcNow;
    }

    private void ReplaceLines(Invoice row, CalculatedDraft draft)
    {
        var existing = row.Lines.ToDictionary(item => item.Position);
        foreach (var obsolete in row.Lines.Where(item => item.Position > draft.Lines.Length).ToArray())
        {
            db.InvoiceLines.Remove(obsolete);
            row.Lines.Remove(obsolete);
        }
        for (var i = 0; i < draft.Lines.Length; i++)
        {
            var next = draft.Lines[i];
            if (!existing.TryGetValue(i + 1, out var line))
            {
                line = new InvoiceLine { TenantId = row.TenantId, Id = Guid.NewGuid(), InvoiceId = row.Id, Position = i + 1 };
                row.Lines.Add(line);
                db.InvoiceLines.Add(line);
            }
            line.Description = next.Description;
            line.Quantity = next.Input.Quantity;
            line.UnitPriceExcludingTax = next.Input.UnitPriceExcludingTax;
            line.TaxRate = next.Input.TaxRate;
            line.LineTotalExcludingTax = next.Amounts.ExcludingTax;
            line.LineTaxAmount = next.Amounts.Tax;
            line.LineTotalIncludingTax = next.Amounts.IncludingTax;
        }
        SetTotals(row, draft.Total);
    }

    private static Calculation Recalculate(Invoice row) => Calculate(row.Currency, row.Lines.OrderBy(line => line.Position)
        .Select(line => new LineInput(line.Quantity, line.UnitPriceExcludingTax, line.TaxRate)).ToArray());

    private static void SetTotals(Invoice row, Amounts amounts)
    {
        row.TotalExcludingTax = amounts.ExcludingTax;
        row.TotalTax = amounts.Tax;
        row.TotalIncludingTax = amounts.IncludingTax;
    }

    private static void VerifyAmounts(Invoice row, Calculation amounts)
    {
        if (amounts.Total != new Amounts(row.TotalExcludingTax, row.TotalTax, row.TotalIncludingTax) ||
            !row.Lines.OrderBy(line => line.Position)
                .Select(line => new Amounts(line.LineTotalExcludingTax, line.LineTaxAmount, line.LineTotalIncludingTax))
                .SequenceEqual(amounts.Lines))
            throw new AccessProblem(409, "Stored invoice totals do not match the calculated amounts.");
    }

    private async Task<int> Allocate(Guid tenant, int year, CancellationToken ct)
    {
        var connection = (NpgsqlConnection)db.Database.GetDbConnection();
        var transaction = (NpgsqlTransaction)db.Database.CurrentTransaction!.GetDbTransaction();
        await using var command = new NpgsqlCommand("""
            INSERT INTO tmspro.invoice_number_counters AS counter ("TenantId", "NumberingYear", "LastAllocatedNumber")
            VALUES ($1, $2, 1)
            ON CONFLICT ("TenantId", "NumberingYear") DO UPDATE
            SET "LastAllocatedNumber" = counter."LastAllocatedNumber" + 1
            WHERE counter."LastAllocatedNumber" < 999999
            RETURNING "LastAllocatedNumber"
            """, connection, transaction);
        command.Parameters.Add(new NpgsqlParameter<Guid> { TypedValue = tenant });
        command.Parameters.Add(new NpgsqlParameter<int> { TypedValue = year });
        return await command.ExecuteScalarAsync(ct) is int value ? value :
            throw new AccessProblem(409, "Invoice numbering is exhausted for this year.");
    }

    private async Task<InvoiceHeader?> Replay(Guid actor, string operation, string key, byte[] fingerprint, CancellationToken ct)
    {
        var receipt = await db.InvoiceReceipts.AsNoTracking().SingleOrDefaultAsync(
            row => row.ActorId == actor && row.Operation == operation && row.Key == key, ct);
        if (receipt is null) return null;
        if (!CryptographicOperations.FixedTimeEquals(receipt.Fingerprint, fingerprint))
            throw new AccessProblem(409, "This idempotency key was already used for a different request.");
        return JsonSerializer.Deserialize<InvoiceHeader>(receipt.Response, JsonSerializerOptions.Web)
            ?? throw new InvalidOperationException("An invoice receipt is missing its response.");
    }

    private InvoiceHeader StoreReceipt(Invoice row, Guid actor, string operation, string key, byte[] fingerprint)
    {
        var response = InvoiceHeader.From(row);
        db.InvoiceReceipts.Add(new InvoiceReceipt
        {
            TenantId = row.TenantId, InvoiceId = row.Id, ActorId = actor, Operation = operation,
            Key = key, Fingerprint = fingerprint, Response = JsonSerializer.Serialize(response, JsonSerializerOptions.Web),
            CreatedAtUtc = DateTimeOffset.UtcNow,
        });
        return response;
    }

    private static byte[] Fingerprint<T>(T value) =>
        SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(new { version = 1, request = value }, JsonSerializerOptions.Web));

    private static IResult Created(InvoiceHeader row) => Results.Created($"/api/v1/invoices/{row.Id:D}", row);
}
