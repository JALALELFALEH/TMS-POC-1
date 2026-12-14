using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Npgsql;
using TmsPro.Infrastructure;
using TmsPro.Modules.Tenancy;

namespace TmsPro.Tenancy.IntegrationTests;

internal sealed class IsolationScenarios : IAsyncDisposable
{
    private static readonly Guid A = Guid.Parse("10000000-0000-4000-8000-000000000001");
    private static readonly Guid B = Guid.Parse("10000000-0000-4000-8000-000000000002");
    private const string Records = "tmspro.tenant_isolation_records";
    private const string Links = "tmspro.tenant_isolation_links";
    private readonly NpgsqlDataSource pool = CreatePool(8);

    private static NpgsqlDataSource CreatePool(int size)
    {
        var password = Environment.GetEnvironmentVariable("POC_DB_RUNTIME_PASSWORD")
            ?? throw new InvalidOperationException("Supply the local runtime credential to the test process.");
        return NpgsqlDataSource.Create(new NpgsqlConnectionStringBuilder
        {
            Host = "postgres",
            Database = "tmspro_poc01_p1_test",
            Username = "tmspro_poc_runtime",
            Password = password,
            MaxPoolSize = size,
            Timeout = 8,
            SslMode = SslMode.Disable,
        }.ConnectionString);
    }

    private TenantOperation Scope(Guid? tenant, NpgsqlDataSource? source = null) =>
        new(source ?? pool, new TenantContext(tenant));

    private Task<TenantIsolationRecord> Seed(Guid tenant, string? reference = null) =>
        Scope(tenant).ExecuteAsync(async (db, token) =>
        {
            var row = new TenantIsolationRecord(Guid.NewGuid(), reference ?? Guid.NewGuid().ToString("N"), "original");
            db.Records.Add(row);
            await db.SaveChangesAsync(token);
            Check(row.TenantId == tenant, "EF did not assign the trusted tenant");
            return row;
        });

    private Task<TenantIsolationRecord?> Find(Guid tenant, Guid id) =>
        Scope(tenant).ExecuteAsync((db, token) => db.Records.AsNoTracking()
            .SingleOrDefaultAsync(row => row.Id == id, token));

    public async Task MT01()
    {
        var row = await Seed(A);
        Check((await Find(A, row.Id))?.TenantId == A, "Tenant A cannot see its own row");
    }

    public async Task MT02()
    {
        var row = await Seed(B);
        Check((await Find(B, row.Id))?.TenantId == B, "Tenant B cannot see its own row");
    }

    public async Task MT03()
    {
        var foreign = await Seed(B);
        Check(await Find(A, foreign.Id) is null, "Tenant A saw B's row through EF");
        Check((await Find(B, foreign.Id))?.Description == "original", "Fixture no longer exists");
    }

    public async Task MT04()
    {
        var row = await Seed(B);
        var count = await Scope(A).ExecuteAsync((db, token) => db.Records.IgnoreQueryFilters()
            .Where(item => item.Id == row.Id).ExecuteUpdateAsync(setters => setters.SetProperty(
                item => item.Description, "unauthorized"), token));
        Check(count == 0 && (await Find(B, row.Id))?.Description == "original", "Bulk update changed B's row");
    }

    public async Task MT05()
    {
        var row = await Seed(B);
        var count = await Scope(A).ExecuteAsync((db, token) => db.Records.IgnoreQueryFilters()
            .Where(item => item.Id == row.Id).ExecuteDeleteAsync(token));
        Check(count == 0 && (await Find(B, row.Id)) is not null, "Bulk delete removed B's row");
    }

    public async Task MT06()
    {
        var id = Guid.NewGuid();
        await Reject<UnauthorizedAccessException>(() => Scope(A).ExecuteAsync(async (db, token) =>
        {
            var row = new TenantIsolationRecord(id, id.ToString("N"), "forbidden");
            db.Entry(row).Property(nameof(row.TenantId)).CurrentValue = B;
            db.Records.Add(row);
            return await db.SaveChangesAsync(token);
        }));
        await RejectSql("42501", () => InTenant(A, (connection, transaction) =>
            Insert(connection, transaction, B, id, id.ToString("N"))));
        Check(await Find(B, id) is null, "Rejected insert changed B's rows");
    }

    public async Task MT07()
    {
        await Reject<UnauthorizedAccessException>(() => Scope(null).ExecuteAsync<int>(
            (_, _) => throw new InvalidOperationException("Tenant delegate ran")));
        await using var connection = await pool.OpenConnectionAsync();
        Check((long)(await Scalar(connection, null, $"SELECT count(*) FROM {Records}"))! == 0, "Missing setting exposed records");
        Check((long)(await Scalar(connection, null, $"SELECT count(*) FROM {Links}"))! == 0, "Missing setting exposed links");
        var id = Guid.NewGuid();
        await RejectSql("42501", () => Insert(connection, null, A, id, id.ToString("N")));
        Check(await Find(A, id) is null, "Missing-context insert changed data");
    }

