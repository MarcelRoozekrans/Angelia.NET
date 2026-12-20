using System.Data.Async;
using System.Data.Async.Adapters;
using Npgsql;
using ZeroAlloc.ORM.Migrations;

namespace Angelia.NET.Persistence;

/// <summary>
/// The PostgreSQL connection and the plain SQL migrations under <c>Persistence/Migrations</c>,
/// applied at start-up by ZeroAlloc.ORM's <see cref="MigrationRunner"/> (product-line ADR-228).
/// </summary>
public static class Storage
{
    public const string ConnectionStringName = "Postgres";

    private const string MigrationPrefix = "Angelia.NET.Persistence.Migrations.";

    /// <summary>
    /// The connection string from <c>ConnectionStrings:Postgres</c>, which the environment
    /// variable <c>ConnectionStrings__Postgres</c> sets. Without it the server cannot keep
    /// messages, so it stops at start-up with a message that names the setting.
    /// </summary>
    public static string GetConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString(ConnectionStringName);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "No PostgreSQL connection string is configured. Set ConnectionStrings__Postgres, " +
                "for example Host=localhost;Username=angelia;Password=...;Database=angelia.");
        }

        return connectionString;
    }

    /// <summary>One connection per request scope; ZeroAlloc.ORM opens and closes it per call.</summary>
    public static IServiceCollection AddStorage(this IServiceCollection services, string connectionString)
    {
        var appConnectionString = NpgsqlConnectionStrings.WithThroughputDefaults(connectionString);
        services.AddScoped<IAsyncDbConnection>(_ => new NpgsqlConnection(appConnectionString).AsAsync());
        return services;
    }

    /// <summary>Applies the migrations that have not run yet, under the runner's PostgreSQL lock.</summary>
    public static async Task<int> MigrateAsync(string connectionString, CancellationToken cancellationToken)
    {
        var raw = new NpgsqlConnection(connectionString);
        await using (raw.ConfigureAwait(false))
        {
            var connection = raw.AsAsync();
            await connection.OpenAsync(cancellationToken).ConfigureAwait(false);

            var source = new EmbeddedResourceMigrationSource(typeof(Storage).Assembly, MigrationPrefix);
            var runner = new MigrationRunner(connection, source, new PostgresMigrationDialect());
            var applied = await runner.RunAsync(cancellationToken).ConfigureAwait(false);
            return applied.Count;
        }
    }
}
