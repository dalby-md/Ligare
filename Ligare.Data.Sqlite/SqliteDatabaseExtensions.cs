using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Ligare.Core.Data;

namespace Ligare.Data.Sqlite;

public static class SqliteDatabaseExtensions
{
    public static DbContextOptionsBuilder UseLigareSqlite(
        this DbContextOptionsBuilder optionsBuilder,
        string connectionString)
    {
        var normalized = NormalizeConnectionString(connectionString);
        return optionsBuilder.UseSqlite(
            normalized,
            sqlite => sqlite.MigrationsAssembly(typeof(SqliteDatabaseExtensions).Assembly.FullName));
    }

    private static string NormalizeConnectionString(string connectionString)
    {
        var builder = new SqliteConnectionStringBuilder(connectionString)
        {
            ForeignKeys = true
        };

        if (builder.DefaultTimeout <= 0)
        {
            builder.DefaultTimeout = 5;
        }

        var dataSource = builder.DataSource;
        if (!string.IsNullOrWhiteSpace(dataSource)
            && !string.Equals(dataSource, ":memory:", StringComparison.OrdinalIgnoreCase)
            && !dataSource.StartsWith("file::memory:", StringComparison.OrdinalIgnoreCase))
        {
            var directory = Path.GetDirectoryName(Path.GetFullPath(dataSource));
            if (!string.IsNullOrWhiteSpace(directory))
            {
                Directory.CreateDirectory(directory);
            }
        }

        return builder.ToString();
    }
}

public sealed class SqliteDesignTimeDbContextFactory : IDesignTimeDbContextFactory<AppDbContext>
{
    public AppDbContext CreateDbContext(string[] args)
    {
        var optionsBuilder = new DbContextOptionsBuilder<AppDbContext>();
        optionsBuilder.UseLigareSqlite("Data Source=ligare-design.db");
        return new AppDbContext(optionsBuilder.Options, AmbientUserContext.System());
    }
}
