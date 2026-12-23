using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ModelContextProtocol.Client;
using ModelContextProtocol.Protocol;

namespace Ligare.Tests;

public sealed partial class WebIntegrationTests
{
    private static async Task<McpClient> ConnectMcpAsync(HttpClient owner, HttpClient http, string scopes)
    {
        using var token = await owner.PostAsJsonAsync("/api/tokens", new { name = "Test", scopes });
        token.EnsureSuccessStatusCode();
        var credentials = await token.Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credentials.GetProperty("rawToken").GetString());
        var transport = new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, http);
        return await McpClient.CreateAsync(transport);
    }

    [Fact]
    public async Task Mcp_ReadOnlyTokenCanListButCannotCreateLists()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var owner = factory.CreateClient();
        using var registration = await owner.PostAsJsonAsync("/api/auth/register", new
        {
            email = "reader@example.com", password = "Password123!", displayName = "Reader"
        });
        registration.EnsureSuccessStatusCode();
        using var http = factory.CreateClient();
        await using var client = await ConnectMcpAsync(owner, http, "read");
        var denied = await client.CallToolAsync("task_list_create", new Dictionary<string, object?> { ["name"] = "Denied" });
        Assert.True(denied.IsError);
        var lists = await client.CallToolAsync("task_list_lists");
        Assert.False(lists.IsError == true);
        var text = Assert.IsType<TextContentBlock>(Assert.Single(lists.Content)).Text;
        var onlyList = Assert.Single(JsonSerializer.Deserialize<JsonElement>(text).EnumerateArray());
        Assert.Equal("Default list", onlyList.GetProperty("name").GetString());
    }

    [Fact]
    public async Task Mcp_ExercisesEveryAdvertisedToolAndRecoversFromErrors()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var owner = factory.CreateClient();
        using var registration = await owner.PostAsJsonAsync("/api/auth/register", new
        {
            email = "mcp@example.com", password = "Password123!", displayName = "MCP"
        });
        registration.EnsureSuccessStatusCode();
        using var http = factory.CreateClient();
        await using var client = await ConnectMcpAsync(owner, http, "read,write");
        var advertisedToolNames = (await client.ListToolsAsync()).Select(t => t.Name).ToHashSet(StringComparer.Ordinal);
        Assert.Equal(40, advertisedToolNames.Count);
        var index = await client.ReadResourceAsync("okf://todo/index.md");
        Assert.Contains("Ligare SQLite Database", Assert.IsType<TextResourceContents>(Assert.Single(index.Contents)).Text);
        var invokedTools = new HashSet<string>(StringComparer.Ordinal);

        async Task<string> InvokeAsync(string name, object arguments, bool expectError)
        {
            var args = JsonSerializer.SerializeToElement(arguments, JsonOptions)
                .Deserialize<Dictionary<string, object?>>(JsonOptions);
            var result = await client.CallToolAsync(name, args);
            var text = Assert.IsType<TextContentBlock>(Assert.Single(result.Content)).Text;
            Assert.True((result.IsError == true) == expectError, $"{name}: {text}");
            invokedTools.Add(name);
            return text;
        }

        async Task<JsonElement> CallToolAsync(string name, object arguments) =>
            JsonSerializer.Deserialize<JsonElement>(await InvokeAsync(name, arguments, false));

        Task<string> CallToolExpectingErrorAsync(string name, object arguments) =>
            InvokeAsync(name, arguments, true);

        // 1. Discovery: task_get_lookups & task_list_lists
        var lookups = await CallToolAsync("task_get_lookups", new { });
        Assert.Contains(
            lookups.GetProperty("taskTypes").EnumerateArray(),
            item => item.GetProperty("code").GetString() == "REQUEST");
        Assert.Contains(
            lookups.GetProperty("bodyFormats").EnumerateArray(),
            item => item.GetProperty("code").GetString() == "HTML");

        var initialLists = await CallToolAsync("task_list_lists", new { });
        var defaultList = Assert.Single(initialLists.EnumerateArray());
        var defaultListId = defaultList.GetProperty("id").GetInt32();

        // 2. Task list lifecycle: task_list_create, task_list_rename, task_list_reorder
        var supportList = await CallToolAsync("task_list_create", new { name = "Support Escalations" });
        var supportListId = supportList.GetProperty("id").GetInt32();
        var tempList = await CallToolAsync("task_list_create", new { name = "Temp Triage" });
        var backlogListId = tempList.GetProperty("id").GetInt32();

        var renamedBacklog = await CallToolAsync("task_list_rename", new { id = backlogListId, name = "Backlog" });
        Assert.Equal("Backlog", renamedBacklog.GetProperty("name").GetString());

        var reorderedLists = await CallToolAsync("task_list_reorder", new
        {
            orderedListIds = new[] { supportListId, backlogListId, defaultListId }
        });
        Assert.Equal(
            new[] { supportListId, backlogListId, defaultListId },
            reorderedLists.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToArray());

        // 3. Task creation + untrusted HTML sanitization over MCP: task_create, task_get, task_list
        var primaryTask = await CallToolAsync("task_create", new
        {
            title = "Investigate webhook timeout",
            taskTypeCode = "ERROR",
            body = "<p>Customer report</p><script>window.evil=1</script><img src=\"x\" onerror=\"alert(1)\"><a href=\"javascript:alert(2)\">bad</a><a href=\"https://example.com/logs\">logs</a>",
            bodyFormatCode = "HTML",
            taskPriorityCode = "URGENT",
            taskSourceCode = "EMAIL",
            sourceReference = "INC-404",
            sourceUrl = "https://example.com/inc/404",
            deadline = "2026-09-15T00:00:00",
            activeWaitingForLabel = "Customer HAR file",
            tags = new[] { "webhook", "customer" },
            owner = "Alice",
            responsible = "Bob",
            taskListId = supportListId
        });
        var primaryTaskId = primaryTask.GetProperty("id").GetInt32();

        var fetchedPrimary = await CallToolAsync("task_get", new { id = primaryTaskId });
        var sanitizedCreateBody = fetchedPrimary.GetProperty("body").GetString()!;
        Assert.Contains("<p>Customer report</p>", sanitizedCreateBody);
        Assert.Contains("https://example.com/logs", sanitizedCreateBody);
        Assert.DoesNotContain("<script", sanitizedCreateBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", sanitizedCreateBody, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", sanitizedCreateBody, StringComparison.OrdinalIgnoreCase);

        var companionTask = await CallToolAsync("task_create", new
        {
            title = "Add retry backoff policy",
            taskTypeCode = "IMPROVEMENT",
            body = "Follow-up engineering change",
            bodyFormatCode = "MARKDOWN",
            taskPriorityCode = "NORMAL",
            tags = new[] { "resilience" },
            contextTaskId = primaryTaskId
        });
        var companionTaskId = companionTask.GetProperty("id").GetInt32();
        Assert.Equal(supportListId, companionTask.GetProperty("taskListId").GetInt32());

        var filteredList = await CallToolAsync("task_list", new
        {
            view = "waiting",
            taskListId = supportListId,
            search = "webhook",
            tags = new[] { "customer" },
            taskTypeCodes = new[] { "ERROR" },
            taskStatusCodes = new[] { "ACTIVE" },
            taskPriorityCodes = new[] { "URGENT" },
            limit = 50
        });
        Assert.Single(filteredList.EnumerateArray());

        // 4. Full replacement update & partial patch (including null clearing + HTML sanitization): task_update, task_patch
        var replacedCompanion = await CallToolAsync("task_update", new
        {
            id = companionTaskId,
            title = "Add exponential retry backoff policy",
            taskTypeCode = "IMPROVEMENT",
            body = "Updated Markdown body",
            bodyFormatCode = "MARKDOWN",
            taskPriorityCode = "URGENT",
            tags = new[] { "resilience", "retry" },
            taskListId = backlogListId
        });
        Assert.Equal("Add exponential retry backoff policy", replacedCompanion.GetProperty("title").GetString());
        Assert.Equal(backlogListId, replacedCompanion.GetProperty("taskListId").GetInt32());

        var patchedSet = await CallToolAsync("task_patch", new
        {
            id = primaryTaskId,
            changes = new
            {
                body = "<p>Patched note</p><svg onload=\"alert(9)\"></svg>",
                deadline = "2026-10-01T00:00:00",
                tags = new[] { "patched-tag" },
                owner = "Carol",
                responsible = "Dave"
            }
        });
        Assert.Contains("<p>Patched note</p>", patchedSet.GetProperty("body").GetString()!);
        Assert.DoesNotContain("onload", patchedSet.GetProperty("body").GetString()!, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("Carol", patchedSet.GetProperty("owner").GetString());
        Assert.Equal("Dave", patchedSet.GetProperty("responsible").GetString());
        Assert.Equal("Investigate webhook timeout", patchedSet.GetProperty("title").GetString());

        var patchedCleared = await CallToolAsync("task_patch", new
        {
            id = primaryTaskId,
            changes = new
            {
                deadline = (string?)null,
                activeWaitingForLabel = (string?)null,
                tags = (string[]?)null,
                owner = (string?)null,
                sourceReference = (string?)null,
                sourceUrl = (string?)null
            }
        });
        AssertNullOrOmitted(patchedCleared, "deadline");
        AssertNullOrOmitted(patchedCleared, "activeWaitingFor");
        Assert.Empty(patchedCleared.GetProperty("tags").EnumerateArray());
        AssertNullOrOmitted(patchedCleared, "owner");
        Assert.Equal("Dave", patchedCleared.GetProperty("responsible").GetString());

        // 5. List moves, undo, and transactional list deletion: task_move_to_list, task_undo_list_move, task_list_delete
        var moveResult = await CallToolAsync("task_move_to_list", new
        {
            taskIds = new[] { primaryTaskId },
            destinationListId = backlogListId
        });
        var moveItems = moveResult.GetProperty("items");
        Assert.Single(moveItems.EnumerateArray());
        Assert.Equal(backlogListId, (await CallToolAsync("task_get", new { id = primaryTaskId })).GetProperty("taskListId").GetInt32());

        await CallToolAsync("task_undo_list_move", new { items = moveItems });
        Assert.Equal(supportListId, (await CallToolAsync("task_get", new { id = primaryTaskId })).GetProperty("taskListId").GetInt32());

        var deletedListResult = await CallToolAsync("task_list_delete", new
        {
            id = backlogListId,
            destinationListId = supportListId
        });
        Assert.Equal(1, deletedListResult.GetProperty("movedTaskCount").GetInt32());
        Assert.Equal(supportListId, (await CallToolAsync("task_get", new { id = companionTaskId })).GetProperty("taskListId").GetInt32());

        // 6. Comments & Timeline: task_add_comment, task_get_timeline, task_delete_comment
        await CallToolAsync("task_add_comment", new { taskId = primaryTaskId, commentText = "Keep this comment" });
        var afterSecondComment = await CallToolAsync("task_add_comment", new { taskId = primaryTaskId, commentText = "Delete this comment" });
        var commentToDeleteId = afterSecondComment
            .EnumerateArray()
            .Single(item => item.GetProperty("kind").GetString() == "comment"
                && item.GetProperty("text").GetString() == "Delete this comment")
            .GetProperty("id")
            .GetInt32();

        await CallToolAsync("task_delete_comment", new { taskId = primaryTaskId, commentId = commentToDeleteId });
        var timelineAfterDelete = await CallToolAsync("task_get_timeline", new { taskId = primaryTaskId });
        Assert.DoesNotContain(
            timelineAfterDelete.EnumerateArray(),
            item => item.GetProperty("kind").GetString() == "comment"
                && item.GetProperty("text").GetString() == "Delete this comment");
        Assert.Contains(
            timelineAfterDelete.EnumerateArray(),
            item => item.GetProperty("kind").GetString() == "comment"
                && item.GetProperty("text").GetString() == "Keep this comment");

        // 7. Checklists: task_checklist_add, list, update, set_completed, reorder, delete
        await CallToolAsync("task_checklist_add", new { taskId = primaryTaskId, text = "Step 1" });
        await CallToolAsync("task_checklist_add", new { taskId = primaryTaskId, text = "Step 2" });
        var checklistItems = (await CallToolAsync("task_checklist_list", new { taskId = primaryTaskId }))
            .EnumerateArray()
            .ToArray();
        Assert.Equal(2, checklistItems.Length);
        var firstItemId = checklistItems[0].GetProperty("id").GetInt32();
        var secondItemId = checklistItems[1].GetProperty("id").GetInt32();

        var updatedChecklist = await CallToolAsync("task_checklist_update", new
        {
            taskId = primaryTaskId,
            checklistItemId = firstItemId,
            text = "Step 1 (verified)"
        });
        Assert.Contains(
            updatedChecklist.EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == firstItemId
                && item.GetProperty("text").GetString() == "Step 1 (verified)");

        var completedChecklist = await CallToolAsync("task_checklist_set_completed", new
        {
            taskId = primaryTaskId,
            checklistItemId = firstItemId,
            isCompleted = true
        });
        Assert.True(completedChecklist.EnumerateArray()
            .Single(item => item.GetProperty("id").GetInt32() == firstItemId)
            .GetProperty("isCompleted")
            .GetBoolean());

        var reorderedChecklist = await CallToolAsync("task_checklist_reorder", new
        {
            taskId = primaryTaskId,
            orderedChecklistItemIds = new[] { secondItemId, firstItemId }
        });
        Assert.Equal(
            new[] { secondItemId, firstItemId },
            reorderedChecklist.EnumerateArray().Select(item => item.GetProperty("id").GetInt32()).ToArray());

        var afterChecklistDelete = await CallToolAsync("task_checklist_delete", new
        {
            taskId = primaryTaskId,
            checklistItemId = secondItemId
        });
        Assert.Single(afterChecklistDelete.EnumerateArray());

        // 8. Relationships: task_relationship_options, add, list, delete
        var relationOptions = await CallToolAsync("task_relationship_options", new { taskId = primaryTaskId });
        var relationTypeCode = relationOptions.GetProperty("relationTypes")
            .EnumerateArray()
            .First()
            .GetProperty("code")
            .GetString()!;
        Assert.Contains(
            relationOptions.GetProperty("tasks").EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == companionTaskId);

        await CallToolAsync("task_relationship_add", new
        {
            taskId = primaryTaskId,
            targetTaskId = companionTaskId,
            relationTypeCode
        });
        var listedRelations = await CallToolAsync("task_relationship_list", new { taskId = primaryTaskId });
        var relation = Assert.Single(listedRelations.EnumerateArray());
        Assert.Equal(companionTaskId, relation.GetProperty("relatedTaskId").GetInt32());
        var relationshipId = relation.GetProperty("id").GetInt32();

        // 9. Attachments: task_attachment_add, list, get (base64 round-trip), delete
        var originalBytes = "Diagnostic trace line 1\nDiagnostic trace line 2"u8.ToArray();
        await CallToolAsync("task_attachment_add", new
        {
            taskId = primaryTaskId,
            fileName = "trace.log",
            contentType = "text/plain",
            base64Data = Convert.ToBase64String(originalBytes),
            description = "Customer trace"
        });
        var listedAttachments = await CallToolAsync("task_attachment_list", new { taskId = primaryTaskId });
        var attachmentMeta = Assert.Single(listedAttachments.EnumerateArray());
        var attachmentId = attachmentMeta.GetProperty("id").GetInt32();
        Assert.Equal(originalBytes.Length, attachmentMeta.GetProperty("fileSize").GetInt64());

        var attachmentContent = await CallToolAsync("task_attachment_get", new { attachmentId });
        Assert.Equal("trace.log", attachmentContent.GetProperty("fileName").GetString());
        Assert.Equal(
            originalBytes,
            Convert.FromBase64String(attachmentContent.GetProperty("base64Data").GetString()!));

        // Verify composite context includes checklist, relationship, attachment, and timeline before deleting child items.
        var fullContext = await CallToolAsync("task_get_context", new { id = primaryTaskId });
        Assert.Single(fullContext.GetProperty("checklist").EnumerateArray());
        Assert.Single(fullContext.GetProperty("relationships").EnumerateArray());
        Assert.Single(fullContext.GetProperty("attachments").EnumerateArray());
        Assert.NotEmpty(fullContext.GetProperty("timeline").EnumerateArray());

        var afterRelationDelete = await CallToolAsync("task_relationship_delete", new
        {
            taskId = primaryTaskId,
            relationshipId
        });
        Assert.Empty(afterRelationDelete.EnumerateArray());

        var afterAttachmentDelete = await CallToolAsync("task_attachment_delete", new
        {
            taskId = primaryTaskId,
            attachmentId
        });
        Assert.Empty(afterAttachmentDelete.EnumerateArray());

        // 10. Waiting, starring, lifecycle transitions, and Trash:
        // task_set_waiting, task_clear_waiting, task_set_starred, task_bulk_set_starred,
        // task_complete, task_reopen, task_cancel, task_move_to_trash, task_restore_from_trash
        var waitingTask = await CallToolAsync("task_set_waiting", new
        {
            id = primaryTaskId,
            label = "Vendor patch release"
        });
        Assert.Equal("Vendor patch release", waitingTask.GetProperty("activeWaitingFor").GetProperty("label").GetString());

        var clearedWaiting = await CallToolAsync("task_clear_waiting", new { id = primaryTaskId });
        AssertNullOrOmitted(clearedWaiting, "activeWaitingFor");

        var starredSingle = await CallToolAsync("task_set_starred", new { id = primaryTaskId, isStarred = true });
        Assert.True(starredSingle.GetProperty("isStarred").GetBoolean());

        var starredBulk = await CallToolAsync("task_bulk_set_starred", new
        {
            taskIds = new[] { primaryTaskId, companionTaskId },
            isStarred = false
        });
        Assert.True(starredBulk.GetProperty("affectedCount").GetInt32() >= 1);

        var completedPrimary = await CallToolAsync("task_complete", new { id = primaryTaskId });
        Assert.Equal("COMPLETED", completedPrimary.GetProperty("taskStatusCode").GetString());

        var reopenedPrimary = await CallToolAsync("task_reopen", new { id = primaryTaskId });
        Assert.Equal("ACTIVE", reopenedPrimary.GetProperty("taskStatusCode").GetString());

        var cancelledCompanion = await CallToolAsync("task_cancel", new { id = companionTaskId });
        Assert.Equal("CANCELLED", cancelledCompanion.GetProperty("taskStatusCode").GetString());

        var trashedResult = await CallToolAsync("task_move_to_trash", new { taskIds = new[] { companionTaskId } });
        Assert.Equal(1, trashedResult.GetProperty("affectedCount").GetInt32());
        var trashView = await CallToolAsync("task_list", new { view = "trash" });
        Assert.Contains(
            trashView.EnumerateArray(),
            item => item.GetProperty("id").GetInt32() == companionTaskId);

        var restoredResult = await CallToolAsync("task_restore_from_trash", new { taskIds = new[] { companionTaskId } });
        Assert.Equal(1, restoredResult.GetProperty("affectedCount").GetInt32());
        AssertNullOrOmitted(await CallToolAsync("task_get", new { id = companionTaskId }), "deletedAt");

        // Guardrail: every single advertised MCP tool must have been invoked via tools/call.
        var uncalledTools = advertisedToolNames.Except(invokedTools, StringComparer.Ordinal).OrderBy(x => x).ToArray();
        Assert.True(
            uncalledTools.Length == 0,
            $"Advertised MCP tools were not exercised via tools/call: {string.Join(", ", uncalledTools)}");

        // 11. Error paths & HTTP session survival: invalid IDs, invalid lookup codes, and malformed task_patch inputs
        // must return tool-level isError=true with actionable messages without terminating the MCP server.
        Assert.Contains(
            "not found",
            await CallToolExpectingErrorAsync("task_get", new { id = 999_999 }),
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "type",
            await CallToolExpectingErrorAsync("task_create", new
            {
                title = "Invalid lookup test",
                taskTypeCode = "NON_EXISTENT_TYPE"
            }),
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "not supported",
            await CallToolExpectingErrorAsync("task_patch", new
            {
                id = primaryTaskId,
                changes = new { unsupportedField = "value" }
            }),
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "non-empty string",
            await CallToolExpectingErrorAsync("task_patch", new
            {
                id = primaryTaskId,
                changes = new { title = "   " }
            }),
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "ISO 8601",
            await CallToolExpectingErrorAsync("task_patch", new
            {
                id = primaryTaskId,
                changes = new { deadline = "not-a-valid-date" }
            }),
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "array of strings",
            await CallToolExpectingErrorAsync("task_patch", new
            {
                id = primaryTaskId,
                changes = new { tags = "single-string-instead-of-array" }
            }),
            StringComparison.OrdinalIgnoreCase);

        Assert.Contains(
            "numeric list ID",
            await CallToolExpectingErrorAsync("task_patch", new
            {
                id = primaryTaskId,
                changes = new { taskListId = "not-a-number" }
            }),
            StringComparison.OrdinalIgnoreCase);

        // Confirm the MCP session is still healthy and serving requests after all error calls.
        var postErrorCheck = await CallToolAsync("task_get", new { id = primaryTaskId });
        Assert.Equal("Investigate webhook timeout", postErrorCheck.GetProperty("title").GetString());
    }

    private static void AssertNullOrOmitted(JsonElement element, string propertyName)
    {
        if (element.TryGetProperty(propertyName, out var property))
        {
            Assert.Equal(JsonValueKind.Null, property.ValueKind);
        }
    }
}
