using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit.Abstractions;
using Ligare.Core.Data;
using Ligare.Core.Services;

namespace Ligare.Tests;

public sealed class DemoModeTests(ITestOutputHelper output)
{
    [Fact]
    public async Task DemoMode_ZeroRetentionDays_RemainsDisabled()
    {
        await using var factory = CreateFactory(retentionDays: 0);
        using var client = factory.CreateClient();

        var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.False(cfg.GetProperty("demoMode").GetBoolean());
        Assert.Equal(0, cfg.GetProperty("demoRetentionDays").GetInt32());
        Assert.True(cfg.GetProperty("enableLocalLogin").GetBoolean());
    }

    [Fact]
    public async Task DemoMode_RequiresInvitationEvenBeforeBootstrapAndBlocksEntra()
    {
        await using var factory = CreateFactory(retentionDays: 7);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.True(cfg.GetProperty("demoMode").GetBoolean());
        Assert.Equal(7, cfg.GetProperty("demoRetentionDays").GetInt32());
        Assert.True(cfg.GetProperty("enableLocalLogin").GetBoolean());
        Assert.False(cfg.GetProperty("entraIdEnabled").GetBoolean());

        using var reg = await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "demo@example.com", password = "Password123!", displayName = "Demo"
        });
        Assert.Equal(HttpStatusCode.Forbidden, reg.StatusCode);
        Assert.Equal("InviteRequired", (await reg.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());

        using var login = await client.PostAsJsonAsync("/api/auth/login", new
        {
            email = "demo@example.com", password = "Password123!"
        });
        Assert.Equal(HttpStatusCode.Unauthorized, login.StatusCode);
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("hasAnyUsers").GetBoolean());

        using var entra = await client.GetAsync("/api/auth/external/entraid");
        Assert.Equal(HttpStatusCode.BadRequest, entra.StatusCode);
        Assert.Equal("DemoMode", (await entra.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("error").GetString());
    }

    [Fact]
    public async Task DemoMode_ForcesGoogleActiveWhenCredentialsExist_EvenIfStoredToggleIsFalse()
    {
        await using var factory = CreateFactory(retentionDays: 30, extraConfig: new()
        {
            ["Auth:Google:Enabled"] = "true",
            ["Auth:Google:ClientId"] = "demo-google-client-id",
            ["Auth:Google:ClientSecret"] = "demo-google-client-secret"
        });

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var admin = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "admin@example.com",
                Email = "admin@example.com",
                DisplayName = "Admin",
                IsSystemAdmin = true,
                CreatedUtc = DateTime.UtcNow
            };
            db.Users.Add(admin);
            db.UserPreferences.Add(new UserPreference
            {
                UserId = admin.Id,
                PreferencesJson = """{"loginBanner":"Hello","googleEnabled":false}""",
                UpdatedUtc = DateTime.UtcNow
            });
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        var cfg = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.True(cfg.GetProperty("demoMode").GetBoolean());
        Assert.True(cfg.GetProperty("googleHasCredentials").GetBoolean());
        Assert.True(cfg.GetProperty("googleEnabled").GetBoolean());
        Assert.False(cfg.GetProperty("googleMissingCredentials").GetBoolean());
        Assert.Equal("Hello", cfg.GetProperty("loginBanner").GetString());
    }

    [Fact]
    public async Task DemoMode_AcknowledgementAndInvitedWorkspaceExpiryDates_WorkAsSpecified()
    {
        await using var factory = CreateFactory(retentionDays: 7);
        var now = DateTime.UtcNow;
        var adminCreated = now.AddDays(-20);
        var ownerCreated = now.AddDays(-5);
        var guestCreated = now.AddDays(-1);

        Guid adminWsId, ownerWsId;
        string guestAdminWsToken, guestOwnerWsToken;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var wsService = scope.ServiceProvider.GetRequiredService<WorkspaceService>();
            var tokenService = scope.ServiceProvider.GetRequiredService<ApiTokenService>();
            var current = scope.ServiceProvider.GetRequiredService<Ligare.Web.Security.HttpCurrentUserContext>();
            current.BypassTenantFilter = true;

            var admin = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "admin@example.com",
                Email = "admin@example.com",
                DisplayName = "Admin",
                IsSystemAdmin = true,
                CreatedUtc = adminCreated
            };
            var owner = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "owner@example.com",
                Email = "owner@example.com",
                DisplayName = "Owner",
                IsSystemAdmin = false,
                CreatedUtc = ownerCreated
            };
            var guest = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "guest@example.com",
                Email = "guest@example.com",
                DisplayName = "Guest",
                IsSystemAdmin = false,
                CreatedUtc = guestCreated
            };
            db.Users.AddRange(admin, owner, guest);
            await db.SaveChangesAsync();

            var adminWs = await wsService.CreateSharedWorkspaceAsync(admin.Id, "Admin Team");
            adminWsId = adminWs.Id;

            var ownerWs = await wsService.CreateSharedWorkspaceAsync(owner.Id, "Owner Team");
            ownerWsId = ownerWs.Id;

            db.WorkspaceMembers.AddRange(
                new WorkspaceMember { WorkspaceId = adminWsId, UserId = guest.Id, Role = WorkspaceRoles.Editor },
                new WorkspaceMember { WorkspaceId = ownerWsId, UserId = guest.Id, Role = WorkspaceRoles.Editor });
            await db.SaveChangesAsync();

            guestAdminWsToken = (await tokenService.CreateAsync(guest.Id, adminWsId, "t1", "read,write", null)).RawToken;
            guestOwnerWsToken = (await tokenService.CreateAsync(guest.Id, ownerWsId, "t2", "read,write", null)).RawToken;
        }

        // Guest viewing Owner's workspace sees both distinct expiry dates and requires acknowledgement.
        using var guestOwnerClient = factory.CreateClient();
        guestOwnerClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guestOwnerWsToken);

        var meOwnerWs = await guestOwnerClient.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var demoOwnerWs = meOwnerWs.GetProperty("demo");
        Assert.True(demoOwnerWs.GetProperty("enabled").GetBoolean());
        Assert.Equal(7, demoOwnerWs.GetProperty("retentionDays").GetInt32());
        Assert.False(demoOwnerWs.GetProperty("isExempt").GetBoolean());
        Assert.True(demoOwnerWs.GetProperty("requiresAcknowledgement").GetBoolean());

        var userExp = demoOwnerWs.GetProperty("userExpiresUtc").GetDateTime();
        var wsExp = demoOwnerWs.GetProperty("activeWorkspaceExpiresUtc").GetDateTime();
        Assert.True(Math.Abs((userExp - guestCreated.AddDays(7)).TotalSeconds) < 5);
        Assert.True(Math.Abs((wsExp - ownerCreated.AddDays(7)).TotalSeconds) < 5);

        // Wrong confirmation text is rejected.
        using var badAck = await guestOwnerClient.PostAsJsonAsync("/api/auth/demo-acknowledge", new { confirmation = "ok" });
        Assert.Equal(HttpStatusCode.BadRequest, badAck.StatusCode);

        // Exact "UNDERSTOOD" is accepted and clears requiresAcknowledgement.
        using var goodAck = await guestOwnerClient.PostAsJsonAsync("/api/auth/demo-acknowledge", new { confirmation = "UNDERSTOOD" });
        Assert.Equal(HttpStatusCode.OK, goodAck.StatusCode);

        var meAfterAck = await guestOwnerClient.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(meAfterAck.GetProperty("demo").GetProperty("requiresAcknowledgement").GetBoolean());

        // Guest viewing Admin's workspace sees own userExpiresUtc and null activeWorkspaceExpiresUtc.
        using var guestAdminClient = factory.CreateClient();
        guestAdminClient.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", guestAdminWsToken);

        var meAdminWs = await guestAdminClient.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var demoAdminWs = meAdminWs.GetProperty("demo");
        Assert.Equal(JsonValueKind.Null, demoAdminWs.GetProperty("activeWorkspaceExpiresUtc").ValueKind);
        Assert.NotEqual(JsonValueKind.Null, demoAdminWs.GetProperty("userExpiresUtc").ValueKind);
    }

    [Fact]
    public async Task DemoRetentionSweep_DeletesExpiredUsersAndOwnedWorkspaces_PreservesAdminsAndActiveUsers()
    {
        await using var factory = CreateFactory(retentionDays: 7);
        var now = DateTime.UtcNow;

        Guid adminId, expiredId, activeId;
        Guid adminWsId, expiredPersonalWsId, expiredSharedWsId, activePersonalWsId;

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var wsService = scope.ServiceProvider.GetRequiredService<WorkspaceService>();
            var current = scope.ServiceProvider.GetRequiredService<Ligare.Web.Security.HttpCurrentUserContext>();
            current.BypassTenantFilter = true;

            var admin = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "admin@example.com",
                Email = "admin@example.com",
                DisplayName = "Admin",
                IsSystemAdmin = true,
                CreatedUtc = now.AddDays(-30)
            };
            var expired = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "expired@example.com",
                Email = "expired@example.com",
                DisplayName = "Expired",
                IsSystemAdmin = false,
                CreatedUtc = now.AddDays(-10)
            };
            var active = new AppUser
            {
                Id = Guid.NewGuid(),
                UserName = "active@example.com",
                Email = "active@example.com",
                DisplayName = "Active",
                IsSystemAdmin = false,
                CreatedUtc = now.AddDays(-1)
            };
            adminId = admin.Id;
            expiredId = expired.Id;
            activeId = active.Id;

            db.Users.AddRange(admin, expired, active);
            await db.SaveChangesAsync();

            adminWsId = (await wsService.EnsurePersonalWorkspaceAsync(admin)).Id;
            expiredPersonalWsId = (await wsService.EnsurePersonalWorkspaceAsync(expired)).Id;
            expiredSharedWsId = (await wsService.CreateSharedWorkspaceAsync(expired.Id, "Expired Shared")).Id;
            activePersonalWsId = (await wsService.EnsurePersonalWorkspaceAsync(active)).Id;

            // Active user is invited to expired user's shared workspace.
            db.WorkspaceMembers.Add(new WorkspaceMember
            {
                WorkspaceId = expiredSharedWsId,
                UserId = active.Id,
                Role = WorkspaceRoles.Editor
            });

            // Add tasks, tags, comments, and a TaskRelation inside expiredSharedWsId to test Restrict FKs.
            var list = await db.TaskLists.IgnoreQueryFilters().Where(l => l.WorkspaceId == expiredSharedWsId).OrderBy(l => l.Id).FirstAsync();
            var status = await db.TaskStatuses.OrderBy(s => s.Id).FirstAsync();
            var priority = await db.TaskPriorities.OrderBy(p => p.Id).FirstAsync();
            var type = await db.TaskTypes.OrderBy(t => t.Id).FirstAsync();
            var relType = await db.TaskRelationTypes.OrderBy(r => r.Id).FirstAsync();

            var tag = new TaskTag { WorkspaceId = expiredSharedWsId, Value = "demo-tag" };
            var task1 = new TaskItem
            {
                WorkspaceId = expiredSharedWsId,
                TaskListId = list.Id,
                Title = "Task 1",
                TaskStatusId = status.Id,
                TaskPriorityId = priority.Id,
                TaskTypeId = type.Id,
                CreatedAt = now,
                UpdatedAt = now
            };
            var task2 = new TaskItem
            {
                WorkspaceId = expiredSharedWsId,
                TaskListId = list.Id,
                Title = "Task 2",
                TaskStatusId = status.Id,
                TaskPriorityId = priority.Id,
                TaskTypeId = type.Id,
                CreatedAt = now,
                UpdatedAt = now
            };
            db.TaskTags.Add(tag);
            db.TaskItems.AddRange(task1, task2);
            await db.SaveChangesAsync();

            db.TaskRelations.Add(new TaskRelation
            {
                SourceTaskId = task1.Id,
                TargetTaskId = task2.Id,
                TaskRelationTypeId = relType.Id,
                CreatedAt = now
            });
            db.TaskComments.Add(new TaskComment { TaskId = task1.Id, CommentText = "Bye", CreatedAt = now });
            await db.SaveChangesAsync();

            var sweep = scope.ServiceProvider.GetRequiredService<DemoRetentionService>();
            var deletedCount = await sweep.RunSweepAsync(force: true);
            Assert.Equal(1, deletedCount);
        }

        await using (var verifyScope = factory.Services.CreateAsyncScope())
        {
            var db = verifyScope.ServiceProvider.GetRequiredService<AppDbContext>();
            var userIds = await db.Users.IgnoreQueryFilters().Select(u => u.Id).ToListAsync();
            var wsIds = await db.Workspaces.IgnoreQueryFilters().Select(w => w.Id).ToListAsync();

            Assert.DoesNotContain(expiredId, userIds);
            Assert.Contains(adminId, userIds);
            Assert.Contains(activeId, userIds);

            Assert.DoesNotContain(expiredPersonalWsId, wsIds);
            Assert.DoesNotContain(expiredSharedWsId, wsIds);
            Assert.Contains(adminWsId, wsIds);
            Assert.Contains(activePersonalWsId, wsIds);
        }
    }

    [Fact]
    public async Task StaleAuthCookie_ForDeletedUser_SignsOutAndRejectsBridge()
    {
        await using var factory = CreateFactory(retentionDays: 0);
        using var client = factory.CreateClient();

        (await client.PostAsJsonAsync("/api/auth/register", new
        {
            email = "stale@example.com", password = "Password123!", displayName = "Stale"
        })).EnsureSuccessStatusCode();

        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var user = await db.Users.IgnoreQueryFilters().SingleAsync(u => u.Email == "stale@example.com");
            var workspaces = await db.Workspaces.IgnoreQueryFilters().ToListAsync();
            var lists = await db.TaskLists.IgnoreQueryFilters().ToListAsync();
            db.TaskLists.RemoveRange(lists);
            db.Workspaces.RemoveRange(workspaces);
            db.Users.Remove(user);
            await db.SaveChangesAsync();
        }

        var me = await client.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(me.GetProperty("authenticated").GetBoolean());

        using var bridge = await client.PostAsJsonAsync("/api/bridge", new
        {
            messageId = "stale-test",
            type = "taskList.list",
            payload = new { }
        });
        Assert.Equal(HttpStatusCode.Unauthorized, bridge.StatusCode);
    }

    private TestServerFactory CreateFactory(int retentionDays, Dictionary<string, string?>? extraConfig = null) =>
        new(output, retentionDays, extraConfig);

    private sealed class TestServerFactory(
        ITestOutputHelper output,
        int retentionDays,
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
                    ["Deployment:Mode"] = "MultiUser",
                    ["Auth:RegistrationMode"] = "Open",
                    ["Email:Enabled"] = "false",
                    ["Auth:EnableLocalLogin"] = "true",
                    ["Auth:Google:Enabled"] = "false",
                    ["Auth:Google:ClientId"] = "",
                    ["Auth:Google:ClientSecret"] = "",
                    ["Auth:EntraId:Enabled"] = "false",
                    ["Auth:EntraId:TenantId"] = "",
                    ["Auth:EntraId:ClientId"] = "",
                    ["Auth:EntraId:ClientSecret"] = "",
                    ["Demo:UserRetentionDays"] = retentionDays.ToString(),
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
