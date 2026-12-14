using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace TmsPro.Infrastructure;

public static class PostgresRegistration
{
    public static IServiceCollection AddPocPostgres(this IServiceCollection services, string runtimePassword)
    {
        services.AddSingleton<NpgsqlDataSource>(_ =>
        {
            var connection = new NpgsqlConnectionStringBuilder
            {
                Host = "postgres",
                Port = 5432,
                Database = "tmspro_poc01",
                Username = "tmspro_poc_runtime",
                Password = runtimePassword,
                SslMode = SslMode.Disable,
                Timeout = 2,
                CommandTimeout = 2,
                CancellationTimeout = 500,
                PersistSecurityInfo = false,
                IncludeErrorDetail = false,
            };

            return NpgsqlDataSource.Create(connection.ConnectionString);
        });
        services.AddDbContext<PocDbContext>((provider, options) =>
            options.UseNpgsql(provider.GetRequiredService<NpgsqlDataSource>()));

        return services;
    }
}
