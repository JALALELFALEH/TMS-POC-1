using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text.Json;
using Npgsql;
using Xunit;

namespace TmsPro.Access.IntegrationTests;

public sealed class AccessTests : IAsyncDisposable
{
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private static readonly Guid AdminA = SeedId(2);
    private static readonly Guid Accountant = SeedId(3);
    private static readonly Guid AdminB = SeedId(4);
    private static readonly Guid BRole = Guid.Parse("30000000-0000-4000-8000-000000000004");
    private const string Records = "/isolation-records";
    private const string ReadRecords = "isolation_records.read";
    private readonly NpgsqlDataSource migration = Source("migration");
    private readonly NpgsqlDataSource runtime = Source("runtime");
    private readonly List<Browser> browsers = [];

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)] [InlineData(12)]
    [InlineData(13)] [InlineData(14)] [InlineData(15)] [InlineData(16)] [InlineData(17)] [InlineData(18)]
    [InlineData(19)] [InlineData(20)] [InlineData(21)] [InlineData(22)] [InlineData(23)] [InlineData(24)]
    [InlineData(25)] [InlineData(26)] [InlineData(27)] [InlineData(28)] [InlineData(29)] [InlineData(30)]
    [InlineData(31)] [InlineData(32)]
    public async Task AU(int id)
    {
        switch (id)
        {
            case 1:
                var login = New();
                using (var response = await login.Login("admin-a", Secret("ADMIN_A")))
                {
                    Equal(204, response);
                    var cookie = Assert.Single(response.Headers.GetValues("Set-Cookie"),
                        value => value.StartsWith("tms-poc-auth=", StringComparison.Ordinal));
                    Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
                    Assert.Contains("samesite=lax", cookie, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("; secure", cookie, StringComparison.OrdinalIgnoreCase);
                }
                Assert.Equal(A, (await login.Get("/auth/me")).GetProperty("tenant").GetProperty("id").GetGuid());
                break;
            case 2:
            case 3:
                var failed = New();
                using (var result = await failed.Login(id == 2 ? "admin-a" : Unique(), "Incorrect!123xxxxxxxx"))
                {
                    Equal(401, result);
                    Assert.Equal("Invalid email or password.", (await Json(result)).GetProperty("title").GetString());
                    Assert.DoesNotContain(result.Headers.TryGetValues("Set-Cookie", out var rows) ? rows : [],
                        value => value.StartsWith("tms-poc-auth=", StringComparison.Ordinal));
                }
                break;
            case 4:
                foreach (var endpoint in new[] { "/auth/me", "/auth/tenants", "/users", "/permissions", "/roles", Records })
                {
                    Equal(401, await New().Send(endpoint));
                }
                foreach (var (path, method) in new[]
                {
                    ("/auth/logout", HttpMethod.Post), ("/auth/select-tenant", HttpMethod.Post),
                    ("/users", HttpMethod.Post), ($"/users/{AdminA}", HttpMethod.Patch),
                    ($"/users/{AdminA}/disable", HttpMethod.Post), ("/roles", HttpMethod.Post),
                    ($"/roles/{BRole}/permissions", HttpMethod.Put), ($"/users/{AdminA}/roles", HttpMethod.Put),
                    (Records, HttpMethod.Post),
                })
                {
                    Equal(401, await New().Send(path, method, csrf: false));
                }
                break;
            case 5:
                Equal(403, await (await Login("employee-b", "EMPLOYEE_B")).Send(Records));
                break;
            case 6:
                var accountant = await Login("accountant-a", "ACCOUNTANT_A");
                Equal(200, await accountant.Send(Records));
                break;
            case 7:
                var disabled = await CreateGranted();
                var disabledSession = await LoginNew(disabled);
                var replayCookie = disabledSession.AuthCookie();
                await Sql(migration, """UPDATE tmspro.users SET "IsActive"=false WHERE "Id"=$1""", disabled.Id);
                Equal(401, await disabledSession.Send(Records, cookie: replayCookie));
                Equal(401, await New().Login(disabled.Alias, disabled.Password));
                await Sql(migration, """UPDATE tmspro.users SET "IsActive"=true WHERE "Id"=$1""", disabled.Id);
                Equal(401, await disabledSession.Send(Records, cookie: replayCookie));
                break;
            case 8:
                var beforeTenantDisable = await Login("admin-b", "ADMIN_B");
                await Sql(migration, "UPDATE tmspro.tenants SET is_active=false WHERE id=$1", B);
                try { Equal(403, await beforeTenantDisable.Send(Records)); }
                finally { await Sql(migration, "UPDATE tmspro.tenants SET is_active=true WHERE id=$1", B); }
                break;
            case 9:
                var inactive = await CreateGranted();
                Equal(204, await (await Login("admin-a", "ADMIN_A")).Send($"/users/{inactive.Id}/disable", HttpMethod.Post));
                var inactiveSession = await LoginNew(inactive);
                Assert.Empty((await inactiveSession.Get("/auth/tenants")).EnumerateArray());
                Equal(403, await inactiveSession.Send(Records));
                break;
            case 10:
                var onlyA = await Login("accountant-a", "ACCOUNTANT_A");
                Equal(403, await onlyA.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = B }));
                Assert.Single((await onlyA.Get("/auth/tenants")).EnumerateArray(), row => row.GetProperty("id").GetGuid() == A);
                break;
            case 11:
                var foreign = await CreateRecord(await Login("admin-b", "ADMIN_B"));
                var thisTenant = await Login("accountant-a", "ACCOUNTANT_A");
                Equal(404, await thisTenant.Send($"{Records}/{foreign}"));
                Assert.All((await thisTenant.Get(Records)).EnumerateArray(), row => Assert.Equal(A, row.GetProperty("tenantId").GetGuid()));
                break;
            case 12:
                Equal(404, await (await Login("admin-a", "ADMIN_A")).Send($"/users/{AdminB}", HttpMethod.Patch,
                    new { displayName = "Wrong tenant" }));
                Assert.Equal("Administrator B", await ScopedSql(migration, B,
                    """SELECT "DisplayName" FROM tmspro.memberships WHERE "UserId"=$1""", AdminB));
                break;
            case 13:
                var localMember = await CreateMember(await Login("admin-a", "ADMIN_A"));
                Equal(404, await (await Login("admin-a", "ADMIN_A")).Send($"/users/{localMember.Id}/roles",
                    HttpMethod.Put, new { roleIds = new[] { BRole } }));
                break;
            case 14:
                var admin = await Login("admin-a", "ADMIN_A");
                Equal(403, await admin.Send("/roles", HttpMethod.Post, new { name = "PlatformSuperAdmin" }));
                Equal(400, await admin.Send($"/users/{Accountant}/roles", HttpMethod.Put,
                    new { roleIds = Array.Empty<Guid>(), platformRole = "PlatformSuperAdmin" }));
                break;
            case 15:
                Equal(403, await (await Login("accountant-a", "ACCOUNTANT_A")).Send($"/users/{Accountant}/roles",
                    HttpMethod.Put, new { roleIds = new[] { Guid.Parse("30000000-0000-4000-8000-000000000002") } }));
                break;
            case 16:
                var changed = await CreateGranted();
                var afterChange = await LoginNew(changed);
                Equal(200, await afterChange.Send(Records));
                Equal(204, await (await Login("admin-a", "ADMIN_A")).Send($"/roles/{changed.Role}/permissions",
                    HttpMethod.Put, new { permissions = Array.Empty<string>() }));
                Equal(403, await afterChange.Send(Records));
                break;
            case 17:
                var revoked = await CreateGranted();
                var beforeRevoke = await LoginNew(revoked);
                Equal(200, await beforeRevoke.Send(Records));
                Equal(204, await (await Login("admin-a", "ADMIN_A")).Send($"/users/{revoked.Id}/disable", HttpMethod.Post));
                Equal(403, await beforeRevoke.Send(Records));
                break;
            case 18:
                var loggedOut = await Login("accountant-a", "ACCOUNTANT_A");
                var oldCookie = loggedOut.AuthCookie();
                Equal(204, await loggedOut.Send("/auth/logout", HttpMethod.Post));
                Equal(401, await loggedOut.Send("/auth/me", cookie: oldCookie));
                break;
            case 19:
                var expiring = await CreateGranted();
                var expired = await LoginNew(expiring);
                await Sql(migration, """UPDATE tmspro.sessions SET "ExpiresAt"=now()-interval '1 minute' WHERE "UserId"=$1""", expiring.Id);
                Equal(401, await expired.Send(Records, cookie: expired.AuthCookie()));
                break;
            case 20:
                var csrf = New();
                Equal(400, await csrf.Send("/auth/login", HttpMethod.Post, new { email = "admin-a@example.test", password = Secret("ADMIN_A") }, csrf: false));
                var authenticated = await Login("admin-a", "ADMIN_A");
                Equal(400, await authenticated.Send("/auth/logout", HttpMethod.Post, csrf: false));
                Equal(400, await authenticated.Send("/roles", HttpMethod.Post, new { name = Unique() }, invalidToken: true));
                Equal(200, await authenticated.Send("/auth/me"));
                break;
            case 21:
                var lockout = await CreateMember(await Login("admin-a", "ADMIN_A"));
                for (var attempt = 0; attempt < 5; attempt++)
                {
                    Equal(401, await New().Login(lockout.Alias, "Invalid!xxxxxxxx123"));
                }
                Equal(401, await New().Login(lockout.Alias, lockout.Password));
                Assert.True(Assert.IsType<bool>(await Sql(migration,
                    """SELECT "LockoutEnd" > now() FROM tmspro.users WHERE "Id"=$1""", lockout.Id)));
                var rate = New("p2-rate");
                var statuses = new List<int>();
                for (var i = 0; i < 7; i++)
                {
                    using var response = await rate.Login(Unique(), "Invalid!xxxxxxxx123");
                    statuses.Add((int)response.StatusCode);
                }
                Assert.Contains(429, statuses);
                break;
            case 22:
                var manipulated = await Login("employee-b", "EMPLOYEE_B");
                Equal(403, await manipulated.Send(Records, spoof: true));
                Equal(403, await manipulated.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = A }));
                break;
            case 23:
                var a = await Login("admin-a", "ADMIN_A");
                var b = await Login("admin-b", "ADMIN_B");
                await CreateRecord(a);
                await CreateRecord(b);
                await Task.WhenAll(Enumerable.Range(0, 20).SelectMany(_ => new[] { AssertOwnership(a, A), AssertOwnership(b, B) }));
                break;
            case 24:
                var platform = await Login("platform", "PLATFORM");
                Assert.Equal("PlatformSuperAdmin", (await platform.Get("/auth/me")).GetProperty("platformRole").GetString());
                Assert.Empty((await platform.Get("/auth/tenants")).EnumerateArray());
                Equal(403, await platform.Send(Records));
                break;
            case 25:
                var granted = await CreateGranted();
                var administrator = await Login("admin-a", "ADMIN_A");
                Assert.Contains((await administrator.Get("/users")).EnumerateArray(),
                    row => row.GetProperty("id").GetGuid() == granted.Id);
                Assert.Contains((await administrator.Get("/roles")).EnumerateArray(),
                    row => row.GetProperty("id").GetGuid() == granted.Role);
                Assert.Contains((await administrator.Get("/permissions")).EnumerateArray(),
                    row => row.GetString() == ReadRecords);
                Equal(200, await (await LoginNew(granted)).Send(Records));
                break;
            case 26:
                var delegation = await CreateGranted("roles.update");
                var manager = await Login("admin-a", "ADMIN_A");
                var role = await CreateRole(manager);
                var limited = await LoginNew(delegation);
                Equal(403, await limited.Send($"/roles/{role}/permissions", HttpMethod.Put, new { permissions = new[] { "users.disable" } }));
                break;
            case 27:
                Equal(409, await (await Login("admin-a", "ADMIN_A")).Send($"/users/{AdminA}/disable", HttpMethod.Post));
                Assert.Equal(true, await ScopedSql(migration, A, """SELECT "IsActive" FROM tmspro.memberships WHERE "UserId"=$1""", AdminA));
                break;
            case 28:
                var restartCookie = RequiredEnv("POC_RESTART_COOKIE");
                Equal(200, await New().Send("/auth/me", cookie: restartCookie));
                break;
            case 29:
                var audit = await Login("admin-a", "ADMIN_A");
                var created = await CreateMember(audit);
                Equal(204, await audit.Send($"/users/{created.Id}/disable", HttpMethod.Post));
                var actions = Assert.IsType<string>(await Sql(migration, """
                    SELECT string_agg("Action", ',') FROM tmspro.audit_log WHERE "ActorId"=$1 AND "TenantId"=$2
                    AND "TargetId"=$3 AND "CorrelationId" <> '' AND "Outcome"='success'
                    """, AdminA, A, created.Id));
                Assert.Contains("user.create", actions);
                Assert.Contains("membership.create", actions);
                Assert.Contains("membership.disable", actions);
                Assert.Equal(false, await Sql(migration,
                    "SELECT EXISTS (SELECT FROM tmspro.audit_log e WHERE strpos(row_to_json(e)::text,$1)>0 OR strpos(row_to_json(e)::text,$2)>0)",
                    created.Password, audit.AuthCookie()));
                break;
            case 30:
                var multi = await CreateGranted();
                await ScopedSql(migration, B, """
                    INSERT INTO tmspro.memberships ("TenantId","UserId","DisplayName","IsActive") VALUES ($1,$2,'Multi tenant fixture',true);
                    """, B, multi.Id);
                await ScopedSql(migration, B, """
                    INSERT INTO tmspro.user_roles ("TenantId","UserId","RoleId") VALUES ($1,$2,$3)
                    """, B, multi.Id, BRole);
                var browser = await LoginNew(multi);
                Assert.Equal(2, (await browser.Get("/auth/tenants")).GetArrayLength());
                Equal(403, await browser.Send(Records));
                var fixture = await CreateRecord(await Login("admin-b", "ADMIN_B"));
                Equal(204, await browser.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = B }));
                Equal(200, await browser.Send($"{Records}/{fixture}"));
                Equal(204, await browser.Send("/auth/select-tenant", HttpMethod.Post, new { tenantId = A }));
                Equal(404, await browser.Send($"{Records}/{fixture}"));
                break;
            case 31:
                Assert.Equal(true, await Sql(runtime, """
                    SELECT NOT rolsuper AND NOT rolbypassrls
                    AND NOT pg_has_role(current_user,'tmspro_poc_migration','MEMBER')
                    AND (SELECT count(*)=6 AND bool_and(relrowsecurity AND relforcerowsecurity)
                         FROM pg_class c JOIN pg_namespace n ON n.oid=c.relnamespace
                         WHERE n.nspname='tmspro' AND relname IN
                          ('memberships','roles','user_roles','role_permissions','tenant_isolation_records','tenant_isolation_links'))
                    FROM pg_roles WHERE rolname=current_user
                    """));
                Assert.Equal(0L, await Sql(runtime, "SELECT count(*) FROM tmspro.roles"));
                var badLink = await Assert.ThrowsAsync<PostgresException>(() => ScopedSql(runtime, A,
                    """INSERT INTO tmspro.user_roles ("TenantId","UserId","RoleId") VALUES ($1,$2,$3)""", A, AdminA, BRole));
                Assert.Equal(PostgresErrorCodes.ForeignKeyViolation, badLink.SqlState);
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,
                    (await Assert.ThrowsAsync<PostgresException>(() => Sql(runtime, "UPDATE tmspro.audit_log SET \"Outcome\"='changed'"))).SqlState);
                Assert.Equal(PostgresErrorCodes.InsufficientPrivilege,
                    (await Assert.ThrowsAsync<PostgresException>(() => Sql(runtime, "ALTER TABLE tmspro.roles DISABLE ROW LEVEL SECURITY"))).SqlState);
                break;
            case 32:
                foreach (var (path, status) in new[] { ("/health/live", "healthy"), ("/health/ready", "healthy"), ("/api/v1/system/status", "ok") })
                {
                    using var response = await New().Client.GetAsync(path);
                    Equal(200, response);
                    Assert.Equal(status, (await Json(response)).GetProperty("status").GetString());
                }
                break;
        }
    }

    private static async Task AssertOwnership(Browser browser, Guid tenant)
    {
        var rows = (await browser.Get(Records)).EnumerateArray().ToArray();
        Assert.NotEmpty(rows);
        Assert.All(rows, row => Assert.Equal(tenant, row.GetProperty("tenantId").GetGuid()));
    }

    private static async Task<Guid> CreateRecord(Browser browser) =>
        (await browser.ExpectJson(Records, HttpMethod.Post, new { reference = Unique(), description = "Fictional fixture" }, 201))
        .GetProperty("id").GetGuid();

    private static async Task<Guid> CreateRole(Browser admin) =>
        (await admin.ExpectJson("/roles", HttpMethod.Post, new { name = Unique() }, 201)).GetProperty("id").GetGuid();

    private static async Task<Member> CreateMember(Browser admin)
    {
        var alias = Unique();
        var password = $"Aa1!{Convert.ToHexString(RandomNumberGenerator.GetBytes(16))}";
        var json = await admin.ExpectJson("/users", HttpMethod.Post,
            new { email = $"{alias}@example.test", displayName = alias, password }, 201);
        return new Member(json.GetProperty("id").GetGuid(), alias, password);
    }

    private async Task<Member> CreateGranted(string permission = ReadRecords)
    {
        var admin = await Login("admin-a", "ADMIN_A");
        var created = await CreateMember(admin);
        var role = await CreateRole(admin);
        Equal(204, await admin.Send($"/roles/{role}/permissions", HttpMethod.Put, new { permissions = new[] { permission } }));
        Equal(204, await admin.Send($"/users/{created.Id}/roles", HttpMethod.Put, new { roleIds = new[] { role } }));
        return created with { Role = role };
    }

    private async Task<Browser> Login(string alias, string secret)
    {
        var client = New();
        Equal(204, await client.Login(alias, Secret(secret)));
        return client;
    }

    private async Task<Browser> LoginNew(Member member)
    {
        var client = New();
        Equal(204, await client.Login(member.Alias, member.Password));
        return client;
    }

    private Browser New(string host = "p2-api")
    {
        var browser = new Browser(host);
        browsers.Add(browser);
        return browser;
    }

    private static Guid SeedId(int suffix) => Guid.Parse($"20000000-0000-4000-8000-{suffix:D12}");
    private static string Unique() => Guid.NewGuid().ToString("N");
    private static string Secret(string name) => RequiredEnv($"POC_SEED_{name}_PASSWORD");
    private static string RequiredEnv(string key) => Environment.GetEnvironmentVariable(key)
        ?? throw new InvalidOperationException($"Set {key} for the isolated test run.");
    private static void Equal(int expected, HttpResponseMessage result) => Assert.Equal(expected, (int)result.StatusCode);
    private static async Task<JsonElement> Json(HttpResponseMessage response) => await response.Content.ReadFromJsonAsync<JsonElement>();

    private static NpgsqlDataSource Source(string role) => NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
    {
        Host = "postgres", Database = TestDatabase(), Username = $"tmspro_poc_{role}",
        Password = RequiredEnv($"POC_DB_{role.ToUpperInvariant()}_PASSWORD"), SslMode = SslMode.Disable,
    }.ConnectionString);

    private static string TestDatabase() => Environment.GetEnvironmentVariable("POC_ACCESS_TEST_DATABASE") switch
    {
        null or "tmspro_poc01_p2_test" => "tmspro_poc01_p2_test",
        "tmspro_poc01_p3_test" => "tmspro_poc01_p3_test",
        _ => throw new InvalidOperationException("Use an isolated access test database."),
    };

    private static async Task<object?> Sql(NpgsqlDataSource source, string sql, params object[] values)
    {
        await using var command = source.CreateCommand(sql);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        return await command.ExecuteScalarAsync();
    }

    private static async Task<object?> ScopedSql(NpgsqlDataSource source, Guid tenant, string sql, params object[] values)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await using var setting = new NpgsqlCommand("SELECT pg_catalog.set_config('app.tenant_id', $1, true)", connection, transaction);
        setting.Parameters.Add(new NpgsqlParameter { Value = tenant.ToString("D") });
        await setting.ExecuteNonQueryAsync();
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var value in values) command.Parameters.Add(new NpgsqlParameter { Value = value });
        var result = await command.ExecuteScalarAsync();
        await transaction.CommitAsync();
        return result;
    }

    public async ValueTask DisposeAsync()
    {
        foreach (var browser in browsers) browser.Client.Dispose();
        await migration.DisposeAsync();
        await runtime.DisposeAsync();
    }

    private sealed record Member(Guid Id, string Alias, string Password, Guid Role = default);

    private sealed class Browser
    {
        private readonly HttpClientHandler handler = new() { AllowAutoRedirect = false };
        internal readonly HttpClient Client;

        internal Browser(string host)
        {
            Client = new HttpClient(handler) { BaseAddress = new Uri($"http://{host}:8080"), Timeout = TimeSpan.FromSeconds(15) };
            Client.DefaultRequestHeaders.Host = "127.0.0.1";
        }

        internal Task<HttpResponseMessage> Login(string alias, string password) =>
            Send("/auth/login", HttpMethod.Post, new { email = $"{alias}@example.test", password });

        internal string AuthCookie() => (handler.CookieContainer.GetCookies(Client.BaseAddress!)["tms-poc-auth"]
            ?? handler.CookieContainer.GetCookies(new Uri("http://127.0.0.1"))["tms-poc-auth"]
            ?? throw new InvalidOperationException("The authenticated client has no cookie.")).ToString();

        internal async Task<JsonElement> Get(string path) => await ExpectJson(path, HttpMethod.Get, null, 200);

        internal async Task<JsonElement> ExpectJson(string path, HttpMethod method, object? body, int expected)
        {
            using var response = await Send(path, method, body);
            Equal(expected, response);
            return await Json(response);
        }

        internal async Task<HttpResponseMessage> Send(string path, HttpMethod? method = null, object? body = null,
            bool csrf = true, bool invalidToken = false, bool spoof = false, string? cookie = null)
        {
            method ??= HttpMethod.Get;
            using var request = new HttpRequestMessage(method, $"/api/v1{path}");
            if (body is not null) request.Content = JsonContent.Create(body);
            if (cookie is not null) request.Headers.Add("Cookie", cookie);
            if (spoof)
            {
                request.Headers.Add("X-Tenant-Id", A.ToString());
                request.Headers.Add("X-Role", "PlatformSuperAdmin");
            }
            if (method != HttpMethod.Get && csrf)
            {
                using var response = await Client.GetAsync("/api/v1/auth/csrf");
                Equal(200, response);
                var token = (await Json(response)).GetProperty("token").GetString();
                request.Headers.Add("X-CSRF-TOKEN", invalidToken ? "invalid" : token!);
            }
            return await Client.SendAsync(request);
        }
    }
}
