using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Npgsql;
using TmsPro.Modules.FeatureManagement;
using Xunit;

namespace TmsPro.FeatureManagement.IntegrationTests;

public sealed class FeatureTests : IAsyncDisposable
{
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private const string TestFeature = FeatureAvailability.PocFeature;
    private const string Permission = FeatureAvailability.PocPermission;
    private const string Action = "/tenant/configurable-action";
    private readonly NpgsqlDataSource migration = Source("migration");
    private readonly NpgsqlDataSource runtime = Source("runtime");
    private readonly List<Browser> clients = [];

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)] [InlineData(12)]
    [InlineData(13)] [InlineData(14)] [InlineData(15)] [InlineData(16)] [InlineData(17)] [InlineData(18)]
    [InlineData(19)] [InlineData(20)] [InlineData(21)] [InlineData(22)] [InlineData(23)] [InlineData(24)]
    [InlineData(25)] [InlineData(26)] [InlineData(27)] [InlineData(28)] [InlineData(29)] [InlineData(30)]
    [InlineData(31)] [InlineData(32)] [InlineData(33)]
    public async Task FM(int id)
    {
        switch (id)
        {
            case 1:
                var platform = await Platform();
                var companies = await platform.Get("/admin/tenants?search=Entreprise");
                Assert.Contains(companies.EnumerateArray(), item => item.GetProperty("id").GetGuid() == A);
                Assert.Contains(companies.EnumerateArray(), item => item.GetProperty("id").GetGuid() == B);
                var dashboard = await platform.Get("/admin/dashboard");
                Assert.Equal(dashboard.GetProperty("totalCompanies").GetInt32(),
                    dashboard.GetProperty("activeCompanies").GetInt32() + dashboard.GetProperty("inactiveCompanies").GetInt32());
                var codes = (await platform.Get("/admin/features")).EnumerateArray()
                    .Select(item => item.GetProperty("code").GetString()).OrderBy(code => code, StringComparer.Ordinal);
                Assert.Equal(new[] { "INVOICE_APPROVAL", "INVOICING", "PARTIAL_PAYMENTS", "PAYMENTS", TestFeature }, codes);
                break;
            case 2:
                Equal(403, await (await AdminA()).Send("/admin/tenants"));
                break;
            case 3:
                var operatorClient = await Platform();
                var name = "Fixture " + Guid.NewGuid().ToString("N");
                var code = Guid.NewGuid().ToString("N").ToUpperInvariant();
                using (var created = await operatorClient.Send("/admin/tenants", HttpMethod.Post,
                    new { code, name, initialAdminEmail = "employee-b@example.test" }))
                {
                    Equal(201, created);
                    var tenant = (await Json(created)).GetProperty("id").GetGuid();
                    Assert.Equal(name, (await operatorClient.Get($"/admin/tenants/{tenant}")).GetProperty("name").GetString());
                    var employee = await Login("employee-b", "EMPLOYEE_B");
                    Equal(204, await employee.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = tenant }));
                    Equal(200, await employee.Send("/users"));
                    Equal(200, await operatorClient.Send($"/admin/tenants/{tenant}", HttpMethod.Patch, new { code, name = name + " updated" }));
                    Assert.Equal(name + " updated", (await operatorClient.Get($"/admin/tenants/{tenant}")).GetProperty("name").GetString());
                }
                break;
            case 4:
            case 5:
                var profile = await AdminA();
                var control = await Platform();
                Equal(200, await profile.Send("/tenant/profile"));
                Equal(200, await control.Send($"/admin/tenants/{A}/deactivate", HttpMethod.Post));
                try
                {
                    Equal(403, await profile.Send("/tenant/profile"));
                    if (id == 5)
                    {
                        Equal(200, await control.Send($"/admin/tenants/{A}/activate", HttpMethod.Post));
                        Equal(200, await profile.Send("/tenant/profile"));
                    }
                }
                finally { Equal(200, await control.Send($"/admin/tenants/{A}/activate", HttpMethod.Post)); }
                break;
            case 6:
                await Grant(await Platform(), A, true);
                Assert.True((await Own(await Accountant())).GetProperty("effective").GetBoolean());
                break;
            case 7:
                var separate = await Platform();
                await Grant(separate, A, true);
                await Grant(separate, B, false);
                Assert.False((await Own(await Login("admin-b", "ADMIN_B"))).GetProperty("effective").GetBoolean());
                // A fresh company has no row for this feature, independent of earlier tests.
                var fresh = await NewCompany(separate);
                var b = await Login("employee-b", "EMPLOYEE_B");
                Equal(204, await b.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = fresh }));
                Assert.False((await Own(b)).GetProperty("effective").GetBoolean());
                Assert.Equal(0L, await Sql(migration, """SELECT count(*) FROM tmspro.tenant_features WHERE "TenantId"=$1""", fresh));
                break;
            case 8:
                var revoker = await Platform();
                await Grant(revoker, A, true);
                var live = await Accountant();
                Equal(201, await Execute(live, 1));
                await Grant(revoker, A, false);
                Assert.Equal(200, (int)(await live.Send("/auth/me")).StatusCode);
                Equal(403, await Execute(live, 1));
                break;
            case 9:
                await Grant(await Platform(), A, false);
                var assigned = await Accountant();
                Assert.Contains((await assigned.Get("/auth/me")).GetProperty("permissions").EnumerateArray(), row => row.GetString() == Permission);
                Equal(403, await Execute(assigned, 1));
                break;
            case 10:
                await Grant(await Platform(), B, true);
                var limited = await Login("employee-b", "EMPLOYEE_B");
                Equal(204, await limited.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = B }));
                Assert.True((await Own(limited)).GetProperty("effective").GetBoolean());
                Equal(403, await Execute(limited, 1));
                break;
            case 11:
                var featureAdmin = await Platform();
                await Grant(featureAdmin, A, true);
                await Limit(featureAdmin, A, 3);
                var active = await Accountant();
                Equal(201, await Execute(active, 2));
                Equal(201, await Execute(active, 3));
                Equal(400, await Execute(active, 4));
                break;
            case 12:
                await Grant(await Platform(), A, false);
                Equal(401, await New().Send(Action, HttpMethod.Post, new { quantity = 1 }, csrf: false));
                var caller = await Accountant();
                Equal(403, await caller.Send(Action, HttpMethod.Post, new { quantity = 1 }, spoof: true));
                break;
            case 13:
                Equal(403, await (await AdminA()).Send($"/admin/tenants/{A}/features/{TestFeature}", HttpMethod.Put,
                    new { enabled = true, version = 0 }));
                break;
            case 14:
                await Grant(await Platform(), B, true);
                var adminA = await AdminA();
                Equal(403, await adminA.Send($"/admin/tenants/{B}/features"));
                Equal(403, await adminA.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = B }));
                await using (var connection = await runtime.OpenConnectionAsync())
                await using (var transaction = await connection.BeginTransactionAsync())
                {
                    await using var command = new NpgsqlCommand("""
                        SELECT set_config('app.tenant_id',$1,true);
                        """, connection, transaction);
                    command.Parameters.Add(new NpgsqlParameter { Value = A.ToString("D") });
                    await command.ExecuteNonQueryAsync();
                    command.Parameters.Clear();
                    command.CommandText = """SELECT count(*) FROM tmspro.tenant_features WHERE "TenantId"=$1""";
                    command.Parameters.Add(new NpgsqlParameter { Value = B });
                    Assert.Equal(0L, await command.ExecuteScalarAsync());
                }
                break;
            case 15:
            case 16:
                var dependencies = await Platform();
                await Grant(dependencies, A, true, "INVOICING");
                await Grant(dependencies, A, true, "PAYMENTS");
                await Grant(dependencies, A, true, "PARTIAL_PAYMENTS");
                await Grant(dependencies, A, false, "INVOICING");
                var blocked = await Feature(dependencies, A, "PAYMENTS");
                Assert.True(blocked.GetProperty("configured").GetBoolean());
                Assert.False(blocked.GetProperty("effective").GetBoolean());
                Assert.Equal("INVOICING", blocked.GetProperty("blockedBy")[0].GetString());
                Assert.False((await Feature(dependencies, A, "PARTIAL_PAYMENTS")).GetProperty("effective").GetBoolean());
                if (id == 16)
                {
                    await Grant(dependencies, A, true, "INVOICING");
                    Assert.True((await Feature(dependencies, A, "PARTIAL_PAYMENTS")).GetProperty("effective").GetBoolean());
                    Equal(204, await dependencies.Send("/admin/features/INVOICING", HttpMethod.Patch, new { isActive = false }));
                    try
                    {
                        Assert.False((await Feature(dependencies, A, "PAYMENTS")).GetProperty("effective").GetBoolean());
                    }
                    finally
                    {
                        Equal(204, await dependencies.Send("/admin/features/INVOICING", HttpMethod.Patch, new { isActive = true }));
                    }
                    Assert.True((await Feature(dependencies, A, "PARTIAL_PAYMENTS")).GetProperty("effective").GetBoolean());
                }
                break;
            case 17:
                var invoice = Guid.Parse("40000000-0000-4000-8000-000000000001");
                var payment = Guid.Parse("40000000-0000-4000-8000-000000000002");
                await SqlDenied("23514", """INSERT INTO tmspro.feature_dependencies ("FeatureId","RequiredFeatureId") VALUES ($1,$2)""", invoice, payment);
                await SqlDenied("23514", """INSERT INTO tmspro.feature_dependencies ("FeatureId","RequiredFeatureId") VALUES ($1,$2)""", invoice, invoice);
                await SqlDenied("23503", """INSERT INTO tmspro.feature_dependencies ("FeatureId","RequiredFeatureId") VALUES ($1,$2)""", invoice, Guid.NewGuid());
                break;
            case 18:
                var invalid = await Platform();
                await Grant(invalid, A, true);
                var invalidVersion = Version(await Feature(invalid, A));
                foreach (var payload in new object[]
                {
                    new { version = invalidVersion, schemaVersion = 1, limit = 0 },
                    new { version = invalidVersion, schemaVersion = 1, limit = 10001 },
                    new { version = invalidVersion, schemaVersion = 2, limit = 1 },
                    new { version = invalidVersion, schemaVersion = 1 },
                    new { version = invalidVersion, schemaVersion = 1, limit = 9, unexpected = true },
                })
                    Equal(400, await invalid.Send(ConfigPath(A), HttpMethod.Put, payload));
                Assert.Equal(invalidVersion, Version(await Feature(invalid, A)));
                break;
            case 19:
            case 23:
                var independent = await Platform();
                await Grant(independent, A, true);
                await Grant(independent, B, true);
                await Limit(independent, A, 3);
                await Limit(independent, B, 7);
                var first = await Accountant();
                var second = await Login("admin-b", "ADMIN_B");
                if (id == 19)
                {
                    Equal(400, await Execute(first, 4));
                    Equal(201, await Execute(second, 4));
                    Equal(201, await Execute(second, 7));
                    Equal(400, await Execute(second, 8));
                }
                else
                {
                    await Task.WhenAll(Enumerable.Range(0, 16).SelectMany(_ =>
                        new[] { AssertLimit(first, 3), AssertLimit(second, 7) }));
                }
                break;
            case 20:
                await Grant(await Platform(), A, false);
                var delegator = await AdminA();
                var role = (await delegator.Expect("/roles", HttpMethod.Post,
                    new { name = "FM custom " + Guid.NewGuid().ToString("N") }, 201)).GetProperty("id").GetGuid();
                Equal(403, await delegator.Send($"/roles/{role}/permissions", HttpMethod.Put, new { permissions = new[] { Permission } }));
                Assert.DoesNotContain((await delegator.Get("/permissions")).EnumerateArray(), row => row.GetString() == Permission);
                Assert.Equal(0L, await Sql(migration,
                    """SELECT count(*) FROM tmspro.role_permissions WHERE "RoleId"=$1 AND "PermissionCode"=$2""", role, Permission));
                break;
            case 21:
            case 22:
                var restore = await Platform();
                var user = await Accountant();
                await Grant(restore, A, true);
                Equal(201, await Execute(user, 1));
                await Grant(restore, A, false);
                Equal(403, await Execute(user, 1));
                Assert.Contains((await user.Get("/auth/me")).GetProperty("permissions").EnumerateArray(), row => row.GetString() == Permission);
                if (id == 22)
                {
                    await Grant(restore, A, true);
                    Equal(201, await Execute(user, 1));
                }
                break;
            case 24:
                var editor = await Platform();
                await Grant(editor, A, true);
                var competing = await Platform();
                var version = Version(await Feature(editor, A));
                var outcomes = await Task.WhenAll(
                    editor.Send(ConfigPath(A), HttpMethod.Put, new { version, schemaVersion = 1, limit = 41 }),
                    competing.Send(ConfigPath(A), HttpMethod.Put, new { version, schemaVersion = 1, limit = 42 }));
                Assert.Equal(new[] { 200, 409 }, outcomes.Select(response => (int)response.StatusCode).Order());
                var current = await Feature(editor, A);
                Assert.Equal(version + 1, Version(current));
                Assert.Contains(current.GetProperty("configuration").GetProperty("limit").GetInt32(), new[] { 41, 42 });
                break;
            case 25:
                var historian = await Platform();
                await Grant(historian, A, true);
                await Limit(historian, A, 123);
                var entry = (await historian.Get($"/admin/tenants/{A}/configuration-history")).EnumerateArray()
                    .First(row => row.GetProperty("action").GetString() == "commercial.feature.configuration");
                Assert.Equal(TestFeature, entry.GetProperty("featureCode").GetString());
                Assert.Equal(A, entry.GetProperty("tenantId").GetGuid());
                Assert.Equal("success", entry.GetProperty("outcome").GetString());
                Assert.False(string.IsNullOrEmpty(entry.GetProperty("correlationId").GetString()));
                Assert.False(string.IsNullOrEmpty(entry.GetProperty("previousValue").GetString()));
                using (var changed = JsonDocument.Parse(entry.GetProperty("newValue").GetString()!))
                    Assert.Equal(123, changed.RootElement.GetProperty("configuration").GetProperty("limit").GetInt32());
                var erase = await Assert.ThrowsAsync<PostgresException>(() => Sql(runtime, "DELETE FROM tmspro.audit_log"));
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, erase.SqlState);
                break;
            case 26:
                var rollback = await Platform();
                await Grant(rollback, A, true);
                await Limit(rollback, A, 21);
                var original = await Feature(rollback, A);
                await Sql(migration, """
                    ALTER TABLE tmspro.audit_log ADD CONSTRAINT fm_test_reject_audit
                    CHECK ("NewValue"->'configuration'->>'limit' IS DISTINCT FROM '9876') NOT VALID
                    """);
                try
                {
                    Equal(500, await rollback.Send(ConfigPath(A), HttpMethod.Put,
                        new { version = Version(original), schemaVersion = 1, limit = 9876 }));
                    var unchanged = await Feature(rollback, A);
                    Assert.Equal(Version(original), Version(unchanged));
                    Assert.Equal(21, unchanged.GetProperty("configuration").GetProperty("limit").GetInt32());
                    Assert.Equal(0L, await Sql(migration,
                        """SELECT count(*) FROM tmspro.audit_log WHERE "NewValue"->'configuration'->>'limit'='9876'"""));
                }
                finally { await Sql(migration, "ALTER TABLE tmspro.audit_log DROP CONSTRAINT fm_test_reject_audit"); }
                break;
            case 27:
                var preservation = await Platform();
                await Grant(preservation, A, true);
                await Limit(preservation, A, 8);
                var writer = await Accountant();
                var createdRecord = await writer.Expect(Action, HttpMethod.Post, new { quantity = 1 }, 201);
                await Grant(preservation, A, false);
                Equal(200, await writer.Send($"/isolation-records/{createdRecord.GetProperty("id").GetGuid()}"));
                Assert.Equal(8, (await Feature(preservation, A)).GetProperty("configuration").GetProperty("limit").GetInt32());
                break;
            case 28:
                var definitions = await Platform();
                Equal(404, await definitions.Send("/admin/features/UNKNOWN"));
                await Grant(definitions, A, true);
                var afterDisable = await Accountant();
                Equal(204, await definitions.Send($"/admin/features/{TestFeature}", HttpMethod.Patch, new { isActive = false }));
                try { Equal(403, await Execute(afterDisable, 1)); }
                finally { Equal(204, await definitions.Send($"/admin/features/{TestFeature}", HttpMethod.Patch, new { isActive = true })); }
                var featureId = Guid.Parse("40000000-0000-4000-8000-000000000004");
                await Sql(migration, """DELETE FROM tmspro.feature_permissions WHERE "FeatureId"=$1 AND "PermissionCode"=$2""", featureId, Permission);
                try { Equal(403, await Execute(afterDisable, 1)); }
                finally
                {
                    await Sql(migration, """INSERT INTO tmspro.feature_permissions ("FeatureId","PermissionCode") VALUES ($1,$2)""",
                        featureId, Permission);
                }
                break;
            case 29:
                var unscoped = await Platform();
                Equal(403, await unscoped.Send("/isolation-records"));
                Equal(403, await unscoped.Send("/tenant/features"));
                break;
            case 30:
                var resumed = New();
                using (var response = await resumed.Send($"/admin/tenants/{B}/features", cookie: Env("POC_FM_RESTART_COOKIE")))
                {
                    Equal(200, response);
                    var persisted = (await Json(response)).EnumerateArray()
                        .Single(row => row.GetProperty("definition").GetProperty("code").GetString() == "INVOICING");
                    Assert.True(persisted.GetProperty("configured").GetBoolean());
                    Assert.Equal(long.Parse(Env("POC_FM_RESTART_VERSION")), Version(persisted));
                }
                break;
            case 31:
                Equal(404, await New("p3-production").Send(Action, HttpMethod.Post, new { quantity = 1 }, csrf: false));
                break;
            case 32:
                await Grant(await Platform(), A, false);
                Equal(200, await (await Accountant()).Send("/isolation-records"));
                Equal(200, await (await AdminA()).Send("/permissions"));
                break;
            case 33:
                using (var liveStatus = await New().Client.GetAsync("/health/live")) Equal(200, liveStatus);
                using (var readyStatus = await New().Client.GetAsync("/health/ready")) Equal(200, readyStatus);
                Equal(200, await New().Send("/system/status"));
                Equal(200, await (await AdminA()).Send("/auth/me"));
                break;
        }
    }

    private async Task<Guid> NewCompany(Browser platform)
    {
        var code = Guid.NewGuid().ToString("N");
        return (await platform.Expect("/admin/tenants", HttpMethod.Post,
            new { code, name = "Fixture company", initialAdminEmail = "employee-b@example.test" }, 201)).GetProperty("id").GetGuid();
    }

    private static async Task AssertLimit(Browser browser, int limit)
    {
        var response = await browser.Expect(Action, HttpMethod.Post, new { quantity = 1 }, 201);
        Assert.Equal(limit, response.GetProperty("limit").GetInt32());
        Assert.Equal(limit, (await Own(browser)).GetProperty("configuration").GetProperty("limit").GetInt32());
    }

    private static Task<HttpResponseMessage> Execute(Browser browser, int quantity) => browser.Send(Action, HttpMethod.Post, new { quantity });
    private static async Task Grant(Browser browser, Guid tenant, bool enabled, string code = TestFeature) =>
        Equal(200, await browser.Send($"/admin/tenants/{tenant}/features/{code}", HttpMethod.Put,
            new { enabled, version = Version(await Feature(browser, tenant, code)) }));
    private static async Task Limit(Browser browser, Guid tenant, int limit) =>
        Equal(200, await browser.Send(ConfigPath(tenant), HttpMethod.Put,
            new { version = Version(await Feature(browser, tenant)), schemaVersion = 1, limit }));
    private static string ConfigPath(Guid tenant) => $"/admin/tenants/{tenant}/features/{TestFeature}/configuration";
    private static long Version(JsonElement row) => row.GetProperty("version").GetInt64();
    private static async Task<JsonElement> Feature(Browser browser, Guid tenant, string code = TestFeature) =>
        (await browser.Get($"/admin/tenants/{tenant}/features")).EnumerateArray()
            .Single(row => row.GetProperty("definition").GetProperty("code").GetString() == code);
    private static async Task<JsonElement> Own(Browser browser) =>
        (await browser.Get("/tenant/features")).EnumerateArray().Single(row => row.GetProperty("code").GetString() == TestFeature);
    private Task<Browser> Platform() => Login("platform", "PLATFORM");
    private Task<Browser> Accountant() => Login("accountant-a", "ACCOUNTANT_A");
    private Task<Browser> AdminA() => Login("admin-a", "ADMIN_A");

    private async Task<Browser> Login(string user, string variable)
    {
        var browser = New();
        Equal(204, await browser.Send("/auth/login", HttpMethod.Post,
            new { email = $"{user}@example.test", password = Env($"POC_SEED_{variable}_PASSWORD") }));
        return browser;
    }

    private Browser New(string host = "p3-api")
    {
        var browser = new Browser(host);
        clients.Add(browser);
        return browser;
    }

    private static NpgsqlDataSource Source(string role) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
    {
        Host = "postgres", Database = "tmspro_poc01_p3_test", Username = $"tmspro_poc_{role}",
        Password = Env($"POC_DB_{role.ToUpperInvariant()}_PASSWORD"), SslMode = SslMode.Disable,
    }.ConnectionString);

    private static string Env(string name) => Environment.GetEnvironmentVariable(name)
        ?? throw new InvalidOperationException($"Supply {name} for this isolated test.");

    private static async Task<object?> Sql(NpgsqlDataSource source, string sql, params object[] values)
    {
        await using var command = source.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return await command.ExecuteScalarAsync();
    }

    private async Task SqlDenied(string state, string sql, params object[] values)
    {
        var error = await Assert.ThrowsAsync<PostgresException>(() => Sql(migration, sql, values));
        Assert.Equal(state, error.SqlState);
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();
    private static void Equal(int expected, HttpResponseMessage response) => Assert.Equal(expected, (int)response.StatusCode);

    public async ValueTask DisposeAsync()
    {
        foreach (var browser in clients) browser.Client.Dispose();
        await migration.DisposeAsync();
        await runtime.DisposeAsync();
    }

    private sealed class Browser
    {
        internal readonly HttpClient Client;

        internal Browser(string host)
        {
            Client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
            {
                BaseAddress = new Uri($"http://{host}:8080"), Timeout = TimeSpan.FromSeconds(20),
            };
            Client.DefaultRequestHeaders.Host = "127.0.0.1";
        }

        internal Task<JsonElement> Get(string path) => Expect(path, HttpMethod.Get, null, 200);

        internal async Task<JsonElement> Expect(string path, HttpMethod method, object? body, int expected)
        {
            using var response = await Send(path, method, body);
            Equal(expected, response);
            return await Json(response);
        }

        internal async Task<HttpResponseMessage> Send(string path, HttpMethod? method = null, object? body = null,
            bool csrf = true, bool spoof = false, string? cookie = null)
        {
            method ??= HttpMethod.Get;
            using var request = new HttpRequestMessage(method, $"/api/v1{path}");
            if (body is not null) request.Content = JsonContent.Create(body);
            if (cookie is not null) request.Headers.Add("Cookie", cookie);
            if (spoof)
            {
                request.Headers.Add("X-Tenant-Id", B.ToString());
                request.Headers.Add("X-Role", "PlatformSuperAdmin");
            }
            if (csrf && method != HttpMethod.Get)
            {
                using var response = await Client.GetAsync("/api/v1/auth/csrf");
                Equal(200, response);
                request.Headers.Add("X-CSRF-TOKEN", (await Json(response)).GetProperty("token").GetString()!);
            }
            return await Client.SendAsync(request);
        }
    }
}
