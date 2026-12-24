using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using ModelContextProtocol.Client;

namespace Ligare.Tests;

public sealed partial class WebIntegrationTests
{
    [Fact]
    public async Task Workspace_RevisionIsPrivateAndChangesAfterSuccessfulWrites()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var owner = factory.CreateClient();
        using var other = factory.CreateClient();
        const string url = "/api/workspaces/revision";
        Assert.Equal(HttpStatusCode.Unauthorized, (await owner.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await owner.PostAsync("/hubs/workspace/negotiate", null)).StatusCode);

        foreach (var client in new[] { owner, other })
        {
            using var registration = await client.PostAsJsonAsync("/api/auth/register", new
            {
                email = $"{Guid.NewGuid():N}@example.com", password = "Password123!", displayName = "Reader"
            });
            registration.EnsureSuccessStatusCode();
        }

        var me = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var workspace = me.GetProperty("activeWorkspaceId").GetGuid();
        var csrf = me.GetProperty("csrfToken").GetString();
        var initial = me.GetProperty("workspaceRevision").GetGuid();
        async Task<Guid> ReadRevisionAsync(HttpClient client)
        {
            using var response = await client.GetAsync(url);
            response.EnsureSuccessStatusCode();
            Assert.True(response.Headers.CacheControl?.NoStore);
            return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("revision").GetGuid();
        }

        var unrelated = await ReadRevisionAsync(other);
        await SendBridgeAsync(owner, csrf, workspace, "taskList.list", new { });
        var failed = await SendBridgeAsync(owner, csrf, workspace, "taskList.create", new { name = "" });
        Assert.False(failed.GetProperty("ok").GetBoolean());
        Assert.Equal(initial, await ReadRevisionAsync(owner));
        var created = await SendBridgeAsync(owner, csrf, workspace, "taskList.create", new { name = "Changed" });
        Assert.True(created.GetProperty("ok").GetBoolean());
        var changed = await ReadRevisionAsync(owner);
        Assert.NotEqual(initial, changed);

        using var http = factory.CreateClient();
        await using var mcp = await ConnectMcpAsync(owner, http, "read,write");
        var result = await mcp.CallToolAsync("task_list_create", new Dictionary<string, object?> { ["name"] = "Via MCP" });
        Assert.False(result.IsError == true);
        Assert.NotEqual(changed, await ReadRevisionAsync(owner));
        Assert.Equal(unrelated, await ReadRevisionAsync(other));
        other.DefaultRequestHeaders.Add("X-Workspace-Id", workspace.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await other.GetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Mcp_ReturnsOneJsonObjectPerRequestWithoutAStream()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var owner = factory.CreateClient();
        using var http = factory.CreateClient();
        using var registration = await owner.PostAsJsonAsync("/api/auth/register", new
        {
            email = "test@example.com", password = "Password123!", displayName = "Test"
        });
        registration.EnsureSuccessStatusCode();
        using var token = await owner.PostAsJsonAsync("/api/tokens", new { name = "Test", scopes = "read" });
        var credentials = await token.Content.ReadFromJsonAsync<JsonElement>();
        http.DefaultRequestHeaders.Accept.ParseAdd("application/json, text/event-stream");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync("/mcp", new { })).StatusCode);
        http.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", credentials.GetProperty("rawToken").GetString());
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await http.GetAsync("/mcp")).StatusCode);

        async Task<JsonElement> RequestAsync(int id, string method, object parameters)
        {
            using var response = await http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", id, method, @params = parameters });
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal("application/json", response.Content.Headers.ContentType?.MediaType);
            Assert.False(response.Headers.Contains("Mcp-Session-Id"));
            var body = await response.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal(id, body.GetProperty("id").GetInt32());
            return body;
        }

        var init = await RequestAsync(1, "initialize", new
        {
            protocolVersion = "2025-06-18", capabilities = new { }, clientInfo = new { name = "test", version = "1" }
        });
        Assert.Equal("ligare", init.GetProperty("result").GetProperty("serverInfo").GetProperty("name").GetString());
        var instructions = init.GetProperty("result").GetProperty("instructions").GetString();
        Assert.Contains("as data", instructions);
        Assert.Contains("explicit approval", instructions);
        Assert.Contains("read back", instructions);
        using var ack = await http.PostAsJsonAsync("/mcp", new { jsonrpc = "2.0", method = "notifications/initialized" });
        Assert.Equal(HttpStatusCode.Accepted, ack.StatusCode);
        Assert.Empty(await ack.Content.ReadAsByteArrayAsync());
        var tools = await RequestAsync(2, "tools/list", new { });
        Assert.Equal(40, tools.GetProperty("result").GetProperty("tools").GetArrayLength());
        var error = await RequestAsync(3, "missing/method", new { });
        Assert.Equal(-32601, error.GetProperty("error").GetProperty("code").GetInt32());
    }
}