    public async Task MT08()
    {
        var unknown = Guid.NewGuid();
        foreach (var invalid in new[] { Guid.Empty, unknown })
        {
            await Reject<UnauthorizedAccessException>(() => Scope(invalid).ExecuteAsync<int>(
                (_, _) => throw new InvalidOperationException("Tenant delegate ran")));
        }

        await using var connection = await pool.OpenConnectionAsync();
        foreach (var setting in new[] { "", "invalid-uuid", unknown.ToString("D") })
        {
            await using var transaction = await connection.BeginTransactionAsync();
            await SetTenant(connection, transaction, setting);
            Check(await Scalar(connection, transaction, "SELECT tmspro.active_tenant_id()") is DBNull, "Invalid setting resolved a tenant");
            Check((long)(await Scalar(connection, transaction, $"SELECT count(*) FROM {Records}"))! == 0, "Invalid setting exposed records");
            var id = Guid.NewGuid();
            await RejectSql("42501", () => Insert(connection, transaction, A, id, id.ToString("N")));
            await transaction.RollbackAsync();
            Check(await Find(A, id) is null, "Invalid-context insert changed data");
        }
    }

    public async Task MT09()
    {
        var row = await Seed(A);
        await Reject<InvalidOperationException>(() => Scope(A).ExecuteAsync(async (db, token) =>
        {
            var tracked = await db.Records.SingleAsync(item => item.Id == row.Id, token);
            db.Entry(tracked).Property(nameof(tracked.TenantId)).CurrentValue = B;
            return await db.SaveChangesAsync(token);
        }));
        await RejectSql("42501", () => InTenant(A, (connection, transaction) => Scalar(
            connection, transaction, $"UPDATE {Records} SET tenant_id = $1 WHERE id = $2", B, row.Id)));
        Check(await Find(B, row.Id) is null && (await Find(A, row.Id))?.TenantId == A, "Tenant ownership changed");
    }

    public async Task MT10()
    {
        var existing = await Seed(A);
        var id = Guid.NewGuid();
        await RejectSql("23505", () => InTenant(A, (connection, transaction) =>
            Insert(connection, transaction, A, id, existing.Reference)));
        Check(await Find(A, id) is null && (await Find(A, existing.Id))?.Reference == existing.Reference,
            "Duplicate-reference write changed stored data");
    }

    public async Task MT11()
    {
        var first = await Seed(A);
        var second = await Seed(B, first.Reference);
        Check((await Find(A, first.Id))?.Reference == (await Find(B, second.Id))?.Reference,
            "Tenant-scoped uniqueness blocked reuse of a reference");
    }

    public async Task MT12()
    {
        var own = await Seed(A);
        var foreign = await Seed(B);
        var valid = new TenantIsolationLink(Guid.NewGuid(), own.Id);
        var invalid = Guid.NewGuid();
        await Scope(A).ExecuteAsync(async (db, token) =>
        {
            db.Links.Add(valid);
            return await db.SaveChangesAsync(token);
        });
        await RejectSql("23503", () => InTenant(A, (connection, transaction) => Scalar(connection, transaction,
            $"INSERT INTO {Links} (tenant_id, id, record_id) VALUES ($1, $2, $3)", A, invalid, foreign.Id)));
        var count = await Scope(A).ExecuteAsync((db, token) =>
            db.Links.CountAsync(link => link.Id == valid.Id || link.Id == invalid, token));
        Check(count == 1 && await Find(B, foreign.Id) is not null, "Invalid cross-tenant link changed data");
    }

    public async Task MT13()
    {
        var own = await Seed(A);
        var foreign = await Seed(B);
        await Scope(B).ExecuteAsync(async (db, token) =>
        {
            db.Links.Add(new TenantIsolationLink(Guid.NewGuid(), foreign.Id));
            return await db.SaveChangesAsync(token);
        });
        await Scope(A).ExecuteAsync(async (db, token) =>
        {
            var rows = db.Records.AsNoTracking().Where(row => row.Id == own.Id || row.Id == foreign.Id);
            Check(rows.ToQueryString() != rows.IgnoreQueryFilters().ToQueryString(), "EF query filter not present");
            var visible = await rows.IgnoreQueryFilters().ToArrayAsync(token);
            Check(visible is [{ TenantId: var tenant }] && tenant == A, "Ignoring EF filters exposed another tenant");
            Check(!await db.Links.IgnoreQueryFilters().AnyAsync(link => link.RecordId == foreign.Id, token),
                "Ignoring EF filters exposed another tenant's link");
            return true;
        });
    }

