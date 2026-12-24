using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Ligare.Core.Data;

namespace Ligare.Data.Postgres;

public static class PostgresDatabaseExtensions
{
    public static DbContextOptionsBuilder UseLigarePostgres(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString)
    {
        // Ligare owns explicit transactions. Retrying individual statements inside them is unsafe.
        return optionsBuilder.UseNpgsql(connectionString,
            npgsql => npgsql.MigrationsAssembly(typeof(PostgresDatabaseExtensions).Assembly.FullName));
    }
}

public sealed class PostgresDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseLigarePostgres(
            "Host=localhost;Port=5432;Database=ligare_design;Username=postgres;Password=postgres;");
        return new AppDbContext(optionsBuilder.Options, AmbientUserContext.System());
    }
}
