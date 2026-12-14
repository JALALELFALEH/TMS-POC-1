using System.ComponentModel.DataAnnotations;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using TmsPro.Api.Access;
using TmsPro.Infrastructure.Access;
using TmsPro.Modules.Customers;
using static TmsPro.Infrastructure.Access.AccessPermissions;

namespace TmsPro.Api.Customers;

internal static class CustomerEndpoints
{
    private const int MaxPage = 10_000;
    private const int MaxPageSize = 100;
    private static readonly EmailAddressAttribute EmailAddress = new();

    internal static void MapCustomerEndpoints(this WebApplication app)
    {
        var routes = app.MapGroup("/api/v1/clients").WithTags("Customers");
        Secure(routes.MapGet("", List), ClientsRead).Produces<CustomerPage>();
        Secure(routes.MapPost("", Create), ClientsCreate).Produces<CustomerView>(201);
        Secure(routes.MapGet("/{id:guid}", Detail), ClientsRead).Produces<CustomerView>();
        Secure(routes.MapPatch("/{id:guid}", Update), ClientsUpdate).Produces<CustomerView>();
        Secure(routes.MapPost("/{id:guid}/activate", (Guid id, CustomerVersion input, HttpContext http,
            AccessDb db, AccessRequests access) => SetActive(id, input, http, db, access, true)), ClientsActivate)
            .Produces<CustomerView>();
        Secure(routes.MapPost("/{id:guid}/deactivate", (Guid id, CustomerVersion input, HttpContext http,
            AccessDb db, AccessRequests access) => SetActive(id, input, http, db, access, false)), ClientsDeactivate)
            .Produces<CustomerView>();
    }

    private static RouteHandlerBuilder Secure(RouteHandlerBuilder route, string permission) =>
        route.RequireAuthorization(permission).Produces(401).Produces(403)
            .ProducesProblem(400).ProducesProblem(404).ProducesProblem(409);