    public async Task MT14()
    {
        var own = await Seed(A);
        var foreign = await Seed(B);
        var result = await InTenant(A, (connection, transaction) => Scalar(connection, transaction,
            $"SELECT count(*) FROM {Records} WHERE id IN ($1, $2) AND tenant_id = $3", own.Id, foreign.Id, B));
        Check((long)result! == 0, "Raw tenant SQL exposed B's rows");
        var count = await InTenant(A, (connection, transaction) => Scalar(connection, transaction,
            $"SELECT count(*) FROM {Records} WHERE id = $1", own.Id));
        Check((long)count! == 1, "Raw query could not see its own row");
    }

    public async Task MT15()
    {
        await using var single = CreatePool(1);
        var a = await Seed(A);
        var b = await Seed(B);
        var expectedPid = await PidAndNoTenant(single);
        for (var i = 0; i < 4; i++)
        {
            await CheckScope(A, a.Id, b.Id, single, expectedPid);
            Check(await PidAndNoTenant(single) == expectedPid, "A's physical connection was not reused");
            await CheckScope(B, b.Id, a.Id, single, expectedPid);
            Check(await PidAndNoTenant(single) == expectedPid, "B's physical connection was not reused");
        }
    }

    public async Task MT16()
    {
        var a = await Seed(A);
        var b = await Seed(B);
        var operations = Enumerable.Range(0, 20).SelectMany(_ =>
            new[] { CheckScope(A, a.Id, b.Id, pool), CheckScope(B, b.Id, a.Id, pool) });
        await Task.WhenAll(operations);
    }

    public async Task MT17()
    {
        await using var single = CreatePool(1);
        var pid = await PidAndNoTenant(single);
        var id = Guid.NewGuid();
        await using (var connection = await single.OpenConnectionAsync())
        {
            await using var transaction = await connection.BeginTransactionAsync();
            await SetTenant(connection, transaction, A.ToString("D"));
            await Insert(connection, transaction, A, id, id.ToString("N"));
            await transaction.RollbackAsync();
        }
        Check(await PidAndNoTenant(single) == pid && await Find(A, id) is null, "Rollback did not clear context or discard data");
        var a = await Seed(A);
        var b = await Seed(B);
        await CheckScope(B, b.Id, a.Id, single, pid);
    }

    public async Task MT18()
    {
        await using var single = CreatePool(1);
        var pid = await PidAndNoTenant(single);
        var id = Guid.NewGuid();
        await Reject<InvalidOperationException>(() => Scope(A, single).ExecuteAsync<int>(async (db, token) =>
        {
            db.Records.Add(new TenantIsolationRecord(id, id.ToString("N"), "rollback on exception"));
            await db.SaveChangesAsync(token);
            throw new InvalidOperationException("Fixture failure");
        }));
        Check(await PidAndNoTenant(single) == pid && await Find(A, id) is null, "Exception leaked context or changes");

        using var cancellation = new CancellationTokenSource();
        var canceledId = Guid.NewGuid();
        await Reject<OperationCanceledException>(() => Scope(A, single).ExecuteAsync(async (db, token) =>
        {
            db.Records.Add(new TenantIsolationRecord(canceledId, canceledId.ToString("N"), "rollback on cancellation"));
            await db.SaveChangesAsync(token);
            cancellation.Cancel();
            return await db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(10)", token);
        }, cancellation.Token));
        Check(await PidAndNoTenant(single) == pid && await Find(A, canceledId) is null, "Cancellation leaked context or changes");

        var a = await Seed(A);
        var b = await Seed(B);
        await CheckScope(B, b.Id, a.Id, single, pid);
    }

    public async Task MT19()
    {
        await using var connection = await pool.OpenConnectionAsync();
        var restricted = await Scalar(connection, null, """
            SELECT NOT rolsuper AND NOT rolbypassrls AND NOT rolcreatedb AND NOT rolcreaterole
                AND NOT pg_has_role(current_user, 'tmspro_poc_bootstrap', 'MEMBER')
                AND NOT pg_has_role(current_user, 'tmspro_poc_migration', 'MEMBER')
                AND (SELECT count(*) = 2 AND bool_and(relrowsecurity AND relforcerowsecurity
                    AND pg_get_userbyid(relowner) <> current_user)
                    FROM pg_class WHERE oid IN ('tmspro.tenant_isolation_records'::regclass,
                                               'tmspro.tenant_isolation_links'::regclass))
            FROM pg_roles WHERE rolname = current_user
            """);
        Check(restricted is true, "Runtime role metadata allows privileged access or tables lack forced RLS");

        foreach (var sql in new[]
        {
            "SET ROLE tmspro_poc_bootstrap",
            "SET ROLE tmspro_poc_migration",
            $"ALTER TABLE {Records} DISABLE ROW LEVEL SECURITY",
            $"DROP POLICY tenant_isolation ON {Links}",
            "CREATE TABLE tmspro.denied_ddl (id int)",
            $"TRUNCATE {Records}, {Links}",
            "SELECT * FROM tmspro.tenants",
            """SELECT * FROM tmspro."__EFMigrationsHistory" """,
        })
        {
            await using var transaction = await connection.BeginTransactionAsync();
            await RejectSql("42501", () => Scalar(connection, transaction, sql));
            await transaction.RollbackAsync();
        }
    }

