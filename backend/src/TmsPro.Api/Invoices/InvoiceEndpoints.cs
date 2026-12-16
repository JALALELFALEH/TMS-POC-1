using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using TmsPro.Api.Access;
using TmsPro.Modules.Invoicing;

namespace TmsPro.Api.Invoices;

internal static class InvoiceEndpoints
{
    internal static void MapInvoiceEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1/invoices").WithTags("Invoices");
        Secure(group.MapGet("", List), InvoicePolicy.Read).Produces<InvoicePage>()
            .WithDescription("Historical access. Page defaults to 1, pageSize to 25 (max 100). Sort: invoiceDate descending, ID ascending.");
        Secure(group.MapGet("/{id:guid}", (Guid id, HttpContext http, InvoiceOperations operations) =>
            operations.Run(http, InvoicePolicy.Read, false, async (_, _, ct) =>
                Results.Ok(InvoiceDetail.From(await operations.Find(id, false, ct))))),
            InvoicePolicy.Read).Produces<InvoiceDetail>();
        Secure(group.MapPost("", (CreateInvoice input, [FromHeader(Name = "Idempotency-Key")] string? key,
            HttpContext http, InvoiceOperations operations) => operations.Create(http, input, key)), InvoicePolicy.Create)
            .Produces<InvoiceHeader>(201)
            .WithDescription("Requires Idempotency-Key (16–128 ASCII characters). Monetary inputs are base-ten strings; no JSON numbers, exponents or signs. Quantity has at most 3 fractional digits, unit price 4, tax rate 2. Currency MAD.");
        Secure(group.MapPatch("/{id:guid}", (Guid id, UpdateInvoice input, HttpContext http, InvoiceOperations operations) =>
            operations.Update(http, id, input)), InvoicePolicy.Update).Produces<InvoiceDetail>()
            .WithDescription("Requires the current concurrencyVersion. If supplied, lines replaces the entire line list. Financial inputs use the create contract.");
        Secure(group.MapPost("/{id:guid}/validate", (Guid id, ValidateInvoice input, [FromHeader(Name = "Idempotency-Key")] string? key,
            HttpContext http, InvoiceOperations operations) => operations.Validate(http, id, input, key)), InvoicePolicy.Validate)
            .Produces<InvoiceHeader>()
            .WithDescription("Requires Idempotency-Key and the draft's concurrencyVersion. A committed retry returns the original receipt. Totals are invariant strings with two decimal places.");
        Secure(group.MapGet("/{id:guid}/approval", (Guid id, HttpContext http, InvoiceOperations operations) =>
            operations.ReadApproval(http, id)), InvoicePolicy.Read).Produces<ApprovalView>();
        Secure(group.MapPost("/{id:guid}/approval/submit", (Guid id, ApprovalInput input, HttpContext http, InvoiceOperations operations) =>
            operations.ChangeApproval(http, id, input, false)), InvoicePolicy.Validate).Produces<ApprovalView>();
        Secure(group.MapPost("/{id:guid}/approval/approve", (Guid id, ApprovalInput input, HttpContext http, InvoiceOperations operations) =>
            operations.ChangeApproval(http, id, input, true)), InvoiceApproval.Permission).Produces<ApprovalView>();
    }

    private static RouteHandlerBuilder Secure(RouteHandlerBuilder handler, string permission) =>
        handler.RequireAuthorization(permission).ProducesProblem(400).ProducesProblem(401).ProducesProblem(403)
            .ProducesProblem(404).ProducesProblem(409);

    private static Task<IResult> List(HttpContext http, InvoiceOperations operations, Guid? customerId,
        string? status, string? invoiceNumber, DateOnly? fromDate, DateOnly? throughDate, int page = 1, int pageSize = 25) =>
        operations.Run(http, InvoicePolicy.Read, false, async (_, _, ct) =>
        {
            if (page is < 1 or > 10_000 || pageSize is < 1 or > 100)
                throw new AccessProblem(400, "Page must be 1–10000 and pageSize must be 1–100.");
            if (fromDate > throughDate)
                throw new AccessProblem(400, "fromDate must not be later than throughDate.");
            var query = operations.Query();
            if (customerId.HasValue) query = query.Where(row => row.CustomerId == customerId);
            if (status is not null)
            {
                var filter = status switch
                {
                    "Draft" => InvoiceStatus.Draft,
                    "Validated" => InvoiceStatus.Validated,
                    _ => throw new AccessProblem(400, "Status must be Draft or Validated."),
                };
                query = query.Where(row => row.Status == filter);
            }
            if (invoiceNumber is not null)
            {
                if (invoiceNumber.Length != 15) throw new AccessProblem(400, "Invoice number must have 15 characters.");
                query = query.Where(row => row.InvoiceNumber == invoiceNumber);
            }
            if (fromDate.HasValue) query = query.Where(row => row.InvoiceDate >= fromDate.Value);
            if (throughDate.HasValue) query = query.Where(row => row.InvoiceDate <= throughDate.Value);
            var rows = await query.OrderByDescending(row => row.InvoiceDate).ThenBy(row => row.Id)
                .Skip((page - 1) * pageSize).Take(pageSize + 1).ToArrayAsync(ct);
            return Results.Ok(new InvoicePage(page, pageSize, rows.Length > pageSize,
                rows.Take(pageSize).Select(InvoiceHeader.From).ToArray()));
        });
}
