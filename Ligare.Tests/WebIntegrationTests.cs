using System.Net;
using System.Net.Http.Headers;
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
using Ligare.Data.SqlServer;
using Ligare.Core.Data;

namespace Ligare.Tests;

public sealed partial class WebIntegrationTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(null, 30)]
    [InlineData("60", 60)]
    public async Task LocalAuth_EnforcesTheConfiguredMinuteLimit(string? configured, int expected)
    {
        await using var factory = CreateFactory("MultiUser", "Open",
            configured is null ? null : new() { ["Auth:RequestsPerMinute"] = configured });
        using var client = factory.CreateClient();
        var invalid = new { email = "", password = "" };
        for (var i = 0; i < expected; i++)
        {
            using var response = await client.PostAsJsonAsync("/api/auth/register", invalid);
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        }

        using var limited = await client.PostAsJsonAsync("/api/auth/login", invalid);
        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
    }

    [Theory]
    [InlineData("Owner", true, true, true)]
    [InlineData("editor", true, true, false)]
    [InlineData("VIEWER", true, false, false)]
    [InlineData("Admin", false, false, false)]
    [InlineData(null, false, false, false)]
    public void WorkspaceRoles_GrantOnlyExpectedPermissions(string? role, bool valid, bool writable, bool owner)
    {
        Assert.Equal(valid, WorkspaceRoles.IsValid(role));
        Assert.Equal(writable, WorkspaceRoles.CanWrite(role));
        Assert.Equal(owner, WorkspaceRoles.IsOwner(role));
    }

    [Fact]
    public async Task Workspace_RejectsLastOwnerRemovalAndDemotion()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var owner = factory.CreateClient();
        using var registration = await owner.PostAsJsonAsync("/api/auth/register", new
        {
            email = "owner@example.com", password = "Password123!", displayName = "Owner"
        });
        registration.EnsureSuccessStatusCode();
        var me = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var workspaceId = me.GetProperty("activeWorkspaceId").GetGuid();
        var userId = me.GetProperty("user").GetProperty("id").GetGuid();
        var members = $"/api/workspaces/{workspaceId}/members";
        var member = $"{members}/{userId}";
        using var demotion = await owner.PatchAsJsonAsync(member, new { role = "Editor" });
        Assert.Equal(HttpStatusCode.BadRequest, demotion.StatusCode);
        using var removal = await owner.DeleteAsync(member);
        Assert.Equal(HttpStatusCode.BadRequest, removal.StatusCode);
        var remaining = await owner.GetFromJsonAsync<JsonElement>(members);
        Assert.Equal("Owner", Assert.Single(remaining.EnumerateArray()).GetProperty("role").GetString());
    }

    [Fact]
    public async Task Bridge_RequiresAuthenticationAndCookieCsrfBeforeWriting()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var client = factory.CreateClient();
        var command = new { messageId = "test", type = "taskList.create", payload = new { name = "Blocked" } };
        using var anonymous = await client.PostAsJsonAsync("/api/bridge", command);
        Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);
        using var registration = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "user@example.com", password = "Password123!", displayName = "User"
        });
        registration.EnsureSuccessStatusCode();
        using var missingCsrf = await client.PostAsJsonAsync("/api/bridge", command);
        Assert.Equal(HttpStatusCode.BadRequest, missingCsrf.StatusCode);
        var response = await missingCsrf.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("InvalidCsrf", response.GetProperty("error").GetProperty("code").GetString());
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var lists = await SendBridgeAsync(client, me.GetProperty("csrfToken").GetString(), null, "taskList.list", new { });
        Assert.Single(lists.GetProperty("payload").EnumerateArray());
    }

    [Theory]
    [InlineData("issue.get")]
    [InlineData("issue.save")]
    public async Task Bridge_RejectsLegacyIssueCommands(string command)
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var client = factory.CreateClient();
        using var registration = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "owner@example.com", password = "Password123!", displayName = "Owner"
        });
        registration.EnsureSuccessStatusCode();
        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var result = await SendBridgeAsync(client, me.GetProperty("csrfToken").GetString(), null,
            command, new { id = 1, title = "Legacy" });
        Assert.False(result.GetProperty("ok").GetBoolean());
        Assert.Equal("InvalidMessage", result.GetProperty("error").GetProperty("code").GetString());
    }

    [Fact]
    public async Task HealthAndSecurityHeaders_Work()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var client = factory.CreateClient();

        var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.Equal("nosniff", live.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("SAMEORIGIN", live.Headers.GetValues("X-Frame-Options").Single());
        Assert.True(live.Headers.Contains("Content-Security-Policy"));

        var ready = await client.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.OK, ready.StatusCode);
    }

    [Fact]
    public async Task PersonalMode_AllowsFirstUserAndBlocksSecondRegistration()
    {
        await using var factory = CreateFactory("Personal", "Open");
        using var client = factory.CreateClient();

        var first = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "owner@example.com",
            password = "Password123!",
            displayName = "Owner"
        });
        Assert.Equal(HttpStatusCode.OK, first.StatusCode);

        using var secondClient = factory.CreateClient();
        var second = await secondClient.PostAsJsonAsync("/api/auth/register", new
        {
            email = "second@example.com",
            password = "Password123!",
            displayName = "Second"
        });
        Assert.Equal(HttpStatusCode.Forbidden, second.StatusCode);
    }

    [Fact]
    public async Task InviteOnlyMode_EnforcesInvites_AndViewerRoleCannotMutate()
    {
        await using var factory = CreateFactory("MultiUser", "InviteOnly");
        using var ownerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        // First user bootstraps as SystemAdmin
        var regOwner = await ownerClient.PostAsJsonAsync("/api/auth/register", new
        {
            email = "admin@example.com",
            password = "Password123!",
            displayName = "Admin"
        });
        Assert.Equal(HttpStatusCode.OK, regOwner.StatusCode);

        // Uninvited user is rejected
        using var intruderClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var uninvited = await intruderClient.PostAsJsonAsync("/api/auth/register", new
        {
            email = "uninvited@example.com",
            password = "Password123!",
            displayName = "Intruder"
        });
        Assert.Equal(HttpStatusCode.Forbidden, uninvited.StatusCode);

        // Owner creates a shared workspace and invites a Viewer
        var wsRes = await ownerClient.PostAsJsonAsync("/api/workspaces", new { name = "Support Team" });
        Assert.Equal(HttpStatusCode.OK, wsRes.StatusCode);
        var wsJson = await wsRes.Content.ReadFromJsonAsync<JsonElement>();
        var sharedWsId = wsJson.GetProperty("id").GetGuid();

        var inviteRes = await ownerClient.PostAsJsonAsync($"/api/workspaces/{sharedWsId}/invites", new
        {
            email = "viewer@example.com",
            role = "Viewer"
        });
        Assert.Equal(HttpStatusCode.OK, inviteRes.StatusCode);
        var inviteJson = await inviteRes.Content.ReadFromJsonAsync<JsonElement>();
        var inviteToken = inviteJson.GetProperty("token").GetString()!;

        // Viewer registers using the invite token
        using var viewerClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        var regViewer = await viewerClient.PostAsJsonAsync("/api/auth/register", new
        {
            email = "viewer@example.com",
            password = "Password123!",
            displayName = "Viewer User",
            inviteToken
        });
        Assert.Equal(HttpStatusCode.OK, regViewer.StatusCode);

        // The invitation opens the shared workspace, where a viewer cannot create tasks.
        var meViewer = await (await viewerClient.GetAsync("/api/auth/me")).Content.ReadFromJsonAsync<JsonElement>();
        var csrfViewer = meViewer.GetProperty("csrfToken").GetString()!;

        var viewerCreate = await SendBridgeAsync(
            viewerClient,
            csrfViewer,
            sharedWsId,
            "task.create",
            new { title = "Should fail", taskTypeCode = "TASK" });
        Assert.False(viewerCreate.GetProperty("ok").GetBoolean());
        Assert.Equal("Forbidden", viewerCreate.GetProperty("error").GetProperty("code").GetString());

        // Losing membership must not lock the viewer out of their personal workspace.
        Assert.Equal(sharedWsId, meViewer.GetProperty("activeWorkspaceId").GetGuid());
        var personalId = meViewer.GetProperty("workspaces").EnumerateArray()
            .Single(workspace => workspace.GetProperty("isPersonal").GetBoolean()).GetProperty("id").GetGuid();
        Assert.NotEqual(sharedWsId, personalId);
        var viewerId = meViewer.GetProperty("user").GetProperty("id").GetGuid();
        (await viewerClient.PostAsync($"/api/workspaces/{sharedWsId}/select", null)).EnsureSuccessStatusCode();
        Assert.Equal(sharedWsId, (await viewerClient.GetFromJsonAsync<JsonElement>("/api/auth/me"))
            .GetProperty("activeWorkspaceId").GetGuid());
        (await ownerClient.DeleteAsync($"/api/workspaces/{sharedWsId}/members/{viewerId}")).EnsureSuccessStatusCode();

        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.PostAsync("/api/bridge", null)).StatusCode);
        (await viewerClient.GetAsync("/")).EnsureSuccessStatusCode();
        var recovered = await viewerClient.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(personalId, recovered.GetProperty("activeWorkspaceId").GetGuid());
        viewerClient.DefaultRequestHeaders.Add("X-Workspace-Id", sharedWsId.ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await viewerClient.GetAsync("/api/auth/me")).StatusCode);
    }

    [Fact]
    public async Task MultiTenantIsolation_AndBridgeCrud_AndAttachments_AndExport_Work()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var userA = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
        using var userB = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        Assert.Equal(HttpStatusCode.OK, (await userA.PostAsJsonAsync("/api/auth/register", new
        {
            email = "alice@example.com",
            password = "Password123!",
            displayName = "Alice"
        })).StatusCode);

        Assert.Equal(HttpStatusCode.OK, (await userB.PostAsJsonAsync("/api/auth/register", new
        {
            email = "bob@example.com",
            password = "Password123!",
            displayName = "Bob"
        })).StatusCode);

        var meA = await (await userA.GetAsync("/api/auth/me")).Content.ReadFromJsonAsync<JsonElement>();
        var wsA = meA.GetProperty("activeWorkspaceId").GetGuid();
        var csrfA = meA.GetProperty("csrfToken").GetString()!;

        var meB = await (await userB.GetAsync("/api/auth/me")).Content.ReadFromJsonAsync<JsonElement>();
        var wsB = meB.GetProperty("activeWorkspaceId").GetGuid();
        var csrfB = meB.GetProperty("csrfToken").GetString()!;

        // Alice creates a task via /api/bridge
        var lookupsA = await SendBridgeAsync(userA, csrfA, wsA, "task.lookups.get", new { });
        Assert.True(lookupsA.GetProperty("ok").GetBoolean());
        var taskTypeCode = lookupsA.GetProperty("payload").GetProperty("taskTypes")[0].GetProperty("code").GetString()!;

        var listsA = await SendBridgeAsync(userA, csrfA, wsA, "taskList.list", new { });
        Assert.True(listsA.GetProperty("ok").GetBoolean());
        var listIdA = listsA.GetProperty("payload")[0].GetProperty("id").GetInt32();

        var createdA = await SendBridgeAsync(userA, csrfA, wsA, "task.create", new
        {
            taskListId = listIdA,
            title = "Alice Secret Task",
            tags = new[] { "Incident", "Urgent" },
            taskTypeCode
        });
        Assert.True(createdA.GetProperty("ok").GetBoolean(), createdA.ToString());
        var taskIdA = createdA.GetProperty("payload").GetProperty("id").GetInt32();

        foreach (var text in new[] { "Investigate", "Resolve" })
        {
            var step = await SendBridgeAsync(userA, csrfA, wsA, "task.checklist.create", new { taskId = taskIdA, text });
            Assert.True(step.GetProperty("ok").GetBoolean(), step.ToString());
        }
        var comment = await SendBridgeAsync(userA, csrfA, wsA, "task.comment.create",
            new { taskId = taskIdA, commentText = "Reproduced" });
        Assert.True(comment.GetProperty("ok").GetBoolean(), comment.ToString());

        // Alice uploads a multipart attachment
        using var form = new MultipartFormDataContent();
        var fileBytes = Encoding.UTF8.GetBytes("confidential-log-line");
        form.Add(new ByteArrayContent(fileBytes), "file", "incident.log");
        var uploadRes = await userA.PostAsync($"/api/tasks/{taskIdA}/attachments", form);
        Assert.Equal(HttpStatusCode.OK, uploadRes.StatusCode);
        var attachments = await uploadRes.Content.ReadFromJsonAsync<JsonElement>();
        var attachmentId = attachments[0].GetProperty("id").GetInt32();

        // Alice downloads her attachment
        var dlA = await userA.GetAsync($"/api/attachments/{attachmentId}");
        Assert.Equal(HttpStatusCode.OK, dlA.StatusCode);
        Assert.Equal("confidential-log-line", await dlA.Content.ReadAsStringAsync());

        // Bob CANNOT see Alice's task in his workspace
        var bobList = await SendBridgeAsync(userB, csrfB, wsB, "task.list", new { view = "all" });
        Assert.True(bobList.GetProperty("ok").GetBoolean());
        Assert.Equal(0, bobList.GetProperty("payload").GetArrayLength());

        foreach (var command in new[] { "task.export.markdown", "task.export.html" })
        {
            var report = await SendBridgeAsync(userB, csrfB, wsB, command, new { taskIds = new[] { taskIdA } });
            Assert.False(report.GetProperty("ok").GetBoolean());
        }
        var preview = await SendBridgeAsync(userB, csrfB, wsB, "task.export.checklists.get", new { taskIds = new[] { taskIdA } });
        Assert.True(preview.GetProperty("ok").GetBoolean());
        Assert.Empty(preview.GetProperty("payload").EnumerateArray());

        // Bob CANNOT download Alice's attachment
        var dlB = await userB.GetAsync($"/api/attachments/{attachmentId}");
        Assert.Equal(HttpStatusCode.NotFound, dlB.StatusCode);

        // Bob CANNOT spoof X-Workspace-Id to access Alice's workspace -> 403
        using var spoofReq = new HttpRequestMessage(HttpMethod.Get, "/api/workspaces/export");
        spoofReq.Headers.Add("X-Workspace-Id", wsA.ToString());
        var spoofRes = await userB.SendAsync(spoofReq);
        Assert.Equal(HttpStatusCode.Forbidden, spoofRes.StatusCode);

        // Alice exports her workspace JSON
        var exportA = await userA.GetAsync("/api/workspaces/export");
        Assert.Equal(HttpStatusCode.OK, exportA.StatusCode);
        var exportJson = await exportA.Content.ReadFromJsonAsync<JsonElement>();
        var exportedTask = Assert.Single(exportJson.GetProperty("tasks").EnumerateArray());
        Assert.Equal("Alice Secret Task", exportedTask.GetProperty("title").GetString());
        Assert.Equal(["Incident", "Urgent"], exportedTask.GetProperty("tags").EnumerateArray()
            .Select(tag => tag.GetString()).Order());
        Assert.Equal(["Investigate", "Resolve"], exportedTask.GetProperty("checklist").EnumerateArray()
            .Select(step => step.GetProperty("text").GetString()));
        Assert.Equal("Reproduced", Assert.Single(exportedTask.GetProperty("comments").EnumerateArray())
            .GetProperty("commentText").GetString());
        Assert.NotEmpty(exportedTask.GetProperty("history").EnumerateArray());

        // Alice reads OKF knowledge index over HTTP
        var okfRes = await userA.GetAsync("/api/okf/index.md");
        Assert.Equal(HttpStatusCode.OK, okfRes.StatusCode);
    }

    [Fact]
    public async Task PersonalAccessTokens_EnforceScopesAndRevocation()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var userClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        Assert.Equal(HttpStatusCode.OK, (await userClient.PostAsJsonAsync("/api/auth/register", new
        {
            email = "dev@example.com",
            password = "Password123!",
            displayName = "Dev"
        })).StatusCode);

        // Create a read-only PAT
        var roRes = await userClient.PostAsJsonAsync("/api/tokens", new
        {
            name = "CI Reader",
            scopes = "read"
        });
        Assert.Equal(HttpStatusCode.OK, roRes.StatusCode);
        var roJson = await roRes.Content.ReadFromJsonAsync<JsonElement>();
        var roToken = roJson.GetProperty("rawToken").GetString()!;
        var roTokenId = roJson.GetProperty("id").GetGuid();

        using var patClient = factory.CreateClient();
        patClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", roToken);

        // Read command works via PAT (no CSRF needed for Bearer PAT)
        var readRes = await SendBridgeAsync(patClient, csrfToken: null, workspaceId: null, "taskList.list", new { });
        Assert.True(readRes.GetProperty("ok").GetBoolean());

        // Write command is rejected for read-only PAT
        var writeRes = await SendBridgeAsync(patClient, csrfToken: null, workspaceId: null, "taskList.create", new { name = "Blocked" });
        Assert.False(writeRes.GetProperty("ok").GetBoolean());
        Assert.Equal("Forbidden", writeRes.GetProperty("error").GetProperty("code").GetString());

        // Revoke PAT -> subsequent call gets 401
        var revokeRes = await userClient.DeleteAsync($"/api/tokens/{roTokenId}");
        Assert.Equal(HttpStatusCode.OK, revokeRes.StatusCode);

        using var reqAfterRevoke = new HttpRequestMessage(HttpMethod.Post, "/api/bridge")
        {
            Content = new StringContent(
                JsonSerializer.Serialize(new { messageId = "m1", type = "taskList.list", payload = new { } }),
                Encoding.UTF8,
                "application/json")
        };
        var afterRevoke = await patClient.SendAsync(reqAfterRevoke);
        Assert.Equal(HttpStatusCode.Unauthorized, afterRevoke.StatusCode);
    }

    [Fact]
    public void SqlServerProvider_GeneratesValidTSqlWithoutSqliteCollation()
    {
        var factory = new SqlServerDesignTimeDbContextFactory();
        using var db = factory.CreateDbContext([]);
        var script = db.Database.GenerateCreateScript();

        Assert.Contains("CREATE TABLE [Workspaces]", script);
        Assert.Contains("CREATE TABLE [TaskItems]", script);
        Assert.Contains("CREATE TABLE [AspNetUsers]", script);
        Assert.Contains("CREATE TABLE [ApiTokens]", script);
        Assert.Contains("uniqueidentifier", script, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("NOCASE", script, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task BrowserAssets_RevalidateOnNavigationAndReuseUnchangedFiles()
    {
        await using var factory = CreateFactory("Personal", "SingleUser");
        using var client = factory.CreateClient();

        string[] paths =
        [
            "/", "/index.html", "/login.html", "/css/app.css", "/css/login.css", "/css/dark-theme.css",
            "/js/theme-startup.js", "/js/transport.js", "/js/editor.js", "/js/app.js",
            "/help/using-ligare.md", "/account-help.html", "/help/account-access.md", "/help/demo-access.md", "/manifest.webmanifest"
        ];
        foreach (var path in paths)
        {
            using var stale = new HttpRequestMessage(HttpMethod.Get, path);
            stale.Headers.IfNoneMatch.Add(new EntityTagHeaderValue("\"older-deployment\""));
            using var refreshed = await client.SendAsync(stale);
            Assert.Equal(HttpStatusCode.OK, refreshed.StatusCode);
            Assert.True(refreshed.Headers.CacheControl?.NoCache, $"Expected revalidation for {path}");
            Assert.NotNull(refreshed.Headers.ETag);
            Assert.NotEmpty(await refreshed.Content.ReadAsByteArrayAsync());

            using var current = new HttpRequestMessage(HttpMethod.Get, path);
            current.Headers.IfNoneMatch.Add(refreshed.Headers.ETag);
            using var unchanged = await client.SendAsync(current);
            Assert.Equal(HttpStatusCode.NotModified, unchanged.StatusCode);
            Assert.Empty(await unchanged.Content.ReadAsByteArrayAsync());
        }
    }

    [Fact]
    public async Task SourceHostServesGuidesAddedAfterStartupEvenWhenBuildOutputHasOlderGuides()
    {
        var checkout = Directory.CreateTempSubdirectory("ligare-help-");
        try
        {
            var project = checkout.CreateSubdirectory("Ligare.Web");
            var help = checkout.CreateSubdirectory("docs/help");
            await File.WriteAllTextAsync(Path.Combine(project.FullName, "Ligare.Web.csproj"), "<Project />");
            await using var factory = CreateFactory("Personal", "SingleUser");
            using var host = factory.WithWebHostBuilder(builder => builder.UseContentRoot(project.FullName));
            using var client = host.CreateClient();

            var guide = Path.Combine(help.FullName, "account-access.md");
            await File.WriteAllTextAsync(guide, "# New guide");
            Assert.Equal("# New guide", await client.GetStringAsync("/help/account-access.md"));
            await File.WriteAllTextAsync(guide, "# Updated guide");
            Assert.Equal("# Updated guide", await client.GetStringAsync("/help/account-access.md"));
        }
        finally
        {
            checkout.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task KeyboardHelpGuide_IsServedWithBrowserSafeShortcuts()
    {
        await using var factory = CreateFactory("Personal", "SingleUser");
        using var client = factory.CreateClient();

        var res = await client.GetAsync("/help/using-ligare.md");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);

        var md = await res.Content.ReadAsStringAsync();
        Assert.Contains("## Hotkey map", md);
        Assert.Contains("### Task actions", md);
        Assert.Contains("### List & workspace navigation", md);
        Assert.Contains("### Help and dialogs", md);
        Assert.Contains("**?**", md);
        Assert.Contains("**Ctrl** + **S**", md);
        Assert.Contains("**Alt** + **W**", md);
        Assert.Contains("**Ctrl** + **Shift** + **Enter**", md);
        Assert.Contains("**Cmd** + **Shift** + **F**", md);
        Assert.DoesNotContain("**F1**", md);
        Assert.DoesNotContain("**F8**", md);
        Assert.DoesNotContain("Ctrl+Tab", md);
    }

    [Fact]
    public async Task ExternalAuthSettings_DefaultsToShowInfo_AdminCanToggle_AndConfigEnablesProviders()
    {
        await using (var factory = CreateFactory("MultiUser", "Open"))
        {
            using var adminClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });
            using var memberClient = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

            // Default before any user registers is showExternalAuthInfo = true
            var initialCfg = await adminClient.GetFromJsonAsync<JsonElement>("/api/auth/config");
            Assert.True(initialCfg.GetProperty("showExternalAuthInfo").GetBoolean());
            Assert.False(initialCfg.GetProperty("googleEnabled").GetBoolean());
            Assert.False(initialCfg.GetProperty("entraIdEnabled").GetBoolean());
            Assert.Equal(factory.Store.Provider, initialCfg.GetProperty("databaseProvider").GetString());

            var loginHtml = await adminClient.GetStringAsync("/login.html");
            Assert.Contains("googleInfo", loginHtml);
            Assert.Contains("entraInfo", loginHtml);
            Assert.Contains("dbInfo", loginHtml);
            Assert.Contains("Database:Provider", loginHtml);
            Assert.Contains("Ligare", loginHtml);
            Assert.Contains("confirmPassword", loginHtml);
            Assert.Contains("data-toggle-password", loginHtml);
            Assert.Contains("authCard.classList.add('split')", loginHtml);
            Assert.Contains("First-run setup — Ligare", loginHtml);

            // First user is System Admin and can toggle showExternalAuthInfo off
            var adminReg = await adminClient.PostAsJsonAsync("/api/auth/register", new
            {
                email = "admin@example.com",
                password = "Password123!",
                displayName = "Admin"
            });
            adminReg.EnsureSuccessStatusCode();

            var toggleOff = await adminClient.PutAsJsonAsync("/api/auth/settings", new { showExternalAuthInfo = false });
            Assert.Equal(HttpStatusCode.OK, toggleOff.StatusCode);

            var updatedCfg = await adminClient.GetFromJsonAsync<JsonElement>("/api/auth/config");
            Assert.False(updatedCfg.GetProperty("showExternalAuthInfo").GetBoolean());

            // Non-admin user gets 403 Forbidden
            var memberReg = await memberClient.PostAsJsonAsync("/api/auth/register", new
            {
                email = "member@example.com",
                password = "Password123!",
                displayName = "Member"
            });
            memberReg.EnsureSuccessStatusCode();

            var forbidden = await memberClient.PutAsJsonAsync("/api/auth/settings", new { showExternalAuthInfo = true });
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        // Enabled=true activates provider when credentials are supplied
        await using (var enabledFactory = CreateFactory("MultiUser", "Open", new Dictionary<string, string?>
        {
            ["Auth:Google:Enabled"] = "true",
            ["Auth:Google:ClientId"] = "test-google-client-id",
            ["Auth:Google:ClientSecret"] = "test-google-client-secret",
            ["Auth:EntraId:Enabled"] = "true"
        }))
        {
            using var client = enabledFactory.CreateClient();
            var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
            Assert.True(cfg.GetProperty("googleEnabled").GetBoolean());
            Assert.False(cfg.GetProperty("googleMissingCredentials").GetBoolean());
            Assert.False(cfg.GetProperty("entraIdEnabled").GetBoolean());
            Assert.True(cfg.GetProperty("entraIdMissingCredentials").GetBoolean());
        }
    }

    [Fact]
    public void PostgresProvider_OptionsAndMigrations_AreConfiguredCleanly()
    {
        var opts = new Ligare.Core.Options.DatabaseOptions { Provider = "PostgreSQL" };
        Assert.True(opts.IsPostgres);
        Assert.Equal("Postgres", opts.NormalizedProvider);

        var factory = new Ligare.Data.Postgres.PostgresDesignTimeDbContextFactory();
        using var db = factory.CreateDbContext([]);
        Assert.True(db.IsPostgresProvider);
        Assert.False(db.IsSqliteProvider);
        Assert.NotEmpty(db.Database.GetMigrations());
    }

    [Fact]
    public async Task ManualMigrations_StartupSeedsLookupsAndRestoresMissingLists()
    {
        await using var factory = new TestServerFactory(output, "MultiUser", "Open",
            new() { ["Database:AutoMigrateOnStartup"] = "false" });
        var workspace = new Workspace { Name = "Existing", Slug = "existing" };
        await using (var db = factory.Store.CreateContext())
        {
            await db.Database.MigrateAsync();
            db.Workspaces.Add(workspace);
            await db.SaveChangesAsync();
            Assert.False(await db.TaskTypes.AnyAsync());
        }

        using var client = factory.CreateClient();
        (await client.GetAsync("/health/ready")).EnsureSuccessStatusCode();
        await using var initialized = factory.Store.CreateContext(workspace.Id);
        Assert.True(await initialized.TaskTypes.AnyAsync(t => t.Code == "REQUEST"));
        Assert.Equal(Ligare.Core.Services.TaskListService.DefaultListName, (await initialized.TaskLists.SingleAsync()).Name);
    }

    [Fact]
    public async Task WorkspaceStartup_EnsuresDefaultListWhenWorkspaceHasNoLists()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { HandleCookies = true });

        var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "listcheck@example.com",
            password = "Password123!",
            displayName = "List Checker"
        });
        reg.EnsureSuccessStatusCode();

        using var scope = factory.Services.CreateScope();
        var currentUser = scope.ServiceProvider.GetRequiredService<Ligare.Web.Security.HttpCurrentUserContext>();
        currentUser.BypassTenantFilter = true;

        var db = scope.ServiceProvider.GetRequiredService<Ligare.Core.Data.AppDbContext>();
        var workspaceService = scope.ServiceProvider.GetRequiredService<Ligare.Core.Services.WorkspaceService>();

        var workspace = await db.Workspaces.SingleAsync();
        var initialLists = await db.TaskLists.IgnoreQueryFilters().Where(l => l.WorkspaceId == workspace.Id).ToListAsync();
        Assert.Single(initialLists);
        Assert.Equal(Ligare.Core.Services.TaskListService.DefaultListName, initialLists[0].Name);

        // Simulate a workspace that has no lists before startup
        db.TaskLists.RemoveRange(initialLists);
        await db.SaveChangesAsync();
        Assert.Empty(await db.TaskLists.IgnoreQueryFilters().Where(l => l.WorkspaceId == workspace.Id).ToListAsync());

        var added = await workspaceService.EnsureDefaultListsForAllWorkspacesAsync();
        Assert.Equal(1, added);

        var restored = await db.TaskLists.IgnoreQueryFilters().Where(l => l.WorkspaceId == workspace.Id).ToListAsync();
        Assert.Single(restored);
        Assert.Equal(Ligare.Core.Services.TaskListService.DefaultListName, restored[0].Name);

        // Second call is a no-op
        Assert.Equal(0, await workspaceService.EnsureDefaultListsForAllWorkspacesAsync());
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

    private TestServerFactory CreateFactory(
        string deploymentMode,
        string registrationMode,
        Dictionary<string, string?>? extraConfig = null) =>
        new TestServerFactory(output, deploymentMode, registrationMode, extraConfig);

    private sealed class TestServerFactory(
        ITestOutputHelper output,
        string deploymentMode,
        string registrationMode,
        Dictionary<string, string?>? extraConfig) : WebApplicationFactory<Program>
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
                var settings = new Dictionary<string, string?>
                {
                    ["Logging:LogLevel:Default"] = "Warning",
                    ["Deployment:Mode"] = deploymentMode,
                    ["Auth:RegistrationMode"] = registrationMode,
                    ["Email:Enabled"] = "false",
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
                };
                if (extraConfig is not null)
                {
                    foreach (var kv in extraConfig)
                    {
                        settings[kv.Key] = kv.Value;
                    }
                }
                config.AddInMemoryCollection(settings);
            });
        }

        public override async ValueTask DisposeAsync()
        {
            await base.DisposeAsync();
            await Store.DisposeAsync();
        }
    }
}
