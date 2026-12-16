using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TmsPro.Api.Access;
using TmsPro.Infrastructure.Invoices;
using TmsPro.Modules.FeatureManagement;
using TmsPro.Modules.Invoicing;

namespace TmsPro.Api.Invoices;

[JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
internal sealed record ApprovalInput(long? ConcurrencyVersion, string? PolicyVersion);

internal sealed record ApprovalHistory(long Revision, bool Approved, DateTimeOffset OccurredAtUtc);
internal sealed record ApprovalView(long Revision, string? PolicyVersion, string? ThresholdMad, bool Required,
    string State, bool CanSubmit, bool CanApprove, bool CanValidate, ApprovalHistory? Latest);

internal sealed partial class InvoiceOperations
{
    private sealed record ApprovalPolicy(string Version, decimal Threshold);

    private static ApprovalPolicy? ApprovalPolicyFor(FeatureAvailability availability)
    {
        if (!availability.Allows(InvoiceApproval.Permission, InvoiceApproval.Feature)) return null;
        var approval = availability.Definitions.Single(row => row.Code == InvoiceApproval.Feature);
        var invoicing = availability.Definitions.Single(row => row.Code == InvoicePolicy.Feature);
        var approvalGrant = availability.Grant(approval.Id)!;
        var invoiceGrant = availability.Grant(invoicing.Id)!;
        return new ApprovalPolicy(FormattableString.Invariant(
            $"{approvalGrant.Version}:{invoiceGrant.Version}:{approval.UpdatedAtUtc.UtcTicks}:{invoicing.UpdatedAtUtc.UtcTicks}"),
            approvalGrant.ApprovalThresholdMad!.Value);
    }

    private IQueryable<InvoiceApprovalEvent> Events(Invoice invoice) =>
        db.InvoiceApprovalEvents.AsNoTracking()
            .Where(row => row.TenantId == invoice.TenantId && row.InvoiceId == invoice.Id);

    private IQueryable<InvoiceApprovalEvent> CurrentEvents(Invoice invoice, ApprovalPolicy policy) =>
        Events(invoice).Where(row => row.Revision == invoice.ConcurrencyVersion &&
            row.PolicyVersion == policy.Version && row.TotalIncludingTax == invoice.TotalIncludingTax);

    private async Task RequireApproval(Invoice invoice, FeatureAvailability availability, CancellationToken ct)
    {
        if (ApprovalPolicyFor(availability) is { } policy && invoice.TotalIncludingTax >= policy.Threshold &&
            !await CurrentEvents(invoice, policy).AnyAsync(row => row.IsApproval, ct))
            throw new AccessProblem(409, "Approval is required for this invoice revision and policy.");
    }

    private async Task<Invoice> ApprovalInvoice(Guid id, CancellationToken ct) =>
        await Query().SingleOrDefaultAsync(row => row.Id == id, ct)
            ?? throw new AccessProblem(404, "Invoice not found.");

    internal Task<IResult> ReadApproval(HttpContext http, Guid id) =>
        RunScoped(http, InvoicePolicy.Read, false, true, async (_, actor, effective, availability, ct) =>
            Results.Ok(await DescribeApproval(await ApprovalInvoice(id, ct), actor, effective, availability!, ct)));

    internal Task<IResult> ChangeApproval(HttpContext http, Guid id, ApprovalInput input, bool approve) =>
        RunScoped(http, approve ? InvoiceApproval.Permission : InvoicePolicy.Validate, true, true,
            async (tenant, actor, effective, availability, ct) =>
            {
                if (!effective.Contains(InvoicePolicy.Read)) throw new AccessProblem(403, "Invoice read permission is required.");
                var policy = ApprovalPolicyFor(availability!) ??
                    throw new AccessProblem(403, "Invoice approval is not available.");
                var invoice = await ApprovalInvoice(id, ct);
                CheckDraft(invoice, InvoiceInputs.Version(input.ConcurrencyVersion));
                if (input.PolicyVersion != policy.Version || invoice.TotalIncludingTax < policy.Threshold)
                    throw new AccessProblem(409, "Approval requirements changed. Reload the invoice.");
                var current = await CurrentEvents(invoice, policy).ToArrayAsync(ct);
                var submission = current.SingleOrDefault(row => !row.IsApproval);
                var existing = current.SingleOrDefault(row => row.IsApproval == approve);
                if (approve && submission is null)
                    throw new AccessProblem(409, "Submit the invoice for approval first.");
                if (approve && submission!.ActorId == actor)
                    throw new AccessProblem(403, "The submitter cannot approve the same invoice request.");
                if (existing is not null && existing.ActorId != actor)
                    throw new AccessProblem(409, "This decision has already been recorded.");
                if (existing is null)
                {
                    db.InvoiceApprovalEvents.Add(new()
                    {
                        TenantId = tenant, InvoiceId = id, ActorId = actor, IsApproval = approve,
                        Revision = invoice.ConcurrencyVersion, PolicyVersion = policy.Version,
                        TotalIncludingTax = invoice.TotalIncludingTax, OccurredAtUtc = DateTimeOffset.UtcNow,
                    });
                    access.Audit(http, approve ? "invoice.approval.approve" : "invoice.approval.submit", "success", id,
                        newValue: System.Text.Json.JsonSerializer.Serialize(new
                        {
                            revision = invoice.ConcurrencyVersion, policyVersion = policy.Version,
                        }));
                    await db.SaveChangesAsync(ct);
                }
                return Results.Ok(await DescribeApproval(invoice, actor, effective, availability!, ct));
            });

    private async Task<ApprovalView> DescribeApproval(Invoice invoice, Guid actor, HashSet<string> effective,
        FeatureAvailability availability, CancellationToken ct)
    {
        var policy = ApprovalPolicyFor(availability);
        var draft = invoice.Status == InvoiceStatus.Draft;
        var required = draft && policy is not null && invoice.TotalIncludingTax >= policy.Threshold;
        var current = required ? await CurrentEvents(invoice, policy!).ToArrayAsync(ct) : [];
        var submit = current.SingleOrDefault(row => !row.IsApproval);
        var approved = current.Any(row => row.IsApproval);
        var canValidate = effective.Contains(InvoicePolicy.Validate) && availability.Allows(InvoicePolicy.Validate, InvoicePolicy.Feature);
        var latest = await Events(invoice)
            .OrderByDescending(row => row.OccurredAtUtc).ThenByDescending(row => row.IsApproval)
            .Select(row => new ApprovalHistory(row.Revision, row.IsApproval, row.OccurredAtUtc))
            .FirstOrDefaultAsync(ct);
        return new ApprovalView(invoice.ConcurrencyVersion, policy?.Version,
            policy is null ? null : InvoiceCalculator.Format(policy.Threshold, 2), required,
            !draft ? "Validated" : approved ? "Approved" : submit is not null ? "Pending" : required ? "Required" : "NotRequired",
            required && submit is null && canValidate,
            required && !approved && submit is not null && submit.ActorId != actor && effective.Contains(InvoiceApproval.Permission),
            draft && canValidate && (!required || approved), latest);
    }
}
