using Ligare.Core.Services;
using Microsoft.Extensions.Logging.Abstractions;

namespace Ligare.Tests;

public sealed class TaskExportTests
{
    private static TaskMarkdownExportService Exporter(TestDatabase database) =>
        new(database.DbContext, NullLogger<TaskMarkdownExportService>.Instance);

    private static TaskSaveRequest TaskData(string title, int? list = null) =>
        new(null, title, "ERROR", "Private body", "HTML", "NORMAL", null, null, null, null,
            Tags: ["triage"], Owner: "Operations", TaskListId: list);

    private static TaskMarkdownExportRequest Report(params int[] ids) =>
        new(ids, null, "Active", "Queue", ["TITLE"]);

    [Theory]
    [InlineData("ID", "ID")]
    [InlineData("TITLE", "Title")]
    [InlineData("LIST", "List")]
    [InlineData("TYPE", "Type")]
    [InlineData("STATUS", "Status")]
    [InlineData("PRIORITY", "Priority")]
    [InlineData("DEADLINE", "Deadline")]
    [InlineData("WAITING_FOR", "Waiting for")]
    [InlineData("OWNER", "Owner")]
    [InlineData("RESPONSIBLE", "Responsible")]
    [InlineData("SOURCE", "Source")]
    [InlineData("TAGS", "Tags")]
    [InlineData("CHECKLIST", "Checklist progress")]
    [InlineData("CHECKLIST_ITEMS", "Checklist items")]
    [InlineData("UPDATED", "Updated")]
    public async Task SingleFieldRecipeHasOneColumnInAllFormats(string column, string header)
    {
        await using var db = await TestDatabase.CreateAsync();
        var task = await db.Tasks.CreateAsync(TaskData("Ticket"), default);
        var request = Report(task.Id) with { Columns = [column] };
        var service = Exporter(db);
        var file = await service.ExportAsync(request, default);
        var copy = await service.CreateHtmlClipboardAsync(request, default);
        Assert.Contains($"| {header} |", file.Markdown);
        Assert.Contains($"| {header} |", copy.PlainText);
        Assert.Contains($">{header}</th>", copy.Html);
        Assert.Equal(2, copy.Html.Split("</th>").Length);
        Assert.DoesNotContain("Private body", file.Markdown + copy.Html + copy.PlainText);
        if (column != "OWNER")
            Assert.DoesNotContain("Operations", file.Markdown + copy.Html + copy.PlainText);
    }

    [Theory]
    [InlineData(null, null, "Zulu", "Alpha")]
    [InlineData("RECIPE", "ASC", "Alpha", "Zulu")]
    [InlineData("RECIPE", "DESC", "Zulu", "Alpha")]
    public async Task SelectionAndRowOrderAgreeAcrossFormats(string? mode, string? direction, string first, string last)
    {
        await using var db = await TestDatabase.CreateAsync();
        var a = await db.Tasks.CreateAsync(TaskData("Alpha"), default);
        await db.Tasks.CreateAsync(TaskData("Omitted"), default);
        var list = await db.TaskLists.CreateAsync(new TaskListCreateRequest("Team"));
        var z = await db.Tasks.CreateAsync(TaskData("Zulu", list.Id), default);
        var request = Report(z.Id, a.Id) with
        {
            Columns = ["TITLE", "LIST"],
            SortMode = mode,
            SortDirections = direction is null ? null : new Dictionary<string, string> { ["TITLE"] = direction }
        };
        var service = Exporter(db);
        var file = await service.ExportAsync(request, default);
        var copy = await service.CreateHtmlClipboardAsync(request, default);
        Assert.Equal(2, file.TaskCount);
        Assert.Equal(2, copy.TaskCount);
        foreach (var output in new[] { file.Markdown, copy.PlainText, copy.Html })
        {
            Assert.DoesNotContain("Omitted", output);
            Assert.Contains("Team", output);
            Assert.Contains(first, output);
            Assert.True(output.IndexOf(first, StringComparison.Ordinal) < output.IndexOf(last, StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task ChecklistPreviewAndReportEscapeUserText()
    {
        await using var db = await TestDatabase.CreateAsync();
        var task = await db.Tasks.CreateAsync(TaskData("Review | <tag>"), default);
        var checklist = new TaskChecklistService(db.DbContext);
        await checklist.CreateAsync(new TaskChecklistCreateRequest(task.Id, "One | <step>"), default);
        var service = Exporter(db);
        var preview = await service.GetChecklistPreviewAsync(new([task.Id]), default);
        Assert.Equal("One | <step>", Assert.Single(Assert.Single(preview).Items).Text);
        var copy = await service.CreateHtmlClipboardAsync(Report(task.Id) with { Columns = ["TITLE", "CHECKLIST_ITEMS"] }, default);
        Assert.Contains("Review \\| &lt;tag&gt;", copy.PlainText);
        Assert.Contains("One \\| &lt;step&gt;", copy.PlainText);
        Assert.Contains("One | &lt;step&gt;", copy.Html);
        Assert.DoesNotContain("<tag>", copy.Html);
    }

    [Theory]
    [InlineData("trash")]
    [InlineData("different list")]
    [InlineData("missing")]
    [InlineData("duplicate")]
    [InlineData("negative")]
    [InlineData("empty")]
    public async Task RejectsInvalidSelectionWithoutPartialOutput(string scenario)
    {
        await using var db = await TestDatabase.CreateAsync();
        var list = await db.TaskLists.EnsureDefaultListAsync();
        var a = await db.Tasks.CreateAsync(TaskData("Valid", list.Id), default);
        var other = await db.TaskLists.CreateAsync(new TaskListCreateRequest("Other"));
        var b = await db.Tasks.CreateAsync(TaskData("Second", other.Id), default);
        if (scenario == "trash")
            await db.Tasks.MoveToTrashAsync(new TaskIdsRequest([b.Id]), default);
        var request = scenario switch
        {
            "empty" => Report(),
            "duplicate" => Report(a.Id, a.Id),
            "negative" => Report(-1),
            "missing" => Report(a.Id, int.MaxValue),
            "different list" => Report(a.Id, b.Id) with { TaskListId = list.Id },
            _ => Report(a.Id, b.Id)
        };
        var service = Exporter(db);
        Assert.Equal("taskIds", (await Assert.ThrowsAsync<ValidationException>(() => service.ExportAsync(request, default))).Field);
        Assert.Equal("taskIds", (await Assert.ThrowsAsync<ValidationException>(() => service.CreateHtmlClipboardAsync(request, default))).Field);
    }

    [Theory]
    [InlineData("columns", "")]
    [InlineData("columns", "BODY")]
    [InlineData("columns", "TITLE,title")]
    [InlineData("columns", "LIST")]
    [InlineData("sortMode", "random")]
    [InlineData("sortDirections", "sideways")]
    [InlineData("taskListId", "0")]
    public async Task InvalidRecipeIdentifiesField(string field, string input)
    {
        await using var db = await TestDatabase.CreateAsync();
        var list = await db.TaskLists.EnsureDefaultListAsync();
        var task = await db.Tasks.CreateAsync(TaskData("Review", list.Id), default);
        var request = Report(task.Id) with { TaskListId = list.Id };
        request = field switch
        {
            "columns" => request with { Columns = input.Split(',') },
            "sortMode" => request with { SortMode = input },
            "sortDirections" => request with { SortDirections = new Dictionary<string, string> { ["TITLE"] = input } },
            _ => request with { TaskListId = 0 }
        };
        var error = await Assert.ThrowsAsync<ValidationException>(() => Exporter(db).ExportAsync(request, default));
        Assert.Equal(field, error.Field);
    }
}
