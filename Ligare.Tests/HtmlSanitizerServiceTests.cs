using Ligare.Core.Services;

namespace Ligare.Tests;

public sealed class HtmlSanitizerServiceTests
{
    [Theory]
    [InlineData("app://image/")]
    [InlineData("app://image/1/other")]
    [InlineData("app://other/1")]
    [InlineData("/api/images/")]
    [InlineData("/api/images/1/../../other")]
    [InlineData("//example.com/api/images/2")]
    [InlineData("/api/images/1?redirect=2")]
    public void Sanitize_RejectsInvalidWebImagePaths(string path)
    {
        var result = new HtmlSanitizerService().Sanitize($"<img src=\"{path}\">");
        Assert.DoesNotContain("src=", result);
    }

    [Fact]
    public void Sanitize_RemovesScriptsEventHandlersAndRemoteImagesWhileKeepingAppImagesAndLinks()
    {
        var sanitizer = new HtmlSanitizerService();

        var sanitized = sanitizer.Sanitize(
            """
            <p>Safe text <script>window.pwned = true;</script></p>
            <img src="app://image/42" alt="Local screenshot" onerror="alert(1)">
            <img src="https://attacker.example/pixel.png" alt="Tracking pixel">
            <a href="https://dalby.md" onclick="alert(2)">Project site</a>
            <a href="javascript:alert(3)">Bad link</a>
            """);

        Assert.DoesNotContain("<script", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("javascript:", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://attacker.example/pixel.png", sanitized, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("src=\"/api/images/42\"", sanitized, StringComparison.Ordinal);
        Assert.Contains("href=\"https://dalby.md\"", sanitized, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TaskService_SanitizesHtmlBodiesOnCreateAndUpdateWhilePreservingMarkdown()
    {
        await using var database = await TestDatabase.CreateAsync();
        var taskService = database.Tasks;

        var createdHtml = await taskService.CreateAsync(
            new TaskSaveRequest(
                Id: null,
                Title: "HTML sanitization check",
                TaskTypeCode: "INVESTIGATION",
                Body: "<p>Evidence</p><script>alert(1)</script><img src=\"https://attacker.example/leak.png\"><img src=\"app://image/7\" onerror=\"alert(2)\">",
                BodyFormatCode: "HTML",
                TaskPriorityCode: "NORMAL",
                TaskSourceCode: null,
                SourceReference: null,
                SourceUrl: null,
                Deadline: null,
                ActiveWaitingForLabel: null,
                Tags: null),
            CancellationToken.None);

        Assert.Contains("<p>Evidence</p>", createdHtml.Body);
        Assert.Contains("/api/images/7", createdHtml.Body);
        Assert.DoesNotContain("<script", createdHtml.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onerror", createdHtml.Body, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("https://attacker.example/leak.png", createdHtml.Body, StringComparison.OrdinalIgnoreCase);

        var updatedHtml = await taskService.UpdateAsync(
            new TaskSaveRequest(
                Id: createdHtml.Id,
                Title: createdHtml.Title,
                TaskTypeCode: createdHtml.TaskTypeCode,
                Body: "<p>Updated</p><a href=\"javascript:alert(1)\">click</a>",
                BodyFormatCode: "HTML",
                TaskPriorityCode: createdHtml.TaskPriorityCode,
                TaskSourceCode: null,
                SourceReference: null,
                SourceUrl: null,
                Deadline: null,
                ActiveWaitingForLabel: null,
                Tags: null,
                TaskListId: createdHtml.TaskListId),
            CancellationToken.None);

        Assert.Contains("<p>Updated</p>", updatedHtml.Body);
        Assert.DoesNotContain("javascript:", updatedHtml.Body, StringComparison.OrdinalIgnoreCase);

        const string rawMarkdown = "Check `List<string>` and `<script>` literal examples.";
        var createdMarkdown = await taskService.CreateAsync(
            new TaskSaveRequest(
                Id: null,
                Title: "Markdown preservation check",
                TaskTypeCode: "NOTE",
                Body: rawMarkdown,
                BodyFormatCode: "MARKDOWN",
                TaskPriorityCode: "NORMAL",
                TaskSourceCode: null,
                SourceReference: null,
                SourceUrl: null,
                Deadline: null,
                ActiveWaitingForLabel: null,
                Tags: null),
            CancellationToken.None);

        Assert.Equal(rawMarkdown, createdMarkdown.Body);
    }
}
