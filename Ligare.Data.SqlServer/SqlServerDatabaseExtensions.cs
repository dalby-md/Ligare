using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Ligare.Core.Data;

namespace Ligare.Data.SqlServer;

public static class SqlServerDatabaseExtensions
{
    public static DbContextOptionsBuilder UseLigareSqlServer(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString)
    {
        return optionsBuilder.UseSqlServer(
            connectionString,
            sqlServer =>
            {
                sqlServer.MigrationsAssembly(typeof(SqlServerDatabaseExtensions).Assembly.FullName);
                sqlServer.EnableRetryOnFailure(
                    maxRetryCount: 5,
                    maxRetryDelay: TimeSpan.FromSeconds(10),
                    errorNumbersToAdd: null);
            });
    }
}

public sealed class SqlServerDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseLigareSqlServer(
            "Server=(localdb)\\mssqllocaldb;Database=LigareDesign;Trusted_Connection=True;TrustServerCertificate=True;");
        return new AppDbContext(optionsBuilder.Options, AmbientUserContext.System());
    }
}
