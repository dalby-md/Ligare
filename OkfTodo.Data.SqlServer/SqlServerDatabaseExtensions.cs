using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Photino.Okf_Todo.Data;

namespace OkfTodo.Data.SqlServer;

public static class SqlServerDatabaseExtensions
{
    public static DbContextOptionsBuilder UseOkfTodoSqlServer(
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
        optionsBuilder.UseOkfTodoSqlServer(
            "Server=(localdb)\\mssqllocaldb;Database=OkfTodoDesign;Trusted_Connection=True;TrustServerCertificate=True;");
        return new AppDbContext(optionsBuilder.Options, AmbientUserContext.System());
    }
}
