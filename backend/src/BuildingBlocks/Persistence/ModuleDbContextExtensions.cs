using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace ForgeSuite.BuildingBlocks.Persistence;

public static class ModuleDbContextExtensions
{
    public const string ConnectionStringName = "ForgeSuite";

    /// <summary>
    /// Registers a module DbContext against the shared ForgeSuite database and keeps the
    /// module migrations history table in the module schema (see ADR-003). Every module context stamps its
    /// <see cref="ForgeSuite.BuildingBlocks.Domain.IAuditable"/> entities with the current user.
    /// </summary>
    public static IServiceCollection AddModuleDbContext<TContext>(this IServiceCollection services, string schema)
        where TContext : DbContext
    {
        // Resolve the connection string when the context is created, so test hosts can override it.
        services.AddDbContext<TContext>((serviceProvider, options) =>
        {
            var connectionString = serviceProvider.GetRequiredService<IConfiguration>()
                .GetConnectionString(ConnectionStringName)
                ?? throw new InvalidOperationException($"Connection string '{ConnectionStringName}' was not configured.");

            options.UseSqlServer(connectionString,
                sql => sql.MigrationsHistoryTable(HistoryRepository.DefaultTableName, schema));

            // CreatedBy/UpdatedBy on IAuditable entities (Gate 2). The provider is the request's scope.
            options.AddInterceptors(new AuditingInterceptor(serviceProvider));
        });

        return services;
    }
}
