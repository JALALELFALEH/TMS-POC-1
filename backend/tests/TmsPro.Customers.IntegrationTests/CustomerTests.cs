using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Infrastructure.Access;
using Xunit;

namespace TmsPro.Customers.IntegrationTests;

public sealed class CustomerTests : IAsyncDisposable
{
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private static readonly Guid AdminAId = Guid.Parse("20000000-0000-4000-8000-000000000002");
    private const string Database = "tmspro_poc01_p4a_test";
    private const string Clients = "/clients";
    private readonly NpgsqlDataSource runtime = Source("runtime");
    private readonly NpgsqlDataSource migration = Source("migration");
    private readonly List<Session> sessions = [];

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(3)] [InlineData(4)] [InlineData(5)] [InlineData(6)]
    [InlineData(7)] [InlineData(8)] [InlineData(9)] [InlineData(10)] [InlineData(11)] [InlineData(12)]
    [InlineData(13)] [InlineData(14)] [InlineData(15)] [InlineData(16)] [InlineData(17)] [InlineData(18)]
    [InlineData(19)] [InlineData(20)] [InlineData(21)] [InlineData(22)] [InlineData(23)] [InlineData(24)]
    [InlineData(25)] [InlineData(26)] [InlineData(27)] [InlineData(28)]
    public async Task CL(int test)
    {
        var reference = Unique();
        switch (test)
        {
            case 1:
            {
                var row = await Create(await AdminA(), $" {reference.ToLowerInvariant()} ");
                Assert.Equal(A, row.GetProperty("tenantId").GetGuid());
                Assert.Equal(reference, row.GetProperty("reference").GetString());
                Assert.Equal(1, Version(row));
                Assert.Equal(TimeSpan.Zero, row.GetProperty("createdAtUtc").GetDateTimeOffset().Offset);
                Assert.Equal(reference, await Field(A, Id(row), "Reference"));
                break;
            }
            case 2:
                await Status(New(), HttpMethod.Post, Clients, 401, Input(reference), csrf: false);
                Assert.Equal(0L, await CountReference(A, reference));
                break;
            case 3:
                await Status(await Login("accountant-a", "ACCOUNTANT_A"), HttpMethod.Post, Clients, 403, Input(reference));
                Assert.Equal(0L, await CountReference(A, reference));
                break;
            case 4:
            {
                var actor = await AdminA();
                var row = await Create(actor, reference);
                var fetched = await Expect(actor, HttpMethod.Get, Path(Id(row)), 200);
                Assert.Equal(Id(row), Id(fetched));
                Assert.Equal(A, fetched.GetProperty("tenantId").GetGuid());
                break;
            }
            case 5:
            {
                var row = await Create(await AdminB(), reference);
                await Status(await AdminA(), HttpMethod.Get, Path(Id(row)), 404);
                break;
            }
            case 6:
            {
                var row = await Create(await AdminB(), reference);
                await Status(await AdminA(), HttpMethod.Patch, Path(Id(row)), 404,
                    new { companyName = "Unauthorized", concurrencyVersion = 1 });
                Assert.Equal("Fictional customer", await Field(B, Id(row), "CompanyName"));
                Assert.Equal(1L, await Field(B, Id(row), "ConcurrencyVersion"));
                break;
            }
            case 7:
                await Status(await AdminA(), HttpMethod.Post, Clients, 400, new { reference, companyName = "Fixture", tenantId = B });
                Assert.Equal(0L, await CountReference(A, reference));
                Assert.Equal(0L, await CountReference(B, reference));
                break;
            case 8:
            {
                var actor = await AdminA();
                var row = await Create(actor, reference);
                await Status(actor, HttpMethod.Patch, Path(Id(row)), 400, new { tenantId = B, concurrencyVersion = 1 });
                Assert.Equal(A, await Field(A, Id(row), "TenantId"));
                Assert.Null(await Field(B, Id(row), "TenantId"));
                await Denied(() => Scoped(runtime, A, """UPDATE tmspro.clients SET "TenantId"=$1 WHERE "Id"=$2""", B, Id(row)));
                Assert.Equal(A, await Field(A, Id(row), "TenantId"));
                break;
            }
            case 9:
            {
                var actor = await AdminA();
                await Create(actor, reference);
                await Status(actor, HttpMethod.Post, Clients, 409, Input($" {reference.ToLowerInvariant()} "));
                Assert.Equal(1L, await CountReference(A, reference));
                break;
            }
            case 10:
                await Create(await AdminA(), reference);
                await Create(await AdminB(), reference);
                Assert.Equal(1L, await CountReference(A, reference));
                Assert.Equal(1L, await CountReference(B, reference));
                break;
            case 11:
            {
                var actor = await AdminA();
                foreach (var body in new object[]
                {
                    new { reference, companyName = "  " }, new { reference = new string('A', 41), companyName = "Fixture" },
                    new { reference, companyName = new string('A', 161) }, new { reference, companyName = "Fixture", email = "invalid" },
                    new { reference, companyName = "Fixture", billingAddress = new string('A', 501) },
                    new { reference, companyName = "Fixture", phone = "ABC\0DEF" },
                }) await Status(actor, HttpMethod.Post, Clients, 400, body);
                Assert.Equal(0L, await CountReference(A, reference));
                break;
            }
            case 12:
            {
                var actor = await AdminA();
                var row = await Create(actor, reference, "Fictional " + reference);
                await Create(await AdminB(), reference, "Fictional " + reference);
                Assert.Equal(Id(row), Id(Assert.Single(await Items(actor, $"?search={reference.ToLowerInvariant()}"))));
                Assert.Equal(Id(row), Id(Assert.Single(await Items(actor, $"?search=fictional%20{reference}"))));
                Assert.Empty(await Items(actor, $"?search={reference}%25"));
                break;
            }
            case 13:
            {
                var actor = await AdminA();
                var r1 = await Create(actor, reference + "1", reference);
                var r2 = await Create(actor, reference + "2", reference);
                var r3 = await Create(actor, reference + "3", reference);
                var first = await Expect(actor, HttpMethod.Get, $"{Clients}?search={reference}&pageSize=2&sort=-reference", 200);
                Assert.True(first.GetProperty("hasMore").GetBoolean());
                Assert.Equal(new[] { Id(r3), Id(r2) }, first.GetProperty("items").EnumerateArray().Select(Id));
                var second = await Expect(actor, HttpMethod.Get, $"{Clients}?search={reference}&pageSize=2&page=2&sort=-reference", 200);
                Assert.False(second.GetProperty("hasMore").GetBoolean());
                Assert.Equal(Id(r1), Id(Assert.Single(second.GetProperty("items").EnumerateArray())));
                Assert.Equal(new[] { Id(r1), Id(r2), Id(r3) }.OrderBy(x => x.ToString("D"), StringComparer.Ordinal),
                    (await Items(actor, $"?search={reference}&sort=companyName")).Select(Id));
                break;
            }
            case 14:
            {
                var actor = await AdminA();
                await Status(actor, HttpMethod.Get, Clients + "?pageSize=101", 400);
                await Status(actor, HttpMethod.Get, Clients + "?page=0", 400);
                await Status(actor, HttpMethod.Get, Clients + "?sort=taxIdentifier", 400);
                break;
            }
            case 15:
            case 16:
            {
                var actor = await AdminA();
                var row = await Create(actor, reference);
                var inactive = await State(actor, row, false);
                Assert.False(inactive.GetProperty("isActive").GetBoolean());
                Assert.Equal(false, await Field(A, Id(row), "IsActive"));
                Assert.Equal(reference, await Field(A, Id(row), "Reference"));
                Assert.Empty(await Items(actor, $"?search={reference}&active=true"));
                Assert.Single(await Items(actor, $"?search={reference}&active=false"));
                await Status(actor, HttpMethod.Get, Path(Id(row)), 200);
                if (test == 16)
                {
                    var active = await State(actor, inactive, true);
                    Assert.True(active.GetProperty("isActive").GetBoolean());
                    Assert.Equal(3, Version(active));
                    Assert.Equal(true, await Field(A, Id(row), "IsActive"));
                }
                break;
            }
            case 17:
            {
                var actor = await AdminA();
                var row = await Create(actor, reference);
                var other = await AdminA();
                var results = await Task.WhenAll(
                    SendCode(actor, HttpMethod.Patch, Path(Id(row)), new { companyName = "First", concurrencyVersion = 1 }),
                    SendCode(other, HttpMethod.Patch, Path(Id(row)), new { companyName = "Second", concurrencyVersion = 1 }));
                Assert.Equal(new[] { 200, 409 }, results.Order());
                Assert.Equal(2L, await Field(A, Id(row), "ConcurrencyVersion"));
                Assert.Equal(results[0] == 200 ? "First" : "Second", await Field(A, Id(row), "CompanyName"));
                break;
            }
            case 18:
            {
                var own = Id(await Create(await AdminA(), reference));
                var foreign = Id(await Create(await AdminB(), reference));
                await using var db = new AccessDb(new DbContextOptionsBuilder<AccessDb>().UseNpgsql(runtime).Options);
                await using var transaction = await db.Database.BeginTransactionAsync();
                await AccessScope.SetTenant(db, A, default);
                Assert.False(await db.Clients.AnyAsync(row => row.Id == own)); // No application context.
                db.CustomerTenantId = A;
                Assert.True(await db.Clients.AnyAsync(row => row.Id == own));
                Assert.False(await db.Clients.IgnoreQueryFilters().AnyAsync(row => row.Id == foreign));
                Assert.True(await db.Clients.IgnoreQueryFilters().AnyAsync(row => row.Id == own));
                break;
            }
            case 19:
            {
                var own = Id(await Create(await AdminA(), reference));
                var foreign = Id(await Create(await AdminB(), reference));
                Assert.Equal(1L, await Scoped(runtime, A, """SELECT count(*) FROM tmspro.clients WHERE "Id"=$1""", own));
                Assert.Equal(0L, await Scoped(runtime, A, """SELECT count(*) FROM tmspro.clients WHERE "Id"=$1""", foreign));
                Assert.Equal(0L, await Scoped(runtime, A, """WITH x AS (UPDATE tmspro.clients SET "CompanyName"='Unauthorized' WHERE "Id"=$1 RETURNING 1) SELECT count(*) FROM x""", foreign));
                Assert.Equal("Fictional customer", await Field(B, foreign, "CompanyName"));
                await Denied(() => Scoped(runtime, A, """
                    INSERT INTO tmspro.clients ("TenantId","Id","Reference","CompanyName","IsActive","CreatedAtUtc","UpdatedAtUtc","ConcurrencyVersion")
                    VALUES ($1,$2,'MISMATCH','Fictional',true,now(),now(),1)
                    """, B, Guid.NewGuid()));
                Assert.Equal(0L, await CountReference(B, "MISMATCH"));
                break;
            }
            case 20:
            {
                var alice = await AdminA();
                var bob = await AdminB();
                await Create(alice, reference);
                await Create(bob, reference);
                await Task.WhenAll(Enumerable.Range(0, 40).Select(async i =>
                {
                    var rows = await Items(i % 2 == 0 ? alice : bob, $"?search={reference}");
                    Assert.Equal(i % 2 == 0 ? A : B, Assert.Single(rows).GetProperty("tenantId").GetGuid());
                }));
                break;
            }
            case 21:
            {
                var own = Id(await Create(await AdminA(), reference));
                var foreign = Id(await Create(await AdminB(), reference));
                await using var pool = Source("runtime", 1);
                int pid;
                await using (var c = await pool.OpenConnectionAsync())
                {
                    pid = Assert.IsType<int>(await Query(c, null, "SELECT pg_backend_pid()"));
                    await using var tx = await c.BeginTransactionAsync();
                    await SetTenant(c, tx, A);
                    Assert.Equal(1L, await Query(c, tx, """SELECT count(*) FROM tmspro.clients WHERE "Id"=$1""", own));
                    await tx.CommitAsync();
                    Assert.Equal(0L, await Query(c, null, "SELECT count(*) FROM tmspro.clients"));
                }
                await using (var c = await pool.OpenConnectionAsync())
                {
                    Assert.Equal(pid, await Query(c, null, "SELECT pg_backend_pid()"));
                    Assert.Equal(0L, await Query(c, null, "SELECT count(*) FROM tmspro.clients"));
                    await using var tx = await c.BeginTransactionAsync();
                    await SetTenant(c, tx, B);
                    Assert.Equal(0L, await Query(c, tx, """SELECT count(*) FROM tmspro.clients WHERE "Id"=$1""", own));
                    Assert.Equal(1L, await Query(c, tx, """SELECT count(*) FROM tmspro.clients WHERE "Id"=$1""", foreign));
                    await tx.RollbackAsync();
                    Assert.Equal(0L, await Query(c, null, "SELECT count(*) FROM tmspro.clients"));
                }
                break;
            }
            case 22:
            {
                var platform = await Login("platform", "PLATFORM");
                await Status(platform, HttpMethod.Get, Clients, 403);
                await Status(platform, HttpMethod.Post, Clients, 403, Input(reference));
                Assert.Equal(0L, await CountReference(A, reference));
                Assert.Equal(0L, await CountReference(B, reference));
                break;
            }
            case 23:
            {
                var admin = await AdminA();
                var member = await Delegate(admin, "clients.read");
                var row = await Create(admin, reference);
                await Status(member.User, HttpMethod.Get, Path(Id(row)), 200);
                await Status(admin, HttpMethod.Put, $"/roles/{member.Role}/permissions", 204, new { permissions = Array.Empty<string>() });
                await Status(member.User, HttpMethod.Get, Path(Id(row)), 403);
                break;
            }
            case 24:
            {
                var actor = await AdminA();
                var created = await Create(actor, reference);
                var updated = await Expect(actor, HttpMethod.Patch, Path(Id(created)), 200,
                    new { companyName = "Changed", email = (string?)null, concurrencyVersion = 1 });
                await State(actor, await State(actor, updated, false), true);
                Assert.Equal(true, await Global(migration, """
                    SELECT count(*)=4 AND count(DISTINCT "Action")=4 FROM tmspro.audit_log
                    WHERE "TargetId"=$1 AND "TenantId"=$2 AND "ActorId"=$3
                      AND "Outcome"='success' AND "CorrelationId"<>'' AND "PreviousValue" IS NULL AND "NewValue" IS NULL
                      AND "Action" IN ('client.create','client.update','client.deactivate','client.activate')
                    """, Id(created), A, AdminAId));
                break;
            }
            case 25:
            {
                var actor = await AdminA();
                var row = await Create(actor, reference);
                var id = Id(row);
                await Global(migration, $"""
                    CREATE FUNCTION tmspro.cl25_reject_update() RETURNS trigger LANGUAGE plpgsql AS $$
                    BEGIN
                        RAISE EXCEPTION 'CL25 injected audit failure at commit' USING ERRCODE='23514';
                    END $$;
                    CREATE CONSTRAINT TRIGGER cl25_reject_update AFTER INSERT ON tmspro.audit_log
                    DEFERRABLE INITIALLY DEFERRED FOR EACH ROW
                    WHEN (NEW."Action"='client.update' AND NEW."TargetId"='{id:D}')
                    EXECUTE FUNCTION tmspro.cl25_reject_update()
                    """);
                try
                {
                    await Status(actor, HttpMethod.Patch, Path(id), 500, new { companyName = "Must roll back", concurrencyVersion = 1 });
                    Assert.Equal("Fictional customer", await Field(A, id, "CompanyName"));
                    Assert.Equal(1L, await Field(A, id, "ConcurrencyVersion"));
                    Assert.Equal(0L, await Global(migration, """SELECT count(*) FROM tmspro.audit_log WHERE "TargetId"=$1 AND "Action"='client.update'""", id));
                }
                finally
                {
                    await Global(migration, """
                        DROP TRIGGER cl25_reject_update ON tmspro.audit_log;
                        DROP FUNCTION tmspro.cl25_reject_update()
                        """);
                }
                break;
            }
            case 26:
            {
                var row = await Create(await AdminA(), reference);
                Assert.Equal(true, await Global(runtime, """
                    SELECT NOT r.rolsuper AND NOT r.rolbypassrls AND r.oid<>c.relowner
                      AND c.relrowsecurity AND c.relforcerowsecurity
                      AND NOT has_schema_privilege(current_user,'tmspro','CREATE')
                      AND NOT has_table_privilege(current_user,'tmspro.clients','DELETE,TRUNCATE')
                      AND NOT has_column_privilege(current_user,'tmspro.clients','TenantId','UPDATE')
                      AND NOT has_table_privilege(current_user,'tmspro.audit_log','UPDATE,DELETE')
                    FROM pg_roles r CROSS JOIN pg_class c WHERE r.rolname=current_user AND c.oid='tmspro.clients'::regclass
                    """));
                await Denied(() => Scoped(runtime, A, """DELETE FROM tmspro.clients WHERE "Id"=$1""", Id(row)));
                await Denied(() => Global(runtime, "DELETE FROM tmspro.audit_log"));
                Assert.Equal(reference, await Field(A, Id(row), "Reference"));
                break;
            }
            case 27:
            {
                var admin = await AdminA();
                var member = await Delegate(admin, "roles.update", "clients.read");
                var spare = Id(await Expect(admin, HttpMethod.Post, "/roles", 201, new { name = Unique() }));
                await Status(member.User, HttpMethod.Put, $"/roles/{spare}/permissions", 204, new { permissions = new[] { "clients.read" } });
                await Status(member.User, HttpMethod.Put, $"/roles/{spare}/permissions", 403, new { permissions = new[] { "clients.create" } });
                Assert.Equal("clients.read", await Scoped(migration, A, """SELECT "PermissionCode" FROM tmspro.role_permissions WHERE "RoleId"=$1""", spare));
                break;
            }
            case 28:
            {
                using var live = await New().Client.GetAsync("/health/live");
                using var ready = await New().Client.GetAsync("/health/ready");
                Assert.Equal(HttpStatusCode.OK, live.StatusCode);
                Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
                await Status(New(), HttpMethod.Get, "/system/status", 200);
                var actor = await AdminA();
                await Status(actor, HttpMethod.Get, "/auth/me", 200);
                await Status(actor, HttpMethod.Get, "/tenant/features", 200);
                await Status(actor, HttpMethod.Get, "/isolation-records", 200);
                break;
            }
            default: throw new ArgumentOutOfRangeException(nameof(test));
        }
    }

    private async Task<(Session User, Guid Role)> Delegate(Session admin, params string[] permissions)
    {
        var email = $"{Unique().ToLowerInvariant()}@example.test";
        var password = $"Fixture!1{Guid.NewGuid():N}";
        var member = Id(await Expect(admin, HttpMethod.Post, "/users", 201, new { email, password, displayName = "Fictional delegate" }));
        var role = Id(await Expect(admin, HttpMethod.Post, "/roles", 201, new { name = Unique() }));
        await Status(admin, HttpMethod.Put, $"/roles/{role}/permissions", 204, new { permissions });
        await Status(admin, HttpMethod.Put, $"/users/{member}/roles", 204, new { roleIds = new[] { role } });
        var user = New();
        await Status(user, HttpMethod.Post, "/auth/login", 204, new { email, password });
        return (user, role);
    }

    private Task<Session> AdminA() => Login("admin-a", "ADMIN_A");
    private Task<Session> AdminB() => Login("admin-b", "ADMIN_B");
    private async Task<Session> Login(string alias, string fixture)
    {
        var user = New();
        await Status(user, HttpMethod.Post, "/auth/login", 204,
            new { email = $"{alias}@example.test", password = Env($"POC_SEED_{fixture}_PASSWORD") });
        return user;
    }

    private Session New()
    {
        var session = new Session();
        sessions.Add(session);
        return session;
    }

    private static object Input(string reference, string companyName = "Fictional customer") =>
        new { reference, companyName, email = "fixture@example.test", phone = "000-TEST", taxIdentifier = "FICTIONAL" };
    private static string Unique() => $"CL-{Guid.NewGuid():N}".ToUpperInvariant();
    private static Guid Id(JsonElement row) => row.GetProperty("id").GetGuid();
    private static long Version(JsonElement row) => row.GetProperty("concurrencyVersion").GetInt64();
    private static string Path(Guid id) => $"{Clients}/{id}";
    private static Task<JsonElement> Create(Session s, string reference, string name = "Fictional customer") =>
        Expect(s, HttpMethod.Post, Clients, 201, Input(reference, name));
    private static Task<JsonElement> State(Session s, JsonElement row, bool active) =>
        Expect(s, HttpMethod.Post, $"{Path(Id(row))}/{(active ? "activate" : "deactivate")}", 200,
            new { concurrencyVersion = Version(row) });
    private static async Task<JsonElement[]> Items(Session s, string query) =>
        (await Expect(s, HttpMethod.Get, Clients + query, 200)).GetProperty("items").EnumerateArray().ToArray();

    private static async Task Status(Session s, HttpMethod method, string path, int code, object? input = null, bool csrf = true) =>
        Assert.Equal(code, await SendCode(s, method, path, input, csrf));
    private static async Task<int> SendCode(Session s, HttpMethod method, string path, object? input = null, bool csrf = true)
    {
        using var response = await s.Send(method, path, input, csrf);
        return (int)response.StatusCode;
    }
    private static async Task<JsonElement> Expect(Session s, HttpMethod method, string path, int code, object? input = null)
    {
        using var response = await s.Send(method, path, input, true);
        Assert.Equal(code, (int)response.StatusCode);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    private Task<object?> Field(Guid tenant, Guid id, string name)
    {
        Assert.Contains(name, new[] { "Reference", "CompanyName", "TenantId", "ConcurrencyVersion", "IsActive" });
        return Scoped(migration, tenant, $"""SELECT "{name}" FROM tmspro.clients WHERE "Id"=$1""", id);
    }
    private Task<object?> CountReference(Guid tenant, string reference) =>
        Scoped(migration, tenant, """SELECT count(*) FROM tmspro.clients WHERE "Reference"=$1""", reference);
    private static async Task Denied(Func<Task<object?>> operation)
    {
        var failure = await Assert.ThrowsAsync<PostgresException>(operation);
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, failure.SqlState);
    }
    private static async Task<object?> Global(NpgsqlDataSource source, string sql, params object[] args)
    {
        await using var connection = await source.OpenConnectionAsync();
        return await Query(connection, null, sql, args);
    }
    private static async Task<object?> Scoped(NpgsqlDataSource source, Guid tenant, string sql, params object[] args)
    {
        await using var connection = await source.OpenConnectionAsync();
        await using var tx = await connection.BeginTransactionAsync();
        await SetTenant(connection, tx, tenant);
        var value = await Query(connection, tx, sql, args);
        await tx.CommitAsync();
        return value;
    }
    private static Task<object?> SetTenant(NpgsqlConnection c, NpgsqlTransaction tx, Guid tenant) =>
        Query(c, tx, "SELECT pg_catalog.set_config('app.tenant_id',$1,true)", tenant.ToString("D"));
    private static async Task<object?> Query(NpgsqlConnection c, NpgsqlTransaction? tx, string sql, params object[] args)
    {
        Assert.Equal(Database, c.Database);
        await using var command = new NpgsqlCommand(sql, c, tx);
        foreach (var arg in args) command.Parameters.Add(new NpgsqlParameter { Value = arg });
        return await command.ExecuteScalarAsync();
    }
    private static string Env(string key) => Environment.GetEnvironmentVariable(key)
        ?? throw new InvalidOperationException($"Missing integration fixture variable {key}.");
    private static NpgsqlDataSource Source(string role, int poolSize = 25) =>
        NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
        {
            Host = "postgres", Database = Database, Username = $"tmspro_poc_{role}",
            Password = Env($"POC_DB_{role.ToUpperInvariant()}_PASSWORD"), SslMode = SslMode.Disable,
            MaxPoolSize = poolSize, Timeout = 5, CommandTimeout = 10,
        }.ConnectionString);

    public async ValueTask DisposeAsync()
    {
        foreach (var session in sessions) session.Client.Dispose();
        await runtime.DisposeAsync();
        await migration.DisposeAsync();
    }

    private sealed class Session
    {
        internal Session() => Client.DefaultRequestHeaders.Host = "127.0.0.1";

        internal HttpClient Client { get; } = new(new HttpClientHandler { CookieContainer = new(), AllowAutoRedirect = false })
        {
            BaseAddress = new Uri("http://p4a-api:8080"),
            Timeout = TimeSpan.FromSeconds(15),
        };
        internal async Task<HttpResponseMessage> Send(HttpMethod method, string path, object? input, bool csrf)
        {
            using var request = new HttpRequestMessage(method, "/api/v1" + path);
            if (input is not null) request.Content = JsonContent.Create(input);
            if (csrf && method != HttpMethod.Get)
            {
                using var response = await Client.GetAsync("/api/v1/auth/csrf");
                Assert.Equal(HttpStatusCode.OK, response.StatusCode);
                var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
                request.Headers.Add("X-CSRF-TOKEN", token);
            }
            return await Client.SendAsync(request);
        }
    }
}
