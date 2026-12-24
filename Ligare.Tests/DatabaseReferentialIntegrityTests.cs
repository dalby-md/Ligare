using Microsoft.Data.Sqlite;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Ligare.Core.Data;
using Npgsql;

namespace Ligare.Tests;

public sealed class DatabaseReferentialIntegrityTests
{
    [Fact]
    public async Task FreshDatabase_EnablesForeignKeyEnforcement()
    {
        await using var database = await FreshDatabase.CreateAsync();
        var db = database.DbContext;
        await db.Database.OpenConnectionAsync();
        await using var command = db.Database.GetDbConnection().CreateCommand();
        command.CommandText = db.IsPostgresProvider ? "SHOW session_replication_role"
            : db.Database.IsSqlServer()
                ? "SELECT COUNT(*) FROM sys.foreign_keys WHERE name = 'FK_TaskComments_TaskItems_TaskId' AND is_disabled = 0 AND is_not_trusted = 0"
                : "PRAGMA foreign_keys";
        Assert.Equal(db.IsPostgresProvider ? "origin" : "1", Convert.ToString(await command.ExecuteScalarAsync()));
    }

    [Fact]
    public async Task FreshDatabase_RejectsOrphanedTaskComment()
    {
        await using var database = await FreshDatabase.CreateAsync();
        await database.AssertViolationAsync(PostgresErrorCodes.ForeignKeyViolation, $"""
            INSERT INTO "TaskComments" ("TaskId", "CommentText", "CreatedAt")
            VALUES (999999, 'orphan', {DateTime.UtcNow});
            """);
    }

    [Fact]
    public async Task FreshDatabase_CascadesOwnedRowsAndRestrictsUsedLookups()
    {
        await using var database = await FreshDatabase.CreateAsync();
        var now = DateTime.UtcNow;
        var taskType = CreateLookup<TaskType>("ERROR", "Error", now);
        var taskStatus = CreateLookup<Ligare.Core.Data.TaskStatus>("ACTIVE", "Active", now);
        var task = new TaskItem
        {
            Title = "Integrity test",
            TaskListId = database.DefaultTaskListId,
            TaskType = taskType,
            TaskStatus = taskStatus,
            CreatedAt = now,
            UpdatedAt = now,
            Comments =
            [
                new TaskComment
                {
                    CommentText = "Owned comment",
                    CreatedAt = now
                }
            ]
        };

        database.DbContext.TaskItems.Add(task);
        await database.DbContext.SaveChangesAsync();

        await database.AssertViolationAsync(PostgresErrorCodes.ForeignKeyViolation,
            $"DELETE FROM \"TaskTypes\" WHERE \"Id\" = {taskType.Id}");
        await database.DbContext.Database.ExecuteSqlAsync($"DELETE FROM \"TaskItems\" WHERE \"Id\" = {task.Id}");

        database.DbContext.ChangeTracker.Clear();
        Assert.False(await database.DbContext.TaskComments.AnyAsync(comment => comment.TaskId == task.Id));
    }

    [Fact]
    public async Task FreshDatabase_EnforcesUniqueAndCheckConstraints()
    {
        await using var database = await FreshDatabase.CreateAsync();
        var now = DateTime.UtcNow;
        var taskType = CreateLookup<TaskType>("ERROR", "Error", now);
        var taskStatus = CreateLookup<Ligare.Core.Data.TaskStatus>("ACTIVE", "Active", now);
        var relationType = CreateLookup<TaskRelationType>("RELATED_TO", "Related to", now);
        relationType.ReverseName = "Related to";
        var task = new TaskItem
        {
            Title = "Constraint test",
            TaskListId = database.DefaultTaskListId,
            TaskType = taskType,
            TaskStatus = taskStatus,
            CreatedAt = now,
            UpdatedAt = now,
            WaitingTargets =
            [
                new TaskWaitingFor
                {
                    Label = "First target",
                    WaitingSince = now,
                    CreatedAt = now,
                    UpdatedAt = now
                }
            ]
        };

        database.DbContext.AddRange(task, relationType);
        await database.DbContext.SaveChangesAsync();

        await database.AssertViolationAsync(PostgresErrorCodes.UniqueViolation, $"""
            INSERT INTO "TaskWaitingFors" ("TaskId", "Label", "WaitingSince", "CreatedAt", "UpdatedAt")
            VALUES ({task.Id}, 'Second target', {now}, {now}, {now});
            """);

        await database.AssertViolationAsync(PostgresErrorCodes.CheckViolation, $"""
            INSERT INTO "TaskRelations" ("SourceTaskId", "TargetTaskId", "TaskRelationTypeId", "CreatedAt")
            VALUES ({task.Id}, {task.Id}, {relationType.Id}, {now});
            """);
    }

    private static TLookup CreateLookup<TLookup>(string code, string name, DateTime now)
        where TLookup : LookupEntity, new()
    {
        return new TLookup
        {
            Code = code,
            Name = name,
            IsActive = true,
            IsSystem = true,
            CreatedAt = now,
            UpdatedAt = now
        };
    }

    private sealed class FreshDatabase(TestStore store, AppDbContext dbContext, int defaultTaskListId) : IAsyncDisposable
    {
        public AppDbContext DbContext { get; } = dbContext;
        public int DefaultTaskListId { get; } = defaultTaskListId;

        public async Task AssertViolationAsync(string postgresCode, FormattableString sql)
        {
            Task Execute() => DbContext.Database.ExecuteSqlAsync(sql);
            if (DbContext.IsPostgresProvider)
                Assert.Equal(postgresCode, (await Assert.ThrowsAsync<PostgresException>(Execute)).SqlState);
            else if (DbContext.Database.IsSqlServer())
            {
                var error = await Assert.ThrowsAsync<SqlException>(Execute);
                if (postgresCode == PostgresErrorCodes.UniqueViolation)
                    Assert.Equal(2601, error.Number);
                else
                    Assert.Equal(547, error.Number);
            }
            else
                Assert.Equal(19, (await Assert.ThrowsAsync<SqliteException>(Execute)).SqliteErrorCode);
        }

        public static async Task<FreshDatabase> CreateAsync()
        {
            var store = new TestStore();
            var (dbContext, defaultListId) = await store.CreateWorkspaceAsync();
            return new FreshDatabase(store, dbContext, defaultListId);
        }

        public async ValueTask DisposeAsync()
        {
            await DbContext.DisposeAsync();
            await store.DisposeAsync();
        }
    }
}
