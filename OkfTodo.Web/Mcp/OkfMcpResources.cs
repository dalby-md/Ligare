using System.ComponentModel;
using ModelContextProtocol.Server;

namespace OkfTodo.Web.Mcp;

[McpServerResourceType]
public sealed class OkfMcpResources(IWebHostEnvironment env)
{
    [McpServerResource(UriTemplate = "okf://todo/index.md", Name = "okf-todo-index", MimeType = "text/markdown")]
    [Description("Entry point for the OKF Todo knowledge layer (concepts, schema, integrity rules, and multi-user conventions).")]
    public Task<string> GetIndexAsync(CancellationToken cancellationToken) =>
        ReadOkfFileAsync("index.md", cancellationToken);

    [McpServerResource(UriTemplate = "okf://todo/{*path}", Name = "okf-todo-doc", MimeType = "text/markdown")]
    [Description("Read any Markdown document from the OKF Todo knowledge bundle by relative path.")]
    public Task<string> GetDocAsync(string path, CancellationToken cancellationToken) =>
        ReadOkfFileAsync(path, cancellationToken);

    private async Task<string> ReadOkfFileAsync(string relativePath, CancellationToken cancellationToken)
    {
        var clean = (relativePath ?? "index.md").TrimStart('/');
        var root = Path.GetFullPath(Path.Combine(env.ContentRootPath, "okf", "todo-database"));
        if (!Directory.Exists(root))
        {
            root = Path.GetFullPath(Path.Combine(env.ContentRootPath, "..", "docs", "okf", "todo-database"));
        }

        var target = Path.GetFullPath(Path.Combine(root, clean));
        if (!target.StartsWith(root, StringComparison.Ordinal) || !File.Exists(target))
        {
            return $"# Not Found\n\nOKF document `{clean}` was not found.";
        }

        return await File.ReadAllTextAsync(target, cancellationToken);
    }
}
