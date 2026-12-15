using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace TmsPro.Infrastructure;

public static class PostgresRegistration
{
    public static IServiceCollection AddPocPostgres(this IServiceCollection services, string runtimePassword,
        string database = "tmspro_poc01")
    {
        services.AddSingleton<NpgsqlDataSource>(_ =>
        {
            var connection = new NpgsqlConnectionStringBuilder
            {
                Host = "postgres",
                Port = 5432,
                Database = database,
                Username = "tmspro_poc_runtime",
                Password = runtimePassword,
                SslMode = SslMode.Disable,
                MaxPoolSize = 12,
                Timeout = 5,
                CommandTimeout = 5,
                CancellationTimeout = 500,
                PersistSecurityInfo = false,
                IncludeErrorDetail = false,
            };

            return NpgsqlDataSource.Create(connection.ConnectionString);
        });
        // P1 has no authenticated tenant resolution. A scoped operation from the API
        // remains unassigned until a trusted P2 resolver supplies the identity.
        services.AddScoped(_ => new TenantContext(null));
        services.AddScoped(provider => new TenantOperation(
            provider.GetRequiredService<NpgsqlDataSource>(), provider.GetRequiredService<TenantContext>()));

        return services;
    }
}
