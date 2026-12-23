using Microsoft.EntityFrameworkCore;
using Ligare.Core.Services;

namespace Ligare.Tests;

public sealed class TaskValidationTests
{
    [Fact]
    public async Task TaskListSearch_IsCaseInsensitiveAcrossUnicodeFieldsAndTreatsWildcardsLiterally()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = database.Tasks;

        var titleMatch = await service.CreateAsync(
            new TaskSaveRequest(
                null,
                "Æblegrød til Mødet i Ålborg",
                "REQUEST",
                "Plain body",
                "MARKDOWN",
                "NORMAL",
                null,
                "REF-100",
                null,
                null),
            CancellationToken.None);

        var metadataMatch = await service.CreateAsync(
            new TaskSaveRequest(
                null,
                "Routine review",
                "REQUEST",
                "Indeholder Øvrige Noter med 100% dækning og foo_bar nøgle",
                "MARKDOWN",
                "NORMAL",
                "EMAIL",
                "Kilde-ÆØÅ-42",
                null,
                null,
                ActiveWaitingForLabel: null,
                Tags: ["Årsplan-Tag"],
                Owner: "Søren Dalby",
                Responsible: "Bjørn Kærsgaard"),
            CancellationToken.None);

        _ = await service.CreateAsync(
            new TaskSaveRequest(
                null,
                "Unrelated task with 1000 items and fooxbar text",
                "REQUEST",
                "Nothing matching",
                "MARKDOWN",
                "NORMAL",
                null,
                null,
                null,
                null),
            CancellationToken.None);

        async Task<int[]> SearchIdsAsync(string term)
        {
            var items = await service.ListAsync(
                new TaskListRequest("active", Search: term),
                CancellationToken.None);
            return items.Select(item => item.Id).ToArray();
        }

