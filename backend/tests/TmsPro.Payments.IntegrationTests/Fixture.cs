using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace TmsPro.Payments.IntegrationTests;

public sealed partial class PaymentTests : IAsyncLifetime
{
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private readonly NpgsqlDataSource runtime = Source("runtime");
    private readonly NpgsqlDataSource migration = Source("migration");
    private readonly List<HttpClient> clients = [];
    private HttpClient admin = null!;
    private HttpClient platform = null!;
    private Guid actor;

    private static string Env(string key) => Environment.GetEnvironmentVariable(key) ?? throw new InvalidOperationException(key);
    private static string Key() => Guid.NewGuid().ToString("N");
    private static Guid Id(JsonElement value) => value.GetProperty("id").GetGuid();
    private static string PathFor(Guid invoice) => $"invoices/{invoice}/payments";
    private static object Body(string amount = "10000", string currency = "MAD", string date = "2026-04-15",
        string method = "BankTransfer", string? reference = null, string? notes = null) =>
        new { amount, currency, paymentDate = date, paymentMethod = method, externalReference = reference, notes };

    private async Task<HttpClient> Login(string user, string? customPassword = null)
    {
        var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("http://p5a-api:8080/api/v1/"),
            Timeout = TimeSpan.FromSeconds(20),
        };
        clients.Add(client);
        client.DefaultRequestHeaders.Host = "127.0.0.1";
        var password = customPassword ?? Env($"POC_SEED_{user.ToUpperInvariant().Replace('-', '_')}_PASSWORD");
        await Call(client, "auth/login", 204, new { email = $"{user}@example.test", password });
        return client;
    }

    private static async Task<HttpResponseMessage> Send(HttpClient client, string path, object? body = null,
        string? key = null, HttpMethod? method = null, bool csrf = true, bool discard = false)
    {
        using var request = new HttpRequestMessage(method ?? (body == null ? HttpMethod.Get : HttpMethod.Post), path);
        if (body != null) request.Content = JsonContent.Create(body);
        if (key != null) request.Headers.Add("Idempotency-Key", key);
        if (csrf && request.Method != HttpMethod.Get)
        {
            var token = await client.GetFromJsonAsync<JsonElement>("auth/csrf");
            request.Headers.Add("X-CSRF-TOKEN", token.GetProperty("token").GetString());
        }
        return await client.SendAsync(request, discard ? HttpCompletionOption.ResponseHeadersRead : HttpCompletionOption.ResponseContentRead);
    }

    private static async Task<JsonElement> Call(HttpClient client, string path, int status = 200,
        object? body = null, string? key = null, HttpMethod? method = null, bool csrf = true)
    {
        using var response = await Send(client, path, body, key, method, csrf);
        Assert.True(status == (int)response.StatusCode, $"{path}: expected {status}, got {(int)response.StatusCode}");
        if (status == 204) return default;
        if (status >= 400) Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private async Task Grant(Guid tenant, string feature, bool enabled)
    {
        var path = $"admin/tenants/{tenant}/features";
        var current = (await Call(platform, path)).EnumerateArray().Single(f =>
            f.GetProperty("definition").GetProperty("code").GetString() == feature);
        if (current.GetProperty("configured").GetBoolean() != enabled)
            await Call(platform, $"{path}/{feature}", 200, new { enabled, version = current.GetProperty("version").GetInt64() }, method: HttpMethod.Put);
    }

    private async Task Enable(Guid tenant)
    {
        foreach (var code in new[] { "INVOICING", "PAYMENTS", "PARTIAL_PAYMENTS" }) await Grant(tenant, code, true);
    }

    private static async Task<Guid> Invoice(HttpClient client, bool draft = false, string total = "10000",
        string date = "2026-04-15")
    {
        var customer = await Call(client, "clients", 201, new { reference = Key(), companyName = "Fictional PY" });
        var row = await Call(client, "invoices", 201, new
        {
            customerId = Id(customer), invoiceDate = date, currency = "MAD",
            lines = new[] { new { description = "Service", quantity = "1", unitPriceExcludingTax = total, taxRate = "0" } },
        }, Key());
        if (!draft) await Call(client, $"invoices/{Id(row)}/validate", 200, new { concurrencyVersion = 1 }, Key());
        return Id(row);
    }

    private Task<JsonElement> Pay(Guid invoice, string amount = "10000", string? key = null, HttpClient? user = null) =>
        Call(user ?? admin, PathFor(invoice), 201, Body(amount), key ?? Key());

    private static NpgsqlDataSource Source(string role, int pool = 4) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
        {
            Host = "postgres", Database = "tmspro_poc01_p5a_test", Username = $"tmspro_poc_{role}",
            Password = Env($"POC_DB_{role.ToUpperInvariant()}_PASSWORD"), SslMode = SslMode.Disable, MaxPoolSize = pool,
        }.ConnectionString);

    private async Task<object?> Sql(NpgsqlDataSource source, Guid? tenant, string sql, params object[] parameters)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        if (tenant.HasValue)
        {
            await using var scope = new NpgsqlCommand("SELECT set_config('app.tenant_id',$1,true),set_config('app.actor_id',$2,true)", connection, tx);
            scope.Parameters.Add(new NpgsqlParameter { Value = tenant.Value.ToString() });
            scope.Parameters.Add(new NpgsqlParameter { Value = actor.ToString() });
            await scope.ExecuteNonQueryAsync();
        }
        await using var command = new NpgsqlCommand(sql, connection, tx);
        foreach (var parameter in parameters) command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        var result = await command.ExecuteScalarAsync();
        await tx.CommitAsync();
        return result;
    }

    private async Task Stored(Guid invoice, int count, decimal total, Guid? tenant = null)
    {
        var scope = tenant ?? A;
        Assert.Equal((long)count, await Sql(runtime, scope, """SELECT count(*) FROM tmspro.payments WHERE "InvoiceId"=$1""", invoice));
        Assert.Equal(total, await Sql(runtime, scope, """SELECT coalesce(sum("Amount"),0) FROM tmspro.payments WHERE "InvoiceId"=$1""", invoice));
        Assert.Equal((long)count, await Sql(runtime, scope, """
            SELECT count(*) FROM tmspro.payment_idempotency r JOIN tmspro.payments p
            ON p."TenantId"=r."TenantId" AND p."Id"=r."PaymentId" AND p."CreatedByUserId"=r."ActorId"
            WHERE p."InvoiceId"=$1
            """, invoice));
        Assert.Equal((long)count, await Sql(migration, scope, """
            SELECT count(*) FROM tmspro.audit_log WHERE "TenantId"=$1 AND "Action"='payment.create'
            AND "Outcome"='success' AND "NewValue"->>'invoiceId'=$2
            """, scope, invoice.ToString()));
    }

    private async Task Summary(Guid invoice, string paid, string due, string status, string total = "10000.00")
    {
        var data = await Call(admin, $"invoices/{invoice}/payment-summary");
        Assert.Equal(invoice, data.GetProperty("invoiceId").GetGuid());
        Assert.Equal("MAD", data.GetProperty("currency").GetString());
        Assert.Equal(total, data.GetProperty("invoiceTotal").GetString());
        Assert.Equal(paid, data.GetProperty("totalPaid").GetString());
        Assert.Equal(due, data.GetProperty("outstandingBalance").GetString());
        Assert.Equal(status, data.GetProperty("paymentStatus").GetString());
    }

    public Task InitializeAsync() => Task.CompletedTask;

    public async Task DisposeAsync()
    {
        foreach (var client in clients) client.Dispose();
        await runtime.DisposeAsync();
        await migration.DisposeAsync();
    }
}
