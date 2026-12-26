using Microsoft.EntityFrameworkCore;
using Ligare.Core.Data;

namespace Ligare.Core.Services;

public sealed class WorkspaceImportExportService(
    AppDbContext dbContext,
    WorkspaceService workspaceService,
    HtmlSanitizerService htmlSanitizer,
    WorkspaceRevisions revisions,
    TimeProvider timeProvider)
{
    public const int CurrentExportVersion = 1;

    public async Task<WorkspaceExportDocument> ExportAsync(
        Guid workspaceId,
        CancellationToken cancellationToken = default)
    {
        var workspace = await dbContext.Workspaces
            .IgnoreQueryFilters()
            .AsNoTracking()
            .SingleOrDefaultAsync(w => w.Id == workspaceId, cancellationToken);

        var lists = await dbContext.TaskLists
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(l => l.WorkspaceId == workspaceId)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .Select(l => new WorkspaceExportList(l.Id, l.Name, l.SortOrder))
            .ToListAsync(cancellationToken);

        var tasks = await dbContext.TaskItems
            .IgnoreQueryFilters()
            .AsNoTracking()
            .AsSplitQuery()
            .Where(t => t.WorkspaceId == workspaceId)
            .OrderBy(t => t.Id)
            .Select(t => new WorkspaceExportTask
            {
                Id = t.Id,
                TaskListId = t.TaskListId,
                Title = t.Title,
                Body = t.Body,
                TaskTypeCode = t.TaskType != null ? t.TaskType.Code : null,
                TaskStatusCode = t.TaskStatus != null ? t.TaskStatus.Code : null,
                TaskPriorityCode = t.TaskPriority != null ? t.TaskPriority.Code : null,
                TaskSourceCode = t.TaskSource != null ? t.TaskSource.Code : null,
                BodyFormatCode = t.BodyFormat != null ? t.BodyFormat.Code : null,
                SourceReference = t.SourceReference,
                SourceUrl = t.SourceUrl,
                Owner = t.Owner,
                Responsible = t.Responsible,
                AssignedToUserId = t.AssignedToUserId,
                Deadline = t.Deadline,
                IsStarred = t.IsStarred,
                StarredAt = t.StarredAt,
                CreatedAt = t.CreatedAt,
                UpdatedAt = t.UpdatedAt,
                ActivatedAt = t.ActivatedAt,
                WaitingSince = t.WaitingSince,
                CompletedAt = t.CompletedAt,
                CancelledAt = t.CancelledAt,
                DeletedAt = t.DeletedAt,
                Tags = t.Tags
                    .Where(tt => tt.TaskTag != null)
                    .OrderBy(tt => tt.TaskTag!.Value)
                    .Select(tt => tt.TaskTag!.Value)
                    .ToList(),
                Checklist = t.ChecklistItems
                    .OrderBy(c => c.SortOrder)
                    .ThenBy(c => c.Id)
                    .Select(c => new WorkspaceExportChecklistItem(c.Text, c.IsCompleted))
                    .ToList(),
                Comments = t.Comments
                    .OrderBy(c => c.CreatedAt)
                    .ThenBy(c => c.Id)
                    .Select(c => new WorkspaceExportComment(c.AuthorName, c.CommentText, c.CreatedAt))
                    .ToList(),
                History = t.LogEntries
                    .OrderBy(l => l.CreatedAt)
                    .ThenBy(l => l.Id)
                    .Select(l => new WorkspaceExportHistoryItem(
                        l.AuthorName,
                        l.Message,
                        l.CreatedAt,
                        l.TaskLogType != null ? l.TaskLogType.Code : null,
                        l.OldValue,
                        l.NewValue))
                    .ToList(),
                WaitingTargets = t.WaitingTargets
                    .OrderBy(w => w.WaitingSince)
                    .ThenBy(w => w.Id)
                    .Select(w => new WorkspaceExportWaitingTarget(
                        w.Label,
                        w.WaitingSince,
                        w.ResolvedAt,
                        w.CreatedAt,
                        w.UpdatedAt))
                    .ToList()
            })
            .ToListAsync(cancellationToken);

        var relations = await dbContext.TaskRelations
            .IgnoreQueryFilters()
            .AsNoTracking()
            .Where(r => r.SourceTask != null
                && r.TargetTask != null
                && r.SourceTask.WorkspaceId == workspaceId
                && r.TargetTask.WorkspaceId == workspaceId
                && r.TaskRelationType != null)
            .OrderBy(r => r.Id)
            .Select(r => new WorkspaceExportRelation(
                r.SourceTaskId,
                r.TargetTaskId,
                r.TaskRelationType!.Code))
            .ToListAsync(cancellationToken);

        var appVersion = typeof(WorkspaceImportExportService).Assembly.GetName().Version?.ToString(3) ?? "2.0.0";

        return new WorkspaceExportDocument(
            ExportVersion: CurrentExportVersion,
            AppVersion: appVersion,
            ExportedAtUtc: timeProvider.GetUtcNow().UtcDateTime,
            Workspace: workspace is null ? null : new WorkspaceExportMetadata(workspace.Id, workspace.Name, workspace.Slug),
            Lists: lists,
            Tasks: tasks,
            Relations: relations);
    }

    public async Task<WorkspaceImportResult> ImportIntoNewWorkspaceAsync(
        Guid ownerUserId,
        string? workspaceName,
        WorkspaceExportDocument? document,
        CancellationToken cancellationToken = default)
    {
        var doc = ValidateDocument(document);
        var resolvedName = string.IsNullOrWhiteSpace(workspaceName)
            ? doc.Workspace?.Name?.Trim()
            : workspaceName.Trim();

        if (string.IsNullOrWhiteSpace(resolvedName))
        {
            throw new ValidationException("Workspace name is required.", "name");
        }

        var workspace = await workspaceService.CreateSharedWorkspaceAsync(ownerUserId, resolvedName, cancellationToken);
        var summary = await ImportIntoWorkspaceCoreAsync(
            workspace.Id,
            doc,
            replaceDefaultEmptyList: true,
            cancellationToken);

        revisions.MarkChanged(workspace.Id);
        return new WorkspaceImportResult(workspace, summary.ImportedLists, summary.ImportedTasks, summary.ImportedRelations);
    }

    public async Task<WorkspaceImportSummary> ImportIntoExistingWorkspaceAsync(
        Guid workspaceId,
        WorkspaceExportDocument? document,
        CancellationToken cancellationToken = default)
    {
        var doc = ValidateDocument(document);
        var summary = await ImportIntoWorkspaceCoreAsync(
            workspaceId,
            doc,
            replaceDefaultEmptyList: false,
            cancellationToken);

        revisions.MarkChanged(workspaceId);
        return summary;
    }

    private static WorkspaceExportDocument ValidateDocument(WorkspaceExportDocument? document)
    {
        if (document is null)
        {
            throw new ValidationException("Import JSON payload is required.", "data");
        }

        if (document.ExportVersion != CurrentExportVersion)
        {
            throw new ValidationException(
                $"Unsupported export version '{document.ExportVersion}'. Supported version is {CurrentExportVersion}.",
                "exportVersion");
        }

        return document;
    }

    private async Task<WorkspaceImportSummary> ImportIntoWorkspaceCoreAsync(
        Guid workspaceId,
        WorkspaceExportDocument doc,
        bool replaceDefaultEmptyList,
        CancellationToken cancellationToken)
    {
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var exportLists = doc.Lists ?? [];
        var exportTasks = doc.Tasks ?? [];
        var exportRelations = doc.Relations ?? [];

        var taskTypes = await dbContext.TaskTypes.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var taskStatuses = await dbContext.TaskStatuses.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var taskPriorities = await dbContext.TaskPriorities.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var taskSources = await dbContext.TaskSources.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var bodyFormats = await dbContext.BodyFormats.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var relationTypes = await dbContext.TaskRelationTypes.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);
        var logTypes = await dbContext.TaskLogTypes.AsNoTracking().OrderBy(l => l.SortOrder).ThenBy(l => l.Id).ToListAsync(cancellationToken);

        var typeMap = taskTypes.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);
        var statusMap = taskStatuses.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);
        var priorityMap = taskPriorities.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);
        var sourceMap = taskSources.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);
        var formatMap = bodyFormats.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);
        var relationTypeMap = relationTypes.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);
        var logTypeMap = logTypes.ToDictionary(l => l.Code, StringComparer.OrdinalIgnoreCase);

        var defaultType = taskTypes.FirstOrDefault(l => l.IsActive) ?? taskTypes.First();
        var defaultStatus = taskStatuses.FirstOrDefault(l => l.IsActive) ?? taskStatuses.First();
        var defaultFormat = formatMap.TryGetValue("HTML", out var htmlFmt) ? htmlFmt : bodyFormats.FirstOrDefault();
        var defaultLogType = logTypeMap.TryGetValue(TaskLogTypeCodes.TaskUpdated, out var updatedLog)
            ? updatedLog
            : logTypes.FirstOrDefault();

        await using var transaction = await dbContext.Database.BeginTransactionAsync(cancellationToken);

        var existingLists = await dbContext.TaskLists
            .IgnoreQueryFilters()
            .Where(l => l.WorkspaceId == workspaceId)
            .OrderBy(l => l.SortOrder)
            .ThenBy(l => l.Id)
            .ToListAsync(cancellationToken);

        var listsByName = existingLists
            .GroupBy(l => l.Name, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        if (replaceDefaultEmptyList && exportLists.Count > 0 && existingLists.Count == 1)
        {
            var onlyList = existingLists[0];
            var hasTasks = await dbContext.TaskItems
                .IgnoreQueryFilters()
                .AnyAsync(t => t.WorkspaceId == workspaceId && t.TaskListId == onlyList.Id, cancellationToken);
            var matchesExportName = exportLists.Any(l => string.Equals(l.Name?.Trim(), onlyList.Name, StringComparison.OrdinalIgnoreCase));
            if (!hasTasks && !matchesExportName)
            {
                dbContext.TaskLists.Remove(onlyList);
                listsByName.Remove(onlyList.Name);
                existingLists.Clear();
                await dbContext.SaveChangesAsync(cancellationToken);
            }
        }

        var nextSortOrder = existingLists.Count > 0 ? existingLists.Max(l => l.SortOrder) + 1 : 0;
        var listIdMap = new Dictionary<int, int>();
        var importedLists = 0;

        foreach (var srcList in exportLists.OrderBy(l => l.SortOrder).ThenBy(l => l.Id))
        {
            var name = string.IsNullOrWhiteSpace(srcList.Name) ? "Imported list" : srcList.Name.Trim();
            if (listsByName.TryGetValue(name, out var existing))
            {
                listIdMap[srcList.Id] = existing.Id;
                continue;
            }

            var createdList = new TaskList
            {
                WorkspaceId = workspaceId,
                Name = name,
                SortOrder = nextSortOrder++,
                CreatedAt = now,
                UpdatedAt = now
            };
            dbContext.TaskLists.Add(createdList);
            await dbContext.SaveChangesAsync(cancellationToken);
            listsByName[name] = createdList;
            existingLists.Add(createdList);
            listIdMap[srcList.Id] = createdList.Id;
            importedLists++;
        }

        int fallbackListId;
        if (existingLists.Count > 0)
        {
            fallbackListId = existingLists[0].Id;
        }
        else
        {
            var defaultList = new TaskList
            {
                WorkspaceId = workspaceId,
                Name = "Tasks",
                SortOrder = 0,
                CreatedAt = now,
                UpdatedAt = now
            };
            dbContext.TaskLists.Add(defaultList);
            await dbContext.SaveChangesAsync(cancellationToken);
            fallbackListId = defaultList.Id;
            importedLists++;
        }

        var existingTags = await dbContext.TaskTags
            .IgnoreQueryFilters()
            .Where(t => t.WorkspaceId == workspaceId)
            .ToListAsync(cancellationToken);
        var tagsByValue = existingTags
            .GroupBy(t => t.Value, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

        var neededTagValues = exportTasks
            .SelectMany(t => t.Tags ?? [])
            .Select(v => v?.Trim())
            .Where(v => !string.IsNullOrWhiteSpace(v))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

        foreach (var tagValue in neededTagValues)
        {
            if (tagsByValue.ContainsKey(tagValue!))
            {
                continue;
            }

            var tag = new TaskTag
            {
                WorkspaceId = workspaceId,
                Value = tagValue!
            };
            dbContext.TaskTags.Add(tag);
            tagsByValue[tagValue!] = tag;
        }

        if (neededTagValues.Count > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        var taskIdMap = new Dictionary<int, int>();
        var importedTasks = 0;

        foreach (var src in exportTasks)
        {
            var targetListId = listIdMap.TryGetValue(src.TaskListId, out var mappedListId)
                ? mappedListId
                : fallbackListId;

            var taskType = !string.IsNullOrWhiteSpace(src.TaskTypeCode) && typeMap.TryGetValue(src.TaskTypeCode, out var tType)
                ? tType
                : defaultType;
            var taskStatus = !string.IsNullOrWhiteSpace(src.TaskStatusCode) && statusMap.TryGetValue(src.TaskStatusCode, out var tStatus)
                ? tStatus
                : defaultStatus;
            var taskPriority = !string.IsNullOrWhiteSpace(src.TaskPriorityCode) && priorityMap.TryGetValue(src.TaskPriorityCode, out var tPriority)
                ? tPriority
                : null;
            var taskSource = !string.IsNullOrWhiteSpace(src.TaskSourceCode) && sourceMap.TryGetValue(src.TaskSourceCode, out var tSource)
                ? tSource
                : null;
            var bodyFormat = !string.IsNullOrWhiteSpace(src.BodyFormatCode) && formatMap.TryGetValue(src.BodyFormatCode, out var bFmt)
                ? bFmt
                : defaultFormat;

            var isHtml = bodyFormat is null || string.Equals(bodyFormat.Code, "HTML", StringComparison.OrdinalIgnoreCase);
            var body = string.IsNullOrEmpty(src.Body)
                ? src.Body
                : isHtml ? htmlSanitizer.Sanitize(src.Body) : src.Body;

            var createdAt = src.CreatedAt == default ? now : DateTime.SpecifyKind(src.CreatedAt, DateTimeKind.Utc);
            var updatedAt = src.UpdatedAt == default ? createdAt : DateTime.SpecifyKind(src.UpdatedAt, DateTimeKind.Utc);

            var task = new TaskItem
            {
                WorkspaceId = workspaceId,
                TaskListId = targetListId,
                Title = string.IsNullOrWhiteSpace(src.Title) ? "Untitled task" : src.Title.Trim(),
                Body = body,
                BodyFormatId = bodyFormat?.Id,
                TaskTypeId = taskType.Id,
                TaskStatusId = taskStatus.Id,
                TaskPriorityId = taskPriority?.Id,
                TaskSourceId = taskSource?.Id,
                SourceReference = src.SourceReference,
                SourceUrl = src.SourceUrl,
                Owner = src.Owner,
                Responsible = src.Responsible,
                AssignedToUserId = null,
                Deadline = src.Deadline,
                IsStarred = src.IsStarred,
                StarredAt = src.StarredAt,
                CreatedAt = createdAt,
                UpdatedAt = updatedAt,
                ActivatedAt = src.ActivatedAt,
                WaitingSince = src.WaitingSince,
                CompletedAt = src.CompletedAt,
                CancelledAt = src.CancelledAt,
                DeletedAt = src.DeletedAt
            };

            dbContext.TaskItems.Add(task);
            await dbContext.SaveChangesAsync(cancellationToken);

            taskIdMap[src.Id] = task.Id;
            importedTasks++;

            var taskTagIds = (src.Tags ?? [])
                .Select(v => v?.Trim())
                .Where(v => !string.IsNullOrWhiteSpace(v) && tagsByValue.ContainsKey(v!))
                .Select(v => tagsByValue[v!].Id)
                .Distinct();

            foreach (var tagId in taskTagIds)
            {
                dbContext.TaskTaskTags.Add(new TaskTaskTag
                {
                    TaskId = task.Id,
                    TaskTagId = tagId
                });
            }

            if (src.Checklist is { Count: > 0 })
            {
                for (var i = 0; i < src.Checklist.Count; i++)
                {
                    var item = src.Checklist[i];
                    if (string.IsNullOrWhiteSpace(item.Text))
                    {
                        continue;
                    }

                    dbContext.TaskChecklistItems.Add(new TaskChecklistItem
                    {
                        TaskId = task.Id,
                        Text = item.Text.Trim(),
                        SortOrder = i,
                        IsCompleted = item.IsCompleted,
                        CompletedAt = item.IsCompleted ? updatedAt : null,
                        CreatedAt = createdAt,
                        UpdatedAt = updatedAt
                    });
                }
            }

            if (src.Comments is { Count: > 0 })
            {
                foreach (var comment in src.Comments)
                {
                    if (string.IsNullOrWhiteSpace(comment.CommentText))
                    {
                        continue;
                    }

                    dbContext.TaskComments.Add(new TaskComment
                    {
                        TaskId = task.Id,
                        AuthorName = comment.AuthorName,
                        CommentText = comment.CommentText,
                        CreatedAt = comment.CreatedAt == default ? now : comment.CreatedAt
                    });
                }
            }

            if (src.History is { Count: > 0 } && defaultLogType is not null)
            {
                foreach (var entry in src.History)
                {
                    if (string.IsNullOrWhiteSpace(entry.Message))
                    {
                        continue;
                    }

                    var logType = !string.IsNullOrWhiteSpace(entry.LogTypeCode) && logTypeMap.TryGetValue(entry.LogTypeCode, out var lt)
                        ? lt
                        : defaultLogType;

                    dbContext.TaskLogEntries.Add(new TaskLogEntry
                    {
                        TaskId = task.Id,
                        TaskLogTypeId = logType.Id,
                        AuthorName = entry.AuthorName,
                        Message = entry.Message,
                        OldValue = entry.OldValue,
                        NewValue = entry.NewValue,
                        CreatedAt = entry.CreatedAt == default ? now : entry.CreatedAt
                    });
                }
            }

            if (src.WaitingTargets is { Count: > 0 })
            {
                foreach (var target in src.WaitingTargets)
                {
                    if (string.IsNullOrWhiteSpace(target.Label))
                    {
                        continue;
                    }

                    dbContext.TaskWaitingFors.Add(new TaskWaitingFor
                    {
                        TaskId = task.Id,
                        Label = target.Label.Trim(),
                        WaitingSince = target.WaitingSince == default ? createdAt : target.WaitingSince,
                        ResolvedAt = target.ResolvedAt,
                        CreatedAt = target.CreatedAt == default ? createdAt : target.CreatedAt,
                        UpdatedAt = target.UpdatedAt == default ? updatedAt : target.UpdatedAt
                    });
                }
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);

        var seenRelations = new HashSet<(int Source, int Target, int TypeId)>();
        var importedRelations = 0;

        foreach (var rel in exportRelations)
        {
            if (!taskIdMap.TryGetValue(rel.SourceTaskId, out var newSourceId)
                || !taskIdMap.TryGetValue(rel.TargetTaskId, out var newTargetId)
                || newSourceId == newTargetId
                || string.IsNullOrWhiteSpace(rel.RelationTypeCode)
                || !relationTypeMap.TryGetValue(rel.RelationTypeCode, out var relType))
            {
                continue;
            }

            if (!seenRelations.Add((newSourceId, newTargetId, relType.Id)))
            {
                continue;
            }

            dbContext.TaskRelations.Add(new TaskRelation
            {
                SourceTaskId = newSourceId,
                TargetTaskId = newTargetId,
                TaskRelationTypeId = relType.Id,
                CreatedAt = now
            });
            importedRelations++;
        }

        if (importedRelations > 0)
        {
            await dbContext.SaveChangesAsync(cancellationToken);
        }

        await transaction.CommitAsync(cancellationToken);
        return new WorkspaceImportSummary(workspaceId, importedLists, importedTasks, importedRelations);
    }
}

public sealed record WorkspaceExportDocument(
    int ExportVersion,
    string? AppVersion,
    DateTime ExportedAtUtc,
    WorkspaceExportMetadata? Workspace,
    List<WorkspaceExportList> Lists,
    List<WorkspaceExportTask> Tasks,
    List<WorkspaceExportRelation>? Relations = null);

public sealed record WorkspaceExportMetadata(Guid Id, string Name, string Slug);

public sealed record WorkspaceExportList(int Id, string Name, int SortOrder);

public sealed class WorkspaceExportTask
{
    public int Id { get; set; }
    public int TaskListId { get; set; }
    public string Title { get; set; } = string.Empty;
    public string? Body { get; set; }
    public string? TaskTypeCode { get; set; }
    public string? TaskStatusCode { get; set; }
    public string? TaskPriorityCode { get; set; }
    public string? TaskSourceCode { get; set; }
    public string? BodyFormatCode { get; set; }
    public string? SourceReference { get; set; }
    public string? SourceUrl { get; set; }
    public string? Owner { get; set; }
    public string? Responsible { get; set; }
    public Guid? AssignedToUserId { get; set; }
    public DateTime? Deadline { get; set; }
    public bool IsStarred { get; set; }
    public DateTime? StarredAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public DateTime? ActivatedAt { get; set; }
    public DateTime? WaitingSince { get; set; }
    public DateTime? CompletedAt { get; set; }
    public DateTime? CancelledAt { get; set; }
    public DateTime? DeletedAt { get; set; }
    public List<string> Tags { get; set; } = [];
    public List<WorkspaceExportChecklistItem> Checklist { get; set; } = [];
    public List<WorkspaceExportComment> Comments { get; set; } = [];
    public List<WorkspaceExportHistoryItem> History { get; set; } = [];
    public List<WorkspaceExportWaitingTarget> WaitingTargets { get; set; } = [];
}

public sealed record WorkspaceExportChecklistItem(string Text, bool IsCompleted);

public sealed record WorkspaceExportComment(string? AuthorName, string CommentText, DateTime CreatedAt);

public sealed record WorkspaceExportHistoryItem(
    string? AuthorName,
    string Message,
    DateTime CreatedAt,
    string? LogTypeCode = null,
    string? OldValue = null,
    string? NewValue = null);

public sealed record WorkspaceExportWaitingTarget(
    string Label,
    DateTime WaitingSince,
    DateTime? ResolvedAt,
    DateTime CreatedAt,
    DateTime UpdatedAt);

public sealed record WorkspaceExportRelation(int SourceTaskId, int TargetTaskId, string RelationTypeCode);

public sealed record WorkspaceImportSummary(
    Guid WorkspaceId,
    int ImportedLists,
    int ImportedTasks,
    int ImportedRelations);

public sealed record WorkspaceImportResult(
    WorkspaceDto Workspace,
    int ImportedLists,
    int ImportedTasks,
    int ImportedRelations);
