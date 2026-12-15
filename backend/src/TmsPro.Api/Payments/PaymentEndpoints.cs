using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Mvc;
using TmsPro.Modules.Invoicing;
using TmsPro.Modules.Payments;

namespace TmsPro.Api.Payments;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record CreatePayment(
    [property: Required, MaxLength(18), RegularExpression(@"^[0-9]+(\.[0-9]{1,2})?$")] string? Amount,
    [property: Required] string? Currency, [property: Required] DateOnly? PaymentDate,
    [property: Required] string? PaymentMethod, [property: MaxLength(100)] string? ExternalReference,
    [property: MaxLength(500)] string? Notes);

internal sealed record PaymentView(Guid Id, Guid InvoiceId, string Amount, string Currency, DateOnly PaymentDate,
    string PaymentMethod, string? ExternalReference, string? Notes, DateTimeOffset CreatedAtUtc, Guid CreatedByUserId)
{
    internal static PaymentView From(Payment p) => new(p.Id, p.InvoiceId, InvoiceCalculator.Format(p.Amount, 2),
        p.Currency, p.PaymentDate, p.PaymentMethod, p.ExternalReference, p.Notes, p.CreatedAtUtc, p.CreatedByUserId);
}

internal sealed record PaymentPage(int Page, int PageSize, bool HasMore, PaymentView[] Items);
internal sealed record PaymentSummary(Guid InvoiceId, string Currency, string InvoiceTotal, string TotalPaid,
    string OutstandingBalance, string PaymentStatus);

internal static class PaymentEndpoints
{
    internal static void MapPaymentEndpoints(this WebApplication app)
    {
        var group = app.MapGroup("/api/v1").WithTags("Payments");
        Secure(group.MapGet("/payments", (HttpContext http, PaymentOperations ops, Guid? invoiceId,
            string? paymentMethod, DateOnly? fromDate, DateOnly? throughDate, int page = 1, int pageSize = 25) =>
            ops.List(http, invoiceId, paymentMethod, fromDate, throughDate, page, pageSize, false)))
            .Produces<PaymentPage>().WithDescription("Historical payments. Inclusive dates, pageSize 1–100. Payment date descending, ID ascending.");
        Secure(group.MapGet("/payments/{id:guid}", (Guid id, HttpContext http, PaymentOperations ops) =>
            ops.Get(http, id))).Produces<PaymentView>();
        Secure(group.MapGet("/invoices/{id:guid}/payments", (Guid id, HttpContext http, PaymentOperations ops,
            string? paymentMethod, DateOnly? fromDate, DateOnly? throughDate, int page = 1, int pageSize = 25) =>
            ops.List(http, id, paymentMethod, fromDate, throughDate, page, pageSize, true))).Produces<PaymentPage>();
        Secure(group.MapGet("/invoices/{id:guid}/payment-summary", (Guid id, HttpContext http, PaymentOperations ops) =>
            ops.Summary(http, id))).Produces<PaymentSummary>().WithDescription("Requires payments.read. Validated invoices only. Two-decimal MAD strings.");
        Secure(group.MapPost("/invoices/{id:guid}/payments", (Guid id, CreatePayment input,
            [FromHeader(Name = "Idempotency-Key")] string? key, HttpContext http, PaymentOperations ops) =>
            ops.Post(http, id, input, key)), PaymentPolicy.Create).Produces<PaymentView>(201)
            .WithDescription("Manual posting. Requires X-CSRF-TOKEN and Idempotency-Key (16–128 ASCII key characters). Positive MAD string, at most two decimals. Cash, BankTransfer, Cheque, Card or Other. Never supply instrument credentials.");
    }

    private static RouteHandlerBuilder Secure(RouteHandlerBuilder endpoint, string permission = PaymentPolicy.Read) =>
        endpoint.RequireAuthorization(permission).ProducesProblem(400).ProducesProblem(401)
            .ProducesProblem(403).ProducesProblem(404).ProducesProblem(409);
}
