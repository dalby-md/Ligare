using Ligare.Core.Data;
using Ligare.Core.Options;
using Ligare.Core.Services;
using Ligare.Data.Postgres;
using Ligare.Data.Sqlite;
using Ligare.Data.SqlServer;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ligare.Tests;

internal sealed class TestStore : IAsyncDisposable
{
    private readonly string? sqliteFile;

    public TestStore(bool sharedAcrossRequests = false)
    {
        var postgres = Environment.GetEnvironmentVariable("LIGARE_TEST_POSTGRES");
        var sqlServer = Environment.GetEnvironmentVariable("LIGARE_TEST_SQLSERVER");
        if (postgres is not null && sqlServer is not null)
            throw new InvalidOperationException("Set only one of LIGARE_TEST_POSTGRES and LIGARE_TEST_SQLSERVER.");

        // Only ever create and drop a new database owned by this test.
        var databaseName = $"ligare_test_{Guid.NewGuid():N}";
        if (sqlServer is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(sqlServer);
            Provider = DatabaseProviders.SqlServer;
            ConnectionString = new SqlConnectionStringBuilder(sqlServer)
            {
                InitialCatalog = databaseName,
                AttachDBFilename = ""
            }.ConnectionString;
        }
        else if (postgres is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(postgres);
            Provider = DatabaseProviders.Postgres;
            ConnectionString = new NpgsqlConnectionStringBuilder(postgres)
            {
                Database = databaseName
            }.ConnectionString;
        }
        else
        {
            Provider = DatabaseProviders.Sqlite;
            if (sharedAcrossRequests)
                sqliteFile = Path.Combine(Path.GetTempPath(), $"ligare-test-{Guid.NewGuid():N}.db");
            ConnectionString = $"Data Source={sqliteFile ?? ":memory:"};Pooling=False";
        }
    }

    public string Provider { get; }
    public string ConnectionString { get; }

    public AppDbContext CreateContext(Guid? workspaceId = null)
    {
        var options = new DbContextOptionsBuilder<AppDbContext>();
        if (Provider == DatabaseProviders.Postgres)
            options.UseLigarePostgres(ConnectionString);
        else if (Provider == DatabaseProviders.SqlServer)
            options.UseLigareSqlServer(ConnectionString);
        else
            options.UseLigareSqlite(ConnectionString);
        return new AppDbContext(options.Options, AmbientUserContext.System(workspaceId));
    }

    public async Task<(AppDbContext Context, int DefaultListId)> CreateWorkspaceAsync()
    {
        var workspace = new Workspace { Name = "Test", Slug = "test" };
        var db = CreateContext(workspace.Id);
        try
        {
            if (db.IsSqliteProvider)
                await db.Database.OpenConnectionAsync(); // Keep the in-memory database alive.
            await db.Database.MigrateAsync();
            db.Workspaces.Add(workspace);
            await db.SaveChangesAsync();
            var list = await new TaskListService(db).EnsureDefaultListAsync();
            return (db, list.Id);
        }
        catch
        {
            await db.DisposeAsync();
            await DisposeAsync();
            throw;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (Provider is DatabaseProviders.Postgres or DatabaseProviders.SqlServer)
        {
            await using var db = CreateContext();
            await db.Database.EnsureDeletedAsync();
        }
        else if (sqliteFile is not null)
        {
            File.Delete(sqliteFile);
            File.Delete(sqliteFile + "-wal");
            File.Delete(sqliteFile + "-shm");
        }
    }
}