    private static Task<IResult> List(HttpContext http, AccessDb db, AccessRequests access,
        int page = 1, int pageSize = 25, string? search = null, bool? active = null, string? sort = null) =>
        InCustomerScope(http, db, access, ClientsRead, false, async (_, ct) =>
        {
            if (page is < 1 or > MaxPage || pageSize is < 1 or > MaxPageSize)
                throw new AccessProblem(400, "Page must be 1–10000 and pageSize must be 1–100.");

            var query = db.Clients.AsNoTracking();
            if (active.HasValue)
                query = query.Where(row => row.IsActive == active.Value);
            search = Optional(search, 160, "Search");
            if (search is not null)
            {
                var pattern = "%" + search.Replace(@"\", @"\\").Replace("%", @"\%").Replace("_", @"\_") + "%";
                query = query.Where(row => EF.Functions.ILike(row.Reference, pattern, @"\") ||
                                           EF.Functions.ILike(row.CompanyName, pattern, @"\"));
            }

            var ordered = sort switch
            {
                null or "reference" => query.OrderBy(row => row.Reference),
                "-reference" => query.OrderByDescending(row => row.Reference),
                "companyName" => query.OrderBy(row => row.CompanyName),
                "-companyName" => query.OrderByDescending(row => row.CompanyName),
                _ => throw new AccessProblem(400, "Unsupported sort."),
            };
            var rows = await ordered.ThenBy(row => row.Id)
                .Skip((page - 1) * pageSize).Take(pageSize + 1).ToArrayAsync(ct);
            return Results.Ok(new CustomerPage(page, pageSize, rows.Length > pageSize,
                rows.Take(pageSize).Select(CustomerView.From).ToArray()));
        });

    private static Task<IResult> Create(CreateCustomer input, HttpContext http, AccessDb db, AccessRequests access) =>
        InCustomerScope(http, db, access, ClientsCreate, true, async (tenant, ct) =>
        {
            var now = DateTimeOffset.UtcNow;
            var row = new Customer
            {
                TenantId = tenant, Id = Guid.NewGuid(), Reference = NormalizeReference(input.Reference),
                CompanyName = Required(input.CompanyName, Customer.CompanyNameLimit, "Company name"),
                Email = ValidateEmail(input.Email),
                Phone = Optional(input.Phone, Customer.PhoneLimit, "Phone"),
                BillingAddress = Optional(input.BillingAddress, Customer.BillingAddressLimit, "Billing address", true),
                TaxIdentifier = Optional(input.TaxIdentifier, Customer.TaxIdentifierLimit, "Tax identifier"),
                CreatedAtUtc = now, UpdatedAtUtc = now,
            };
            db.Clients.Add(row);
            access.Audit(http, "client.create", "success", row.Id);
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/clients/{row.Id}", CustomerView.From(row));
        });

    private static Task<IResult> Detail(Guid id, HttpContext http, AccessDb db, AccessRequests access) =>
        InCustomerScope(http, db, access, ClientsRead, false, async (_, ct) =>
            Results.Ok(CustomerView.From(await Find(db.Clients.AsNoTracking(), id, ct))));

    private static Task<IResult> Update(Guid id, PatchCustomer input, HttpContext http, AccessDb db, AccessRequests access) =>
        InCustomerScope(http, db, access, ClientsUpdate, true, async (_, ct) =>
        {
            var row = await Find(db.Clients, id, ct);
            CheckVersion(row, input.ConcurrencyVersion);
            if (input.Supplied.Count == 0)
                throw new AccessProblem(400, "Supply at least one editable customer field.");
            if (input.Supplied.Contains(nameof(input.Reference))) row.Reference = NormalizeReference(input.Reference);
            if (input.Supplied.Contains(nameof(input.CompanyName)))
                row.CompanyName = Required(input.CompanyName, Customer.CompanyNameLimit, "Company name");
            if (input.Supplied.Contains(nameof(input.Email))) row.Email = ValidateEmail(input.Email);
            if (input.Supplied.Contains(nameof(input.Phone))) row.Phone = Optional(input.Phone, Customer.PhoneLimit, "Phone");
            if (input.Supplied.Contains(nameof(input.BillingAddress)))
                row.BillingAddress = Optional(input.BillingAddress, Customer.BillingAddressLimit, "Billing address", true);
            if (input.Supplied.Contains(nameof(input.TaxIdentifier)))
                row.TaxIdentifier = Optional(input.TaxIdentifier, Customer.TaxIdentifierLimit, "Tax identifier");
            return await SaveChange(row, "client.update", http, db, access, ct);
        });

    private static Task<IResult> SetActive(Guid id, CustomerVersion input, HttpContext http, AccessDb db,
        AccessRequests access, bool active) =>
        InCustomerScope(http, db, access, active ? ClientsActivate : ClientsDeactivate, true, async (_, ct) =>
        {
            var row = await Find(db.Clients, id, ct);
            CheckVersion(row, input.ConcurrencyVersion);
            if (row.IsActive == active) return Results.Ok(CustomerView.From(row));
            row.IsActive = active;
            return await SaveChange(row, active ? "client.activate" : "client.deactivate", http, db, access, ct);
        });

    private static Task<IResult> InCustomerScope(HttpContext http, AccessDb db, AccessRequests access,
        string permission, bool write, Func<Guid, CancellationToken, Task<IResult>> work) =>
        access.InTenant(http, permission, write, async (_, tenant, _, ct) =>
        {
            db.CustomerTenantId = tenant;
            try { return await work(tenant, ct); }
            finally { db.CustomerTenantId = null; }
        });

    private static async Task<Customer> Find(IQueryable<Customer> query, Guid id, CancellationToken ct) =>
        await query.SingleOrDefaultAsync(row => row.Id == id, ct) ?? throw new AccessProblem(404, "Customer not found.");

    private static void CheckVersion(Customer row, long? expected)
    {
        if (expected is null or < 1 or > Customer.MaximumVersion)
            throw new AccessProblem(400, "A valid concurrencyVersion is required.");
        if (row.ConcurrencyVersion != expected)
            throw new AccessProblem(409, "The customer has changed.");
    }

    private static async Task<IResult> SaveChange(Customer row, string action, HttpContext http, AccessDb db,
        AccessRequests access, CancellationToken ct)
    {
        if (row.ConcurrencyVersion >= Customer.MaximumVersion)
            throw new AccessProblem(409, "The customer version cannot be incremented.");
        row.ConcurrencyVersion++;
        row.UpdatedAtUtc = DateTimeOffset.UtcNow;
        access.Audit(http, action, "success", row.Id);
        await db.SaveChangesAsync(ct);
        return Results.Ok(CustomerView.From(row));
    }

    private static string NormalizeReference(string? text)
    {
        var value = Required(text, Customer.ReferenceLimit, "Reference");
        if (!char.IsAsciiLetterOrDigit(value[0]) ||
            value.Any(c => !char.IsAsciiLetterOrDigit(c) && c is not ('.' or '_' or '-')))
            throw new AccessProblem(400, "Use ASCII letters, digits, dots, underscores or hyphens in a reference; start with a letter or digit.");
        return value.ToUpperInvariant();
    }

    private static string? ValidateEmail(string? text)
    {
        var value = Optional(text, Customer.EmailLimit, "Email");
        return value is null || EmailAddress.IsValid(value) && !value.Any(char.IsWhiteSpace)
            ? value : throw new AccessProblem(400, "Invalid email.");
    }

    private static string Required(string? text, int limit, string name) =>
        Optional(text, limit, name) ?? throw new AccessProblem(400, $"{name} is required.");

    private static string? Optional(string? text, int limit, string name, bool multiline = false)
    {
        if (text is null) return null;
        if (text.Any(c => char.IsControl(c) && !(multiline && c is '\r' or '\n' or '\t')))
            throw new AccessProblem(400, $"{name} contains unsupported characters.");
        var value = text.Trim();
        if (value.Length > limit) throw new AccessProblem(400, $"{name} is too long.");
        return value.Length == 0 ? null : value;
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CreateCustomer(string? Reference, string? CompanyName, string? Email, string? Phone,
        string? BillingAddress, string? TaxIdentifier);

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed class PatchCustomer
    {
        internal HashSet<string> Supplied { get; } = [];
        public long? ConcurrencyVersion { get; init; }
        public string? Reference { get; init { field = value; Supplied.Add(nameof(Reference)); } }
        public string? CompanyName { get; init { field = value; Supplied.Add(nameof(CompanyName)); } }
        public string? Email { get; init { field = value; Supplied.Add(nameof(Email)); } }
        public string? Phone { get; init { field = value; Supplied.Add(nameof(Phone)); } }
        public string? BillingAddress { get; init { field = value; Supplied.Add(nameof(BillingAddress)); } }
        public string? TaxIdentifier { get; init { field = value; Supplied.Add(nameof(TaxIdentifier)); } }
    }

    [JsonUnmappedMemberHandling(JsonUnmappedMemberHandling.Disallow)]
    internal sealed record CustomerVersion(long? ConcurrencyVersion);

    internal sealed record CustomerPage(int Page, int PageSize, bool HasMore, CustomerView[] Items);
    internal sealed record CustomerView(Guid Id, Guid TenantId, string Reference, string CompanyName, string? Email,
        string? Phone, string? BillingAddress, string? TaxIdentifier, bool IsActive, DateTimeOffset CreatedAtUtc,
        DateTimeOffset UpdatedAtUtc, long ConcurrencyVersion)
    {
        internal static CustomerView From(Customer row) => new(row.Id, row.TenantId, row.Reference, row.CompanyName,
            row.Email, row.Phone, row.BillingAddress, row.TaxIdentifier, row.IsActive, row.CreatedAtUtc, row.UpdatedAtUtc,
            row.ConcurrencyVersion);
    }
}
