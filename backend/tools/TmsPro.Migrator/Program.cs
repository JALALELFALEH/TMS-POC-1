using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Npgsql;
using TmsPro.Infrastructure;
using TmsPro.Infrastructure.Access;

if (args.Length is < 1 or > 2 ||
    args[0] is not ("tmspro_poc01" or "tmspro_poc01_p1_test" or "tmspro_poc01_p2_test" or "tmspro_poc01_p3_test" or "tmspro_poc01_p4a_test" or "tmspro_poc01_p4b_test" or "tmspro_poc01_p5a_test") ||
    (args.Length == 2 && (args[1] != "seed" || args[0] == "tmspro_poc01_p1_test")))
{
    Console.Error.WriteLine("Specify an allowed POC database name and optionally 'seed' for an identity-enabled target.");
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

if (args[0] != "tmspro_poc01_p1_test")
{
    var accessOptions = new DbContextOptionsBuilder<AccessDb>()
        .UseNpgsql(connection.ConnectionString, provider =>
            provider.MigrationsHistoryTable("__IdentityMigrationsHistory", "tmspro")).Options;
    await using var access = new AccessDb(accessOptions);
    if (args[0] == "tmspro_poc01_p2_test")
    {
        await access.GetService<Microsoft.EntityFrameworkCore.Migrations.IMigrator>()
            .MigrateAsync("20261214135043_IdentityAndAccess");
    }
    else
    {
        await access.Database.MigrateAsync();
    }
    foreach (var migration in await access.Database.GetAppliedMigrationsAsync())
    {
        Console.WriteLine($"Applied: {migration}");
    }
    if (args.Length == 2)
    {
        await SeedAccounts.Run(connection.ConnectionString);
    }
}

return 0;
