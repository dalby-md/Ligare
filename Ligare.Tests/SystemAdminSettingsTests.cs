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

public sealed class SystemAdminSettingsTests(ITestOutputHelper output)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    [Fact]
    public async Task SystemSettings_PermissionsAndConfigUpdates_WorkAsSpecified()
    {
        await using var factory = CreateFactory();
        using var admin = factory.CreateClient();
        using var member = factory.CreateClient();

        (await admin.PostAsJsonAsync("/api/auth/register", new
        {
            email = "admin@example.com", password = "Password123!", displayName = "Admin"
        })).EnsureSuccessStatusCode();

        (await member.PostAsJsonAsync("/api/auth/register", new
        {
            email = "member@example.com", password = "Password123!", displayName = "Member"
        })).EnsureSuccessStatusCode();

        // Non-admin is rejected.
        using var forbidden = await member.PutAsJsonAsync("/api/auth/settings", new { showExternalAuthInfo = false });
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        // System admin updates settings.
        using var update = await admin.PutAsJsonAsync("/api/auth/settings", new
        {
            showExternalAuthInfo = false,
            loginBanner = "Scheduled maintenance tonight at 22:00 UTC.",
            allowSystemAdminLogEntryDeletion = true
        });
        Assert.Equal(HttpStatusCode.OK, update.StatusCode);

        var config = await admin.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(config.GetProperty("showExternalAuthInfo").GetBoolean());
        Assert.Equal("Scheduled maintenance tonight at 22:00 UTC.", config.GetProperty("loginBanner").GetString());
        Assert.True(config.GetProperty("allowSystemAdminLogEntryDeletion").GetBoolean());
        Assert.True(config.GetProperty("enableLocalLogin").GetBoolean());
    }

    [Fact]
    public async Task SystemSettings_ValidatesLockoutAndMissingCredentials()
    {
        await using var factory = CreateFactory();
        using var admin = factory.CreateClient();

        (await admin.PostAsJsonAsync("/api/auth/register", new
        {
            email = "admin@example.com", password = "Password123!", displayName = "Admin"
        })).EnsureSuccessStatusCode();

        // Disabling the only active sign-in method (local) is blocked.
        using var lockout = await admin.PutAsJsonAsync("/api/auth/settings", new { enableLocalLogin = false });
        Assert.Equal(HttpStatusCode.BadRequest, lockout.StatusCode);

        // Enabling Google or Entra without configured credentials is blocked.
        using var googleNoCreds = await admin.PutAsJsonAsync("/api/auth/settings", new { googleEnabled = true });
        Assert.Equal(HttpStatusCode.BadRequest, googleNoCreds.StatusCode);

        using var entraNoCreds = await admin.PutAsJsonAsync("/api/auth/settings", new { entraIdEnabled = true });
        Assert.Equal(HttpStatusCode.BadRequest, entraNoCreds.StatusCode);
    }

    [Fact]
    public async Task SystemSettings_EnforcesRuntimeGoogleAndLocalToggles()
    {
        await using var factory = CreateFactory(new()
        {
            ["Auth:Google:Enabled"] = "false",
            ["Auth:Google:ClientId"] = "test-google-client-id",
            ["Auth:Google:ClientSecret"] = "test-google-client-secret"
        });

        using var admin = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });
        using var anon = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        (await admin.PostAsJsonAsync("/api/auth/register", new
        {
            email = "admin@example.com", password = "Password123!", displayName = "Admin"
        })).EnsureSuccessStatusCode();

        // Initially Google is off even though credentials exist.
        var initialConfig = await anon.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(initialConfig.GetProperty("googleEnabled").GetBoolean());
        Assert.True(initialConfig.GetProperty("googleHasCredentials").GetBoolean());

        using var googleOff = await anon.GetAsync("/api/auth/external/google");
        Assert.Equal(HttpStatusCode.BadRequest, googleOff.StatusCode);

        // Turn Google ON and Local OFF without restarting.
        using var enableGoogle = await admin.PutAsJsonAsync("/api/auth/settings", new { googleEnabled = true, enableLocalLogin = false });
        Assert.Equal(HttpStatusCode.OK, enableGoogle.StatusCode);

        using var googleOn = await anon.GetAsync("/api/auth/external/google");
        Assert.Equal(HttpStatusCode.Redirect, googleOn.StatusCode);
        Assert.Contains("accounts.google.com", googleOn.Headers.Location?.ToString() ?? string.Empty);

        using var loginBlocked = await anon.PostAsJsonAsync("/api/auth/login", new
        {
            email = "admin@example.com", password = "Password123!"
        });
        Assert.Equal(HttpStatusCode.BadRequest, loginBlocked.StatusCode);

        using var registerBlocked = await anon.PostAsJsonAsync("/api/auth/register", new
        {
            email = "other@example.com", password = "Password123!", displayName = "Other"
        });
        Assert.Equal(HttpStatusCode.BadRequest, registerBlocked.StatusCode);

        // Turn Local back ON and Google OFF.
        using var switchBack = await admin.PutAsJsonAsync("/api/auth/settings", new { enableLocalLogin = true, googleEnabled = false });
        Assert.Equal(HttpStatusCode.OK, switchBack.StatusCode);

        using var googleOffAgain = await anon.GetAsync("/api/auth/external/google");
        Assert.Equal(HttpStatusCode.BadRequest, googleOffAgain.StatusCode);

        using var loginAllowed = await anon.PostAsJsonAsync("/api/auth/login", new
        {
            email = "admin@example.com", password = "Password123!"
        });
        Assert.Equal(HttpStatusCode.OK, loginAllowed.StatusCode);
    }

    [Fact]
    public async Task SystemSettings_LogEntryDeletion_EnforcesSettingAndAdminRole()
    {
        await using var factory = CreateFactory();
        using var admin = factory.CreateClient();
        using var member = factory.CreateClient();

        (await admin.PostAsJsonAsync("/api/auth/register", new
        {
            email = "admin@example.com", password = "Password123!", displayName = "Admin"
        })).EnsureSuccessStatusCode();

        (await member.PostAsJsonAsync("/api/auth/register", new
        {
            email = "member@example.com", password = "Password123!", displayName = "Member"
        })).EnsureSuccessStatusCode();

        var adminMe = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var adminCsrf = adminMe.GetProperty("csrfToken").GetString();
        var adminWs = adminMe.GetProperty("activeWorkspaceId").GetGuid();

        var memberMe = await member.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var memberCsrf = memberMe.GetProperty("csrfToken").GetString();
        var memberWs = memberMe.GetProperty("activeWorkspaceId").GetGuid();

        // Create a task in the admin's workspace (produces a log entry).
        var lookups = await SendBridgeAsync(admin, adminCsrf, adminWs, "task.lookups.get", new { });
        var taskTypeCode = lookups.GetProperty("payload").GetProperty("taskTypes")[0].GetProperty("code").GetString()!;
        var listsResp = await SendBridgeAsync(admin, adminCsrf, adminWs, "taskList.list", new { });
        var listId = listsResp.GetProperty("payload")[0].GetProperty("id").GetInt32();
        var created = await SendBridgeAsync(admin, adminCsrf, adminWs, "task.create", new
        {
            title = "Audit log test task",
            taskListId = listId,
            taskTypeCode
        });
        Assert.True(created.GetProperty("ok").GetBoolean(), created.ToString());
        var taskId = created.GetProperty("payload").GetProperty("id").GetInt32();

        // Create a task in the member's workspace (produces a log entry).
        var memberListsResp = await SendBridgeAsync(member, memberCsrf, memberWs, "taskList.list", new { });
        var memberListId = memberListsResp.GetProperty("payload")[0].GetProperty("id").GetInt32();
        var memberTask = await SendBridgeAsync(member, memberCsrf, memberWs, "task.create", new
        {
            title = "Member task",
            taskListId = memberListId,
            taskTypeCode
        });
        var memberTaskId = memberTask.GetProperty("payload").GetProperty("id").GetInt32();

        // Default is Off: admin sees canDelete = false and deletion is forbidden.
        var timelineOff = await SendBridgeAsync(admin, adminCsrf, adminWs, "task.timeline.get", new { taskId });
        var logOff = timelineOff.GetProperty("payload").EnumerateArray().First(i => i.GetProperty("kind").GetString() == "log");
        var logId = logOff.GetProperty("id").GetInt32();
        Assert.False(logOff.GetProperty("canDelete").GetBoolean());

        var deleteWhileOff = await SendBridgeAsync(admin, adminCsrf, adminWs, "task.log.delete", new { taskId, logEntryId = logId });
        Assert.False(deleteWhileOff.GetProperty("ok").GetBoolean());
        Assert.Equal("Forbidden", deleteWhileOff.GetProperty("error").GetProperty("code").GetString());

        // Turn toggle On.
        using var enableDelete = await admin.PutAsJsonAsync("/api/auth/settings", new { allowSystemAdminLogEntryDeletion = true });
        Assert.Equal(HttpStatusCode.OK, enableDelete.StatusCode);

        // Non-admin still cannot delete log entries even when toggle is On.
        var memberTimeline = await SendBridgeAsync(member, memberCsrf, memberWs, "task.timeline.get", new { taskId = memberTaskId });
        var memberLog = memberTimeline.GetProperty("payload").EnumerateArray().First(i => i.GetProperty("kind").GetString() == "log");
        Assert.False(memberLog.GetProperty("canDelete").GetBoolean());

        var memberDeleteAttempt = await SendBridgeAsync(member, memberCsrf, memberWs, "task.log.delete", new
        {
            taskId = memberTaskId,
            logEntryId = memberLog.GetProperty("id").GetInt32()
        });
        Assert.False(memberDeleteAttempt.GetProperty("ok").GetBoolean());
        Assert.Equal("Forbidden", memberDeleteAttempt.GetProperty("error").GetProperty("code").GetString());

        // System admin sees canDelete = true and can delete the log entry.
        var timelineOn = await SendBridgeAsync(admin, adminCsrf, adminWs, "task.timeline.get", new { taskId });
        var logOn = timelineOn.GetProperty("payload").EnumerateArray().First(i => i.GetProperty("id").GetInt32() == logId);
        Assert.True(logOn.GetProperty("canDelete").GetBoolean());

        var deleteWhileOn = await SendBridgeAsync(admin, adminCsrf, adminWs, "task.log.delete", new { taskId, logEntryId = logId });
        Assert.True(deleteWhileOn.GetProperty("ok").GetBoolean(), deleteWhileOn.ToString());
        Assert.DoesNotContain(deleteWhileOn.GetProperty("payload").EnumerateArray(),
            i => i.GetProperty("kind").GetString() == "log" && i.GetProperty("id").GetInt32() == logId);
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

    private TestServerFactory CreateFactory(Dictionary<string, string?>? extraConfig = null) =>
        new(output, extraConfig);

    private sealed class TestServerFactory(
        ITestOutputHelper output,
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
            {
                services.ConfigureDbContext<AppDbContext>(options =>
                    options.ConfigureWarnings(warnings => warnings.Throw(
                        RelationalEventId.MultipleCollectionIncludeWarning,
                        CoreEventId.FirstWithoutOrderByAndFilterWarning)));

                // Program.cs reads Auth options before WebApplicationFactory applies ConfigureAppConfiguration.
                if (extraConfig is not null
                    && extraConfig.TryGetValue("Auth:Google:ClientId", out var gId) && !string.IsNullOrWhiteSpace(gId)
                    && extraConfig.TryGetValue("Auth:Google:ClientSecret", out var gSecret) && !string.IsNullOrWhiteSpace(gSecret))
                {
                    services.AddAuthentication().AddGoogle(Ligare.Web.Endpoints.AuthEndpoints.GoogleScheme, options =>
                    {
                        options.SignInScheme = Microsoft.AspNetCore.Identity.IdentityConstants.ExternalScheme;
                        options.ClientId = gId;
                        options.ClientSecret = gSecret;
                    });
                }
            });
            builder.ConfigureAppConfiguration((_, config) =>
            {
                var settings = new Dictionary<string, string?>
                {
                    ["Logging:LogLevel:Default"] = "Warning",
                    ["Deployment:Mode"] = "MultiUser",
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
