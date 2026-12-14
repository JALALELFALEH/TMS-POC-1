using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using TmsPro.Infrastructure.Access;

internal sealed class AccessDesignFactory : IDesignTimeDbContextFactory<AccessDb>
{
    public AccessDb CreateDbContext(string[] args) => new(new DbContextOptionsBuilder<AccessDb>()
        .UseNpgsql("Host=postgres;Database=tmspro_poc01;Username=tmspro_poc_migration",
            options => options.MigrationsHistoryTable("__IdentityMigrationsHistory", "tmspro"))
        .Options);
}
