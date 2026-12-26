using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;
using Ligare.Core.Data;

namespace Ligare.Tests;

public sealed class WorkspaceImportExportTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task ExportAndImportIntoNewWorkspace_RoundTripsAndSanitizesHtml()
    {
        await using var factory = CreateFactory("MultiUser");
        using var client = factory.CreateClient();

        (await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "owner@example.com", password = "Password123!", displayName = "Owner"
        })).EnsureSuccessStatusCode();

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var csrf = me.GetProperty("csrfToken").GetString();
        var sourceWs = me.GetProperty("activeWorkspaceId").GetGuid();

        var lookups = await SendBridgeAsync(client, csrf, sourceWs, "task.lookups.get", new { });
        var taskTypeCode = lookups.GetProperty("payload").GetProperty("taskTypes")[0].GetProperty("code").GetString()!;

        var newList = await SendBridgeAsync(client, csrf, sourceWs, "taskList.create", new { name = "Roadmap" });
        Assert.True(newList.GetProperty("ok").GetBoolean(), newList.ToString());
        var roadmapListId = newList.GetProperty("payload").GetProperty("id").GetInt32();

        var t1 = await SendBridgeAsync(client, csrf, sourceWs, "task.create", new
        {
            taskListId = roadmapListId,
            title = "Parent task",
            body = "<p>Safe text</p><script>alert('xss')</script>",
            taskTypeCode,
            bodyFormatCode = "HTML",
            tags = new[] { "alpha", "beta" }
        });
        Assert.True(t1.GetProperty("ok").GetBoolean(), t1.ToString());
        var task1Id = t1.GetProperty("payload").GetProperty("id").GetInt32();

        var t2 = await SendBridgeAsync(client, csrf, sourceWs, "task.create", new
        {
            taskListId = roadmapListId,
            title = "Child task",
            taskTypeCode
        });
        Assert.True(t2.GetProperty("ok").GetBoolean(), t2.ToString());
        var task2Id = t2.GetProperty("payload").GetProperty("id").GetInt32();

        var relOptions = await SendBridgeAsync(client, csrf, sourceWs, "task.relation.options", new { taskId = task1Id });
        Assert.True(relOptions.GetProperty("ok").GetBoolean(), relOptions.ToString());
        var relTypeCode = relOptions.GetProperty("payload").GetProperty("relationTypes")[0].GetProperty("code").GetString()!;

        Assert.True((await SendBridgeAsync(client, csrf, sourceWs, "task.checklist.create", new { taskId = task1Id, text = "Step 1" })).GetProperty("ok").GetBoolean());
        Assert.True((await SendBridgeAsync(client, csrf, sourceWs, "task.comment.create", new { taskId = task1Id, commentText = "Note 1" })).GetProperty("ok").GetBoolean());
        Assert.True((await SendBridgeAsync(client, csrf, sourceWs, "task.waiting.add", new { taskId = task1Id, label = "Vendor" })).GetProperty("ok").GetBoolean());
        Assert.True((await SendBridgeAsync(client, csrf, sourceWs, "task.relation.create", new { taskId = task1Id, targetTaskId = task2Id, relationTypeCode = relTypeCode })).GetProperty("ok").GetBoolean());

        // Export JSON
        using var exportReq = new HttpRequestMessage(HttpMethod.Get, "/api/workspaces/export");
        exportReq.Headers.Add("X-Workspace-Id", sourceWs.ToString());
        using var exportRes = await client.SendAsync(exportReq);
        exportRes.EnsureSuccessStatusCode();
        var exportDoc = await exportRes.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(1, exportDoc.GetProperty("exportVersion").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(exportDoc.GetProperty("appVersion").GetString()));
        Assert.Equal(2, exportDoc.GetProperty("tasks").GetArrayLength());
        Assert.Single(exportDoc.GetProperty("relations").EnumerateArray());

        // Import into a brand new workspace
        using var importRes = await client.PostAsJsonAsync("/api/workspaces/import", new
        {
            name = "Imported Copy",
            data = exportDoc
        });
        Assert.Equal(HttpStatusCode.OK, importRes.StatusCode);
        var importBody = await importRes.Content.ReadFromJsonAsync<JsonElement>();
        var importedWsId = importBody.GetProperty("id").GetGuid();
        Assert.NotEqual(sourceWs, importedWsId);
        Assert.Equal(2, importBody.GetProperty("importedTasks").GetInt32());
        Assert.Equal(1, importBody.GetProperty("importedRelations").GetInt32());

        // Verify imported workspace content via bridge
        var importedLists = await SendBridgeAsync(client, csrf, importedWsId, "taskList.list", new { });
        Assert.Contains(importedLists.GetProperty("payload").EnumerateArray(),
            l => l.GetProperty("name").GetString() == "Roadmap");

        var importedTasks = await SendBridgeAsync(client, csrf, importedWsId, "task.list", new { view = "ALL" });
        var items = importedTasks.GetProperty("payload").EnumerateArray().ToList();
        Assert.Equal(2, items.Count);

        var parentSummary = items.Single(i => i.GetProperty("title").GetString() == "Parent task");
        var newParentId = parentSummary.GetProperty("id").GetInt32();
        var parentDetail = (await SendBridgeAsync(client, csrf, importedWsId, "task.get", new { id = newParentId })).GetProperty("payload");
        Assert.DoesNotContain("<script", parentDetail.GetProperty("body").GetString() ?? string.Empty, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Safe text", parentDetail.GetProperty("body").GetString() ?? string.Empty);

        var checklist = await SendBridgeAsync(client, csrf, importedWsId, "task.checklist.list", new { taskId = newParentId });
        Assert.Single(checklist.GetProperty("payload").EnumerateArray());

        var relations = await SendBridgeAsync(client, csrf, importedWsId, "task.relation.list", new { taskId = newParentId });
        Assert.Single(relations.GetProperty("payload").EnumerateArray());

        var timeline = await SendBridgeAsync(client, csrf, importedWsId, "task.timeline.get", new { taskId = newParentId });
        Assert.Contains(timeline.GetProperty("payload").EnumerateArray(),
            i => i.GetProperty("kind").GetString() == "comment" && i.GetProperty("text").GetString() == "Note 1");
    }

    [Fact]
    public async Task Import_RejectsMissingOrUnsupportedVersion_AndPersonalModeBlocksNewWorkspaceImport()
    {
        await using var factory = CreateFactory("Personal");
        using var client = factory.CreateClient();

        (await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "solo@example.com", password = "Password123!", displayName = "Solo"
        })).EnsureSuccessStatusCode();

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var wsId = me.GetProperty("activeWorkspaceId").GetGuid();

        var badVersionDoc = new
        {
            exportVersion = 99,
            exportedAtUtc = DateTime.UtcNow,
            lists = Array.Empty<object>(),
            tasks = Array.Empty<object>()
        };

        // Personal mode blocks creating a new shared workspace via import.
        using var personalImport = await client.PostAsJsonAsync("/api/workspaces/import", new
        {
            name = "Nope",
            data = new { exportVersion = 1, exportedAtUtc = DateTime.UtcNow, lists = Array.Empty<object>(), tasks = Array.Empty<object>() }
        });
        Assert.Equal(HttpStatusCode.BadRequest, personalImport.StatusCode);

        // import-current works in Personal mode, but rejects unsupported exportVersion.
        using var badRes = await client.PostAsJsonAsync("/api/workspaces/import-current", new { data = badVersionDoc });
        Assert.Equal(HttpStatusCode.BadRequest, badRes.StatusCode);

        var validDoc = new
        {
            exportVersion = 1,
            exportedAtUtc = DateTime.UtcNow,
            lists = new[] { new { id = 1, name = "Inbox", sortOrder = 0 } },
            tasks = new[] { new { id = 10, taskListId = 1, title = "Imported solo task", createdAt = DateTime.UtcNow, updatedAt = DateTime.UtcNow } }
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/workspaces/import-current")
        {
            Content = JsonContent.Create(new { data = validDoc })
        };
        req.Headers.Add("X-Workspace-Id", wsId.ToString());
        using var okRes = await client.SendAsync(req);
        Assert.Equal(HttpStatusCode.OK, okRes.StatusCode);
        var summary = await okRes.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(1, summary.GetProperty("importedTasks").GetInt32());
    }

    [Fact]
    public async Task ImportCurrent_BlocksViewerRole()
    {
        await using var factory = CreateFactory("MultiUser");
        using var owner = factory.CreateClient();
        using var viewer = factory.CreateClient();

        (await owner.PostAsJsonAsync("/api/auth/register", new
        {
            email = "owner@example.com", password = "Password123!", displayName = "Owner"
        })).EnsureSuccessStatusCode();

        var ownerMe = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var sharedRes = await owner.PostAsJsonAsync("/api/workspaces", new { name = "Shared" });
        sharedRes.EnsureSuccessStatusCode();
        var sharedWsId = (await sharedRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();

        var inviteRes = await owner.PostAsJsonAsync($"/api/workspaces/{sharedWsId}/invites", new
        {
            email = "viewer@example.com", role = "Viewer"
        });
        inviteRes.EnsureSuccessStatusCode();
        var inviteToken = (await inviteRes.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();

        (await viewer.PostAsJsonAsync("/api/auth/register", new
        {
            email = "viewer@example.com", password = "Password123!", displayName = "Viewer", inviteToken
        })).EnsureSuccessStatusCode();

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/workspaces/import-current")
        {
            Content = JsonContent.Create(new
            {
                data = new { exportVersion = 1, exportedAtUtc = DateTime.UtcNow, lists = Array.Empty<object>(), tasks = Array.Empty<object>() }
            })
        };
        req.Headers.Add("X-Workspace-Id", sharedWsId.ToString());
        using var res = await viewer.SendAsync(req);
        Assert.Equal(HttpStatusCode.Forbidden, res.StatusCode);
    }

    private static async Task<JsonElement> SendBridgeAsync(
        HttpClient client,
        string? csrfToken,
        Guid? workspaceId,
        string type,
        object payload)
    {
        var body = JsonSerializer.Serialize(new
        {
            messageId = Guid.NewGuid().ToString("N"),
            type,
            payload
        }, JsonOptions);

        using var req = new HttpRequestMessage(HttpMethod.Post, "/api/bridge")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json")
        };
        if (!string.IsNullOrWhiteSpace(csrfToken))
        {
            req.Headers.Add("X-CSRF-TOKEN", csrfToken);
        }
        if (workspaceId is Guid wsId)
        {
            req.Headers.Add("X-Workspace-Id", wsId.ToString());
        }

        var res = await client.SendAsync(req);
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<JsonElement>();
    }

    private TestServerFactory CreateFactory(string deploymentMode) => new(output, deploymentMode);

    private sealed class TestServerFactory(
        ITestOutputHelper output,
        string deploymentMode) : WebApplicationFactory<Program>
    {
        public TestStore Store { get; } = new(sharedAcrossRequests: true);

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureLogging(logging =>
            {
                logging.ClearProviders();
                logging.AddProvider(new TestOutputLoggerProvider(output));
            });
            builder.ConfigureServices(services =>
                services.ConfigureDbContext<AppDbContext>(options =>
                    options.ConfigureWarnings(warnings => warnings.Throw(
                        RelationalEventId.MultipleCollectionIncludeWarning,
                        CoreEventId.FirstWithoutOrderByAndFilterWarning))));
            builder.ConfigureAppConfiguration((_, config) =>
            {
                config.AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["Logging:LogLevel:Default"] = "Warning",
                    ["Deployment:Mode"] = deploymentMode,
                    ["Auth:RegistrationMode"] = "Open",
                    ["Auth:EnableLocalLogin"] = "true",
                    ["Auth:Google:Enabled"] = "false",
                    ["Auth:Google:ClientId"] = "",
                    ["Auth:Google:ClientSecret"] = "",
                    ["Auth:EntraId:Enabled"] = "false",
                    ["Auth:EntraId:TenantId"] = "",
                    ["Auth:EntraId:ClientId"] = "",
                    ["Auth:EntraId:ClientSecret"] = "",
                    ["Demo:UserRetentionDays"] = "0",
                    ["Database:Provider"] = Store.Provider,
                    ["Database:ConnectionString"] = Store.ConnectionString,
                    ["Database:AutoMigrateOnStartup"] = "true"
                });
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Store.DisposeAsync();
        }
    }
}