        Assert.Equal([titleMatch.Id], await SearchIdsAsync("æblegrød til mødet i ålborg"));
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("øvrige noter"));
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("kilde-æøå-42"));
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("SØREN DALBY"));
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("bjørn kærsgaard"));
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("årsplan-tag"));

        // SQL LIKE wildcards '%' and '_' must match literally, not match "1000" or "fooxbar".
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("100%"));
        Assert.Equal([metadataMatch.Id], await SearchIdsAsync("FOO_BAR"));
    }

    [Fact]
    public async Task InactiveLookups_CannotBeAssignedToNewOrChangedFieldsButRemainValidWhenUnchangedOnExistingTasks()
    {
        await using var database = await TestDatabase.CreateAsync();
        var db = database.DbContext;
        var service = database.Tasks;

        // Create custom active type & priority, assign them to an existing task, then deactivate both
        // (plus deactivate an unused TaskSource).
        await service.CreateLookupAsync(
            new LookupCreateRequest("taskTypes", "LEGACY_TYPE", "Legacy type", null, 95, true, false, "#112233", "#ffffff"),
            CancellationToken.None);
        await service.CreateLookupAsync(
            new LookupCreateRequest("taskPriorities", "LEGACY_PRIO", "Legacy priority", null, 95, true, false, "#332211", "#ffffff"),
            CancellationToken.None);

        var existingTask = await service.CreateAsync(
            new TaskSaveRequest(
                null,
                "Historical task with soon-inactive lookups",
                "LEGACY_TYPE",
                "<p>Initial</p>",
                "HTML",
                "LEGACY_PRIO",
                "EMAIL",
                null,
                null,
                null),
            CancellationToken.None);

        await service.UpdateLookupAsync(
            new LookupUpdateRequest("taskTypes", "LEGACY_TYPE", "Legacy type", null, 95, IsActive: false, IsSelected: false, "#112233", "#ffffff"),
            CancellationToken.None);
        await service.UpdateLookupAsync(
            new LookupUpdateRequest("taskPriorities", "LEGACY_PRIO", "Legacy priority", null, 95, IsActive: false, IsSelected: false, "#332211", "#ffffff"),
            CancellationToken.None);

        var deactivatedSource = await db.TaskSources.FirstAsync(source => source.Code != "EMAIL");
        var deactivatedSourceCode = deactivatedSource.Code;
        deactivatedSource.IsActive = false;
        await db.SaveChangesAsync();

        // 1. New tasks cannot select inactive TaskType, TaskPriority, or TaskSource (DATA_MODEL.md line 48).
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(
                new TaskSaveRequest(null, "New with inactive type", "LEGACY_TYPE", null, "HTML", "NORMAL", null, null, null, null),
                CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(
                new TaskSaveRequest(null, "New with inactive priority", "REQUEST", null, "HTML", "LEGACY_PRIO", null, null, null, null),
                CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.CreateAsync(
                new TaskSaveRequest(null, "New with inactive source", "REQUEST", null, "HTML", "NORMAL", deactivatedSourceCode, null, null, null),
                CancellationToken.None));

        // 2. Another active task cannot be switched to an inactive TaskType, TaskPriority, or TaskSource.
        var otherActive = await service.CreateAsync(
            new TaskSaveRequest(null, "Normal task", "REQUEST", null, "HTML", "NORMAL", null, null, null, null),
            CancellationToken.None);

        await Assert.ThrowsAsync<ValidationException>(() =>
            service.UpdateAsync(
                new TaskSaveRequest(otherActive.Id, "Switch type", "LEGACY_TYPE", null, "HTML", "NORMAL", null, null, null, null),
                CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.UpdateAsync(
                new TaskSaveRequest(otherActive.Id, "Switch prio", "REQUEST", null, "HTML", "LEGACY_PRIO", null, null, null, null),
                CancellationToken.None));
        await Assert.ThrowsAsync<ValidationException>(() =>
            service.UpdateAsync(
                new TaskSaveRequest(otherActive.Id, "Switch source", "REQUEST", null, "HTML", "NORMAL", deactivatedSourceCode, null, null, null),
                CancellationToken.None));

        // 3. Existing task ALREADY holding LEGACY_TYPE and LEGACY_PRIO remains valid when editing Title/Body (DATA_MODEL.md line 52).
        var updatedExisting = await service.UpdateAsync(
            new TaskSaveRequest(
                existingTask.Id,
                "Updated title while keeping historical lookups",
                "LEGACY_TYPE",
                "<p>Updated body</p>",
                "HTML",
                "LEGACY_PRIO",
                "EMAIL",
                null,
                null,
                null),
            CancellationToken.None);
        Assert.Equal("Updated title while keeping historical lookups", updatedExisting.Title);
        Assert.Equal("LEGACY_TYPE", updatedExisting.TaskTypeCode);
        Assert.Equal("LEGACY_PRIO", updatedExisting.TaskPriorityCode);
    }

    [Fact]
    public async Task TaskServiceListAsync_RejectsInvalidViewNamesAndNonPositiveTaskListIds()
    {
        await using var database = await TestDatabase.CreateAsync();
        var service = database.Tasks;

        var invalidView = await Assert.ThrowsAsync<ValidationException>(() =>
            service.ListAsync(new TaskListRequest("cancelled"), CancellationToken.None));
        Assert.Equal("view", invalidView.Field);

        var zeroListId = await Assert.ThrowsAsync<ValidationException>(() =>
            service.ListAsync(new TaskListRequest("active", TaskListId: 0), CancellationToken.None));
        Assert.Equal("taskListId", zeroListId.Field);

        var negativeListId = await Assert.ThrowsAsync<ValidationException>(() =>
            service.ListAsync(new TaskListRequest("active", TaskListId: -3), CancellationToken.None));
        Assert.Equal("taskListId", negativeListId.Field);

        string?[] validViews =
        [
            null, "active", "ready", "starred", "attention", "actnow",
            "urgent", "waiting", "overdue", "completed", "all", "trash"
        ];
        foreach (var validView in validViews)
        {
            var result = await service.ListAsync(new TaskListRequest(validView), CancellationToken.None);
            Assert.NotNull(result);
        }
    }
}