    public async Task MT20()
    {
        using var client = new HttpClient { BaseAddress = new Uri("http://api:8080"), Timeout = TimeSpan.FromSeconds(8) };
        client.DefaultRequestHeaders.Host = "127.0.0.1";
        foreach (var (path, expected) in new[] { ("/health/live", "healthy"), ("/health/ready", "healthy"), ("/api/v1/system/status", "ok") })
        {
            var payload = await client.GetFromJsonAsync<Dictionary<string, string>>(path);
            Check(payload?.GetValueOrDefault("status") == expected, $"P0 endpoint failed: {path}");
        }
    }

    private Task<bool> CheckScope(Guid tenant, Guid own, Guid other, NpgsqlDataSource source, int? expectedPid = null) =>
        Scope(tenant, source).ExecuteAsync(async (db, token) =>
        {
            var transaction = db.Database.CurrentTransaction!.GetDbTransaction();
            var connection = (NpgsqlConnection)db.Database.GetDbConnection();
            if (expectedPid.HasValue)
            {
                Check((int)(await Scalar(connection, (NpgsqlTransaction)transaction, "SELECT pg_backend_pid()"))! == expectedPid,
                    "Physical connection was replaced");
            }
            var matches = await db.Records.IgnoreQueryFilters().AsNoTracking()
                .Where(row => row.Id == own || row.Id == other).ToListAsync(token);
            Check(matches.Count == 1 && matches.All(row => row.Id == own && row.TenantId == tenant),
                "A reused or concurrent operation returned another tenant's rows");
            return true;
        });

    private async Task<object?> InTenant(Guid tenant, Func<NpgsqlConnection, NpgsqlTransaction, Task<object?>> action)
    {
        await using var connection = await pool.OpenConnectionAsync();
        await using var transaction = await connection.BeginTransactionAsync();
        await SetTenant(connection, transaction, tenant.ToString("D"));
        return await action(connection, transaction);
    }

    private static Task<object?> SetTenant(NpgsqlConnection connection, NpgsqlTransaction transaction, string setting) =>
        Scalar(connection, transaction, "SELECT pg_catalog.set_config('app.tenant_id', $1, true)", setting);

    private static Task<object?> Insert(NpgsqlConnection connection, NpgsqlTransaction? transaction, Guid tenant, Guid id, string reference) =>
        Scalar(connection, transaction, $"""
            INSERT INTO {Records} (tenant_id, id, reference, description, created_at_utc)
            VALUES ($1, $2, $3, 'fixture', now())
            """, tenant, id, reference);

    private static async Task<int> PidAndNoTenant(NpgsqlDataSource source)
    {
        await using var connection = await source.OpenConnectionAsync();
        Check(await Scalar(connection, null, "SELECT nullif(current_setting('app.tenant_id', true), '')") is DBNull,
            "Pooled connection retained its previous tenant");
        Check((long)(await Scalar(connection, null, $"SELECT count(*) FROM {Records}"))! == 0,
            "An unscoped pooled connection exposed records");
        return (int)(await Scalar(connection, null, "SELECT pg_backend_pid()"))!;
    }

    private static async Task<object?> Scalar(NpgsqlConnection connection, NpgsqlTransaction? transaction, string sql, params object[] parameters)
    {
        await using var command = new NpgsqlCommand(sql, connection, transaction);
        foreach (var parameter in parameters)
        {
            command.Parameters.Add(new NpgsqlParameter { Value = parameter });
        }
        return await command.ExecuteScalarAsync();
    }

    private static async Task RejectSql(string state, Func<Task> action)
    {
        var error = await Reject<PostgresException>(action);
        Check(error.SqlState == state, $"Expected SQLSTATE {state}; received {error.SqlState}");
    }

    private static async Task<T> Reject<T>(Func<Task> action) where T : Exception
    {
        try
        {
            await action();
        }
        catch (T exception)
        {
            return exception;
        }
        throw new InvalidOperationException($"Expected {typeof(T).Name}");
    }

    private static void Check(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    public ValueTask DisposeAsync() => pool.DisposeAsync();
}
