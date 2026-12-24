using Ligare.Core.Data;
using Ligare.Core.Options;
using Ligare.Core.Services;
using Ligare.Data.Postgres;
using Ligare.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Ligare.Tests;

internal sealed class TestStore : IAsyncDisposable
{
    private readonly string? sqliteFile;

    public TestStore(bool sharedAcrossRequests = false)
    {
        var postgres = Environment.GetEnvironmentVariable("LIGARE_TEST_POSTGRES");
        if (postgres is not null)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(postgres);
            Provider = DatabaseProviders.Postgres;
            // Only ever create and drop a new database owned by this test.
            ConnectionString = new NpgsqlConnectionStringBuilder(postgres)
            {
                Database = $"ligare_test_{Guid.NewGuid():N}"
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
        if (Provider == DatabaseProviders.Postgres)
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
