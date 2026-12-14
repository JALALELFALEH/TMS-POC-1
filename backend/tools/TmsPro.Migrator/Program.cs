using Microsoft.EntityFrameworkCore;
using Npgsql;
using TmsPro.Infrastructure;

if (args is not [("tmspro_poc01" or "tmspro_poc01_p1_test")])
{
    Console.Error.WriteLine("Specify tmspro_poc01 or tmspro_poc01_p1_test.");
    return 2;
}

var password = Environment.GetEnvironmentVariable("POC_DB_MIGRATION_PASSWORD");
if (string.IsNullOrWhiteSpace(password))
{
    Console.Error.WriteLine("Supply POC_DB_MIGRATION_PASSWORD to the one-off migration process.");
    return 2;
}

var connection = new NpgsqlConnectionStringBuilder
{
    Host = "postgres",
    Database = args[0],
    Username = "tmspro_poc_migration",
    Password = password,
    SslMode = SslMode.Disable,
    Pooling = false,
    IncludeErrorDetail = false,
    Timeout = 5,
    CommandTimeout = 30,
};

var options = new DbContextOptionsBuilder<PocDbContext>()
    .UseNpgsql(connection.ConnectionString, provider =>
        provider.MigrationsHistoryTable("__EFMigrationsHistory", "tmspro"))
    .Options;

await using var db = new PocDbContext(options, new TenantContext(null));
await db.Database.MigrateAsync();
foreach (var migration in await db.Database.GetAppliedMigrationsAsync())
{
    Console.WriteLine($"Applied: {migration}");
}

return 0;
