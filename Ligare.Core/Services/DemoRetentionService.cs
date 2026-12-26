using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Ligare.Core.Data;
using Ligare.Core.Options;

namespace Ligare.Core.Services;

public sealed class DemoRetentionService(
    AppDbContext dbContext,
    IOptions<DemoOptions> demoOptions,
    IAttachmentStorage attachmentStorage,
    IAppPreferencePathProvider preferencePathProvider,
    TimeProvider timeProvider,
    ILogger<DemoRetentionService> logger)
{
    private const string DemoAckKey = "demoRetentionAcknowledgedUtc";
    private static readonly TimeSpan SweepInterval = TimeSpan.FromMinutes(15);
    private static readonly SemaphoreSlim SweepLock = new(1, 1);
    private static DateTimeOffset _lastSweepUtc = DateTimeOffset.MinValue;

    public async Task<int> RunSweepAsync(bool force = false, CancellationToken cancellationToken = default)
    {
        var options = demoOptions.Value;
        if (!options.IsEnabled)
        {
            return 0;
        }

        await SweepLock.WaitAsync(cancellationToken);
        try
        {
            var nowOffset = timeProvider.GetUtcNow();
            if (!force && nowOffset - _lastSweepUtc < SweepInterval)
            {
                return 0;
            }

            _lastSweepUtc = nowOffset;
            var cutoffUtc = nowOffset.UtcDateTime.AddDays(-options.UserRetentionDays);

            var expiredUserIds = await dbContext.Users
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(u => !u.IsSystemAdmin && u.CreatedUtc <= cutoffUtc)
                .Select(u => u.Id)
                .ToListAsync(cancellationToken);

            if (expiredUserIds.Count == 0)
            {
                return 0;
            }

            var expiredSet = expiredUserIds.ToHashSet();

            var ownerMemberships = await dbContext.WorkspaceMembers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.Role == WorkspaceRoles.Owner)
                .Join(
                    dbContext.Users.IgnoreQueryFilters().AsNoTracking(),
                    m => m.UserId,
                    u => u.Id,
                    (m, u) => new { m.WorkspaceId, m.UserId, u.IsSystemAdmin })
                .ToListAsync(cancellationToken);

            var workspaceIdsToDelete = ownerMemberships
                .GroupBy(x => x.WorkspaceId)
                .Where(g => g.Any(x => expiredSet.Contains(x.UserId)) && !g.Any(x => x.IsSystemAdmin))
                .Select(g => g.Key)
                .ToList();

            List<string> storageKeys = [];

            await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

            if (workspaceIdsToDelete.Count > 0)
            {
                storageKeys = await dbContext.TaskAttachments
                    .IgnoreQueryFilters()
                    .AsNoTracking()
                    .Where(a => a.Task != null
                        && workspaceIdsToDelete.Contains(a.Task.WorkspaceId)
                        && a.StorageKey != null
                        && a.StorageKey != string.Empty)
                    .Select(a => a.StorageKey!)
                    .ToListAsync(cancellationToken);

                var relations = await dbContext.TaskRelations
                    .IgnoreQueryFilters()
                    .Where(r => (r.SourceTask != null && workspaceIdsToDelete.Contains(r.SourceTask.WorkspaceId))
                        || (r.TargetTask != null && workspaceIdsToDelete.Contains(r.TargetTask.WorkspaceId)))
                    .ToListAsync(cancellationToken);
                if (relations.Count > 0)
                {
                    dbContext.TaskRelations.RemoveRange(relations);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                var tasks = await dbContext.TaskItems
                    .IgnoreQueryFilters()
                    .Where(t => workspaceIdsToDelete.Contains(t.WorkspaceId))
                    .ToListAsync(cancellationToken);
                if (tasks.Count > 0)
                {
                    dbContext.TaskItems.RemoveRange(tasks);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                var taskLists = await dbContext.TaskLists
                    .IgnoreQueryFilters()
                    .Where(l => workspaceIdsToDelete.Contains(l.WorkspaceId))
                    .ToListAsync(cancellationToken);
                if (taskLists.Count > 0)
                {
                    dbContext.TaskLists.RemoveRange(taskLists);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                var taskTags = await dbContext.TaskTags
                    .IgnoreQueryFilters()
                    .Where(t => workspaceIdsToDelete.Contains(t.WorkspaceId))
                    .ToListAsync(cancellationToken);
                if (taskTags.Count > 0)
                {
                    dbContext.TaskTags.RemoveRange(taskTags);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }

                var workspaces = await dbContext.Workspaces
                    .IgnoreQueryFilters()
                    .Where(w => workspaceIdsToDelete.Contains(w.Id))
                    .ToListAsync(cancellationToken);
                if (workspaces.Count > 0)
                {
                    dbContext.Workspaces.RemoveRange(workspaces);
                    await dbContext.SaveChangesAsync(cancellationToken);
                }
            }

            var users = await dbContext.Users
                .IgnoreQueryFilters()
                .Where(u => expiredUserIds.Contains(u.Id))
                .ToListAsync(cancellationToken);
            if (users.Count > 0)
            {
                dbContext.Users.RemoveRange(users);
                await dbContext.SaveChangesAsync(cancellationToken);
            }

            await transaction.CommitAsync(cancellationToken);

            foreach (var key in storageKeys)
            {
                try
                {
                    await attachmentStorage.DeleteAsync(key, cancellationToken);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to delete demo attachment file for storage key {StorageKey}.", key);
                }
            }

            foreach (var userId in expiredUserIds)
            {
                try
                {
                    preferencePathProvider.DeletePreferencesFileForUser(userId);
                }
                catch (Exception ex)
                {
                    logger.LogWarning(ex, "Failed to delete demo preference file for user {UserId}.", userId);
                }
            }

            logger.LogInformation(
                "Demo retention sweep deleted {UserCount} expired user(s) and {WorkspaceCount} workspace(s).",
                users.Count,
                workspaceIdsToDelete.Count);

            return users.Count;
        }
        finally
        {
            SweepLock.Release();
        }
    }

    public async Task<bool> IsUserExpiredAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var options = demoOptions.Value;
        if (!options.IsEnabled)
        {
            return false;
        }

        var cutoffUtc = timeProvider.GetUtcNow().UtcDateTime.AddDays(-options.UserRetentionDays);
        return await dbContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AnyAsync(u => u.Id == userId && !u.IsSystemAdmin && u.CreatedUtc <= cutoffUtc, cancellationToken);
    }

    public async Task<DemoUserStatusDto?> GetUserDemoStatusAsync(
        Guid userId,
        Guid? activeWorkspaceId,
        CancellationToken cancellationToken = default)
    {
        var options = demoOptions.Value;
        if (!options.IsEnabled)
        {
            return null;
        }

        var user = await dbContext.Users
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(u => u.Id == userId)
            .Select(u => new { u.IsSystemAdmin, u.CreatedUtc })
            .FirstOrDefaultAsync(cancellationToken);

        if (user is null)
        {
            return null;
        }

        var retentionDays = options.UserRetentionDays;
        DateTime? userExpiresUtc = user.IsSystemAdmin
            ? null
            : DateTime.SpecifyKind(user.CreatedUtc, DateTimeKind.Utc).AddDays(retentionDays);

        DateTime? activeWorkspaceExpiresUtc = null;
        if (activeWorkspaceId is Guid wsId)
        {
            var owners = await dbContext.WorkspaceMembers
                .IgnoreQueryFilters()
                .AsNoTracking()
                .Where(m => m.WorkspaceId == wsId && m.Role == WorkspaceRoles.Owner)
                .Join(
                    dbContext.Users.IgnoreQueryFilters().AsNoTracking(),
                    m => m.UserId,
                    u => u.Id,
                    (_, u) => new { u.IsSystemAdmin, u.CreatedUtc })
                .ToListAsync(cancellationToken);

            if (owners.Count > 0 && !owners.Any(o => o.IsSystemAdmin))
            {
                activeWorkspaceExpiresUtc = DateTime.SpecifyKind(owners.Min(o => o.CreatedUtc), DateTimeKind.Utc)
                    .AddDays(retentionDays);
            }
        }

        var requiresAcknowledgement = !user.IsSystemAdmin && !await HasAcknowledgedAsync(userId, cancellationToken);

        return new DemoUserStatusDto(
            Enabled: true,
            RetentionDays: retentionDays,
            MaxInvitedUsersPerUser: Math.Max(0, options.MaxInvitedUsersPerUser),
            IsExempt: user.IsSystemAdmin,
            UserExpiresUtc: userExpiresUtc,
            ActiveWorkspaceExpiresUtc: activeWorkspaceExpiresUtc,
            RequiresAcknowledgement: requiresAcknowledgement);
    }

    public async Task AcknowledgeAsync(Guid userId, CancellationToken cancellationToken = default)
    {
        var pref = await dbContext.UserPreferences
            .FirstOrDefaultAsync(p => p.UserId == userId, cancellationToken);

        JsonObject root;
        if (pref is null)
        {
            root = new JsonObject();
            pref = new UserPreference
            {
                UserId = userId,
                PreferencesJson = "{}",
                UpdatedUtc = DateTime.UtcNow
            };
            dbContext.UserPreferences.Add(pref);
        }
        else
        {
            try
            {
                root = JsonNode.Parse(pref.PreferencesJson) as JsonObject ?? new JsonObject();
            }
            catch (JsonException)
            {
                root = new JsonObject();
            }
        }

        root[DemoAckKey] = timeProvider.GetUtcNow().UtcDateTime.ToString("O");
        pref.PreferencesJson = root.ToJsonString();
        pref.UpdatedUtc = DateTime.UtcNow;
        await dbContext.SaveChangesAsync(cancellationToken);
    }

    private async Task<bool> HasAcknowledgedAsync(Guid userId, CancellationToken cancellationToken)
    {
        var json = await dbContext.UserPreferences
            .AsNoTracking()
            .Where(p => p.UserId == userId)
            .Select(p => p.PreferencesJson)
            .FirstOrDefaultAsync(cancellationToken);

        if (string.IsNullOrWhiteSpace(json))
        {
            return false;
        }

        try
        {
            using var doc = JsonDocument.Parse(json);
            return doc.RootElement.ValueKind == JsonValueKind.Object
                && doc.RootElement.TryGetProperty(DemoAckKey, out var prop)
                && prop.ValueKind == JsonValueKind.String
                && !string.IsNullOrWhiteSpace(prop.GetString());
        }
        catch (JsonException)
        {
            return false;
        }
    }
}

public sealed record DemoUserStatusDto(
    bool Enabled,
    int RetentionDays,
    int MaxInvitedUsersPerUser,
    bool IsExempt,
    DateTime? UserExpiresUtc,
    DateTime? ActiveWorkspaceExpiresUtc,
    bool RequiresAcknowledgement);
