using System.Net;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Text.Json;
using Ligare.Core.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace Ligare.Tests;

public sealed partial class WebIntegrationTests
{
    private static Task<HttpResponseMessage> RegisterAccount(HttpClient client, string email, string? inviteToken = null) =>
        client.PostAsJsonAsync("/api/auth/register", new { email, password = "Password123!", inviteToken });

    private static async Task<string> Invite(HttpClient client, string email, string endpoint = "/api/invites")
    {
        var response = await client.PostAsJsonAsync(endpoint, new { email, role = "Viewer" });
        response.EnsureSuccessStatusCode();
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public async Task RegistrationAndInvitationPoliciesAreIndependent(bool inviteOnly, bool adminInvitesOnly)
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var admin = factory.CreateClient();
        using var owner = factory.CreateClient();
        using var guest = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        var registration = await RegisterAccount(owner, "owner@example.com");
        var id = (await registration.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("activeWorkspaceId").GetGuid();
        var workspace = $"/api/workspaces/{id}/invites";
        var policy = new { inviteOnly, adminInvitesOnly };
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync("/api/auth/settings", policy)).StatusCode);
        (await admin.PutAsJsonAsync("/api/auth/settings", policy)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { loginBanner = "Test" })).EnsureSuccessStatusCode();
        var config = await guest.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.Equal(inviteOnly ? "InviteOnly" : "Open", config.GetProperty("registrationMode").GetString());
        Assert.Equal(adminInvitesOnly, config.GetProperty("adminInvitesOnly").GetBoolean());
        var me = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(!adminInvitesOnly, me.GetProperty("canInviteUsers").GetBoolean());
        foreach (var endpoint in new[] { workspace, "/api/invites" })
        {
            var response = await owner.PostAsJsonAsync(endpoint, new { email = "new@example.com" });
            Assert.Equal(adminInvitesOnly ? HttpStatusCode.Forbidden : HttpStatusCode.OK, response.StatusCode);
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync("/api/admin/invites", new { email = "new@example.com" })).StatusCode);
        Assert.Equal(inviteOnly ? HttpStatusCode.Forbidden : HttpStatusCode.OK,
            (await RegisterAccount(guest, "guest@example.com")).StatusCode);

        // Owners retain control over workspace membership for people who already have accounts.
        var token = await Invite(owner, "ADMIN@example.com", workspace);
        using var returning = factory.CreateClient();
        var login = await returning.PostAsJsonAsync("/api/auth/login",
            new { email = "admin@example.com", password = "Password123!", inviteToken = token });
        login.EnsureSuccessStatusCode();
        var joined = await returning.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(id, joined.GetProperty("activeWorkspaceId").GetGuid());
        Assert.Equal("Viewer", joined.GetProperty("activeRole").GetString());
    }

    [Fact]
    public async Task AccountInvitationRequiresMatchingTokenAndEmailAndGrantsNoWorkspaceAccess()
    {
        await using var factory = CreateFactory("MultiUser", "InviteOnly");
        using var admin = factory.CreateClient();
        using var guest = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        const string email = "guest@example.com";
        var token = await Invite(admin, email, "/api/admin/invites");
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(guest, email)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(guest, email, "wrong")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(guest, "other@example.com", token)).StatusCode);
        var response = await RegisterAccount(guest, email.ToUpperInvariant(), token);
        response.EnsureSuccessStatusCode();
        var me = await guest.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Single(me.GetProperty("workspaces").EnumerateArray());
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(guest, email, token)).StatusCode);
        (await admin.PutAsJsonAsync("/api/auth/settings", new { inviteOnly = false })).EnsureSuccessStatusCode();
        using var another = factory.CreateClient();
        (await RegisterAccount(another, "another@example.com")).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task RestrictionsRecheckOutstandingInvitesAndRejectExpiredLinks()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var admin = factory.CreateClient();
        using var owner = factory.CreateClient();
        using var guest = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        (await RegisterAccount(owner, "owner@example.com")).EnsureSuccessStatusCode();
        const string email = "guest@example.com";
        var token = await Invite(owner, email);
        (await admin.PutAsJsonAsync("/api/auth/settings", new { inviteOnly = true, adminInvitesOnly = true })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(guest, email, token)).StatusCode);
        var expired = await Invite(admin, email);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var invitation in await db.WorkspaceInvites.ToListAsync())
            invitation.ExpiresUtc = DateTime.UtcNow.AddDays(-1);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(guest, email, expired)).StatusCode);
        (await RegisterAccount(guest, email, await Invite(admin, email))).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData("Personal", "Open")]
    [InlineData("MultiUser", "SingleUser")]
    public async Task SingleUserDeploymentCannotBeOpenedByAdminSettings(string deployment, string mode)
    {
        await using var factory = CreateFactory(deployment, mode);
        using var admin = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { inviteOnly = false })).EnsureSuccessStatusCode();
        var config = await admin.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.Equal("SingleUser", config.GetProperty("registrationMode").GetString());
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.PostAsJsonAsync("/api/invites", new { email = "new@example.com" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(admin, "new@example.com")).StatusCode);
    }

    [Theory]
    [InlineData("Google", true)]
    [InlineData("Google", false)]
    [InlineData("EntraId", true)]
    [InlineData("EntraId", false)]
    public async Task MixedPoliciesApplyOnlyToTheSelectedRegistrationMethod(string scheme, bool localInviteOnly)
    {
        await using var factory = CreateFactory("MultiUser", "InviteOnly", new()
        {
            [$"Auth:{scheme}:Enabled"] = "true",
            [$"Auth:{scheme}:ClientId"] = "test-client",
            [$"Auth:{scheme}:ClientSecret"] = "test-secret",
            ["Auth:EntraId:TenantId"] = "test-tenant"
        });
        using var admin = factory.CreateClient();
        using var local = factory.CreateClient();
        using var external = factory.CreateClient(new() { AllowAutoRedirect = false });
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { localInviteOnly })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { externalInviteOnly = !localInviteOnly })).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { adminInvitesOnly = true })).EnsureSuccessStatusCode();

        var config = await local.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.Equal(localInviteOnly ? "InviteOnly" : "Open", config.GetProperty("localRegistrationMode").GetString());
        Assert.Equal(localInviteOnly ? "Open" : "InviteOnly", config.GetProperty("externalRegistrationMode").GetString());
        Assert.True(config.GetProperty("adminInvitesOnly").GetBoolean());
        Assert.Equal(localInviteOnly ? HttpStatusCode.Forbidden : HttpStatusCode.OK,
            (await RegisterAccount(local, "local@example.com")).StatusCode);
        Assert.Equal(localInviteOnly ? "/" : "/login.html?error=invite_required",
            await ExternalCallback(factory, external, scheme, "external@example.com"));
        if (localInviteOnly)
            (await RegisterAccount(local, "local@example.com", await Invite(admin, "local@example.com"))).EnsureSuccessStatusCode();
        else
            Assert.Equal("/", await ExternalCallback(factory, external, scheme, "external@example.com",
                await Invite(admin, "external@example.com")));
    }

    [Theory]
    [InlineData("Google")]
    [InlineData("EntraId")]
    public async Task ExternalRegistrationRequiresInvitationButReturningUsersCanSignIn(string scheme)
    {
        await using var factory = CreateFactory("MultiUser", "Open", new()
        {
            [$"Auth:{scheme}:Enabled"] = "true",
            [$"Auth:{scheme}:ClientId"] = "test-client",
            [$"Auth:{scheme}:ClientSecret"] = "test-secret",
            ["Auth:EntraId:TenantId"] = "test-tenant",
            ["Auth:EntraId:AutoProvisionTenantUsers"] = "true"
        });
        using var admin = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { inviteOnly = true })).EnsureSuccessStatusCode();
        const string email = "external@example.com";
        var token = await Invite(admin, email);
        Assert.Equal("/login.html?error=invite_required", await Callback(null));
        Assert.Equal("/", await Callback(token));
        Assert.Equal("/", await Callback(null));

        async Task<string?> Callback(string? invitation)
        {
            using var browser = factory.CreateClient(new() { AllowAutoRedirect = false });
            return await ExternalCallback(factory, browser, scheme, email, invitation);
        }
    }

    [Theory]
    [InlineData("MultiUser", "InviteOnly")]
    [InlineData("MultiUser", "SingleUser")]
    [InlineData("Personal", "SingleUser")]
    public async Task DemoAllowsGoogleWithoutInvitationsButProtectsSharedWorkspaces(string deployment, string mode)
    {
        await using var factory = CreateFactory(deployment, mode, new()
        {
            ["Demo:UserRetentionDays"] = "10",
            ["Auth:Google:ClientId"] = "demo-client",
            ["Auth:Google:ClientSecret"] = "demo-secret"
        });
        using var admin = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, admin, "Google", "admin@example.com"));
        foreach (var change in new object[] { new { localInviteOnly = false }, new { externalInviteOnly = true }, new { inviteOnly = true } })
            Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync("/api/auth/settings", change)).StatusCode);
        var saved = await admin.PutAsJsonAsync("/api/auth/settings", new { adminInvitesOnly = true });
        saved.EnsureSuccessStatusCode();
        var updated = await saved.Content.ReadFromJsonAsync<JsonElement>();
        Assert.True(updated.GetProperty("adminInvitesOnly").GetBoolean());
        Assert.Equal("InviteOnly", updated.GetProperty("localRegistrationMode").GetString());
        Assert.Equal("Open", updated.GetProperty("externalRegistrationMode").GetString());
        var config = await admin.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.Equal("Open", config.GetProperty("registrationMode").GetString());
        Assert.False(config.GetProperty("inviteOnly").GetBoolean());
        Assert.Equal("InviteOnly", config.GetProperty("localRegistrationMode").GetString());
        Assert.Equal("Open", config.GetProperty("externalRegistrationMode").GetString());
        Assert.True(config.GetProperty("enableLocalLogin").GetBoolean());
        Assert.False(config.GetProperty("entraIdEnabled").GetBoolean());
        Assert.True(config.GetProperty("googleEnabled").GetBoolean());
        var shared = (await admin.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("activeWorkspaceId").GetGuid();
        var token = await Invite(admin, "viewer@example.com", $"/api/workspaces/{shared}/invites");
        using var passwordUser = factory.CreateClient();
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(passwordUser, "viewer@example.com")).StatusCode);
        foreach (var (email, link) in new[] {
            ("new@example.com", (string?)null), ("wrong@example.com", token), ("stale@example.com", "expired")
        })
        {
            using var guest = factory.CreateClient(new() { AllowAutoRedirect = false });
            Assert.Equal("/", await ExternalCallback(factory, guest, "Google", email, link));
            var me = await guest.GetFromJsonAsync<JsonElement>("/api/auth/me");
            Assert.Single(me.GetProperty("workspaces").EnumerateArray());
            Assert.NotEqual(shared, me.GetProperty("activeWorkspaceId").GetGuid());
            Assert.True(me.GetProperty("demo").GetProperty("requiresAcknowledgement").GetBoolean());
        }

        using var viewer = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, viewer, "Google", "viewer@example.com", token));
        var member = await viewer.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(shared, member.GetProperty("activeWorkspaceId").GetGuid());
        Assert.Equal("Viewer", member.GetProperty("activeRole").GetString());
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task DemoLocalAccountsNeedOneMatchingInvitationAndFollowDemoRetention(bool workspaceInvite)
    {
        await using var factory = CreateFactory("MultiUser", "Open", new()
        {
            ["Demo:UserRetentionDays"] = "10",
            ["Auth:EnableLocalLogin"] = "false",
            ["Auth:Google:ClientId"] = "demo-client",
            ["Auth:Google:ClientSecret"] = "demo-secret"
        });
        using var admin = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, admin, "Google", "admin@example.com"));
        var config = await admin.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.True(config.GetProperty("enableLocalLogin").GetBoolean());
        Assert.True(config.GetProperty("adminInvitesOnly").GetBoolean());
        var shared = (await admin.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("activeWorkspaceId").GetGuid();
        var endpoint = workspaceInvite ? $"/api/workspaces/{shared}/invites" : "/api/invites";
        const string email = "local@example.com";
        using var local = factory.CreateClient();
        var expired = await Invite(admin, email, endpoint);
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            (await db.WorkspaceInvites.SingleAsync()).ExpiresUtc = DateTime.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        var token = await Invite(admin, email, endpoint);
        foreach (var invalid in new[] { null, " ", "invalid", expired })
            Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(local, email, invalid)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(local, "wrong@example.com", token)).StatusCode);
        (await RegisterAccount(local, email.ToUpperInvariant(), token)).EnsureSuccessStatusCode();
        var me = await local.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(me.GetProperty("user").GetProperty("isSystemAdmin").GetBoolean());
        Assert.Equal(workspaceInvite, shared == me.GetProperty("activeWorkspaceId").GetGuid());
        Assert.Equal(workspaceInvite ? "Viewer" : "Owner", me.GetProperty("activeRole").GetString());
        var demo = me.GetProperty("demo");
        Assert.True(demo.GetProperty("requiresAcknowledgement").GetBoolean());
        Assert.InRange(demo.GetProperty("userExpiresUtc").GetDateTime(), DateTime.UtcNow.AddDays(9), DateTime.UtcNow.AddDays(10));
        (await local.PostAsJsonAsync("/api/auth/demo-acknowledge", new { confirmation = "UNDERSTOOD" })).EnsureSuccessStatusCode();
        (await local.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(local, email, token)).StatusCode);
        var credentials = new { email, password = "Password123!" };
        (await local.PostAsJsonAsync("/api/auth/login", credentials)).EnsureSuccessStatusCode();
        var returning = await local.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.False(returning.GetProperty("demo").GetProperty("requiresAcknowledgement").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await local.PostAsJsonAsync("/api/invites", new { email = "other@example.com" })).StatusCode);
        (await admin.PutAsJsonAsync("/api/auth/settings", new { adminInvitesOnly = false })).EnsureSuccessStatusCode();
        var link = await Invite(local, "other@example.com");
        using var other = factory.CreateClient();
        (await RegisterAccount(other, "other@example.com", link)).EnsureSuccessStatusCode();

        (await local.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            var id = me.GetProperty("user").GetProperty("id").GetGuid();
            (await db.Users.SingleAsync(u => u.Id == id)).CreatedUtc = DateTime.UtcNow.AddDays(-11);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await local.PostAsJsonAsync("/api/auth/login", credentials)).StatusCode);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EncryptedInvitationSuggestsANameAndAcceptsALocalOverride(bool workspace)
    {
        await using var factory = CreateFactory("MultiUser", "InviteOnly");
        using var admin = factory.CreateClient();
        using var recipient = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var id = me.GetProperty("activeWorkspaceId").GetGuid();
        var route = workspace ? $"/api/workspaces/{id}/invites" : "/api/invites";
        const string email = "invitee@example.com";
        const string displayName = "Søren Jensen";
        const string password = "Password123!";
        var response = await admin.PostAsJsonAsync(route, new { email, displayName, role = "Viewer" });
        response.EnsureSuccessStatusCode();
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString()!;
        Assert.DoesNotContain(email, token);
        Assert.DoesNotContain(displayName, token);
        using var scope = factory.Services.CreateScope();
        var codes = scope.ServiceProvider.GetRequiredService<Ligare.Core.Services.IInviteCodeProtector>();
        var identity = Assert.IsType<Ligare.Core.Services.InviteIdentity>(codes.Read(token));
        Assert.Equal(email, identity.Email);
        Assert.Equal(displayName, identity.DisplayName);
        async Task<string?> Preview(string code)
        {
            var result = await recipient.PostAsJsonAsync("/api/auth/invite-name", new { inviteToken = code });
            result.EnsureSuccessStatusCode();
            var preview = await result.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Single(preview.EnumerateObject());
            return preview.GetProperty("displayName").GetString();
        }
        Assert.Equal(displayName, await Preview(token));
        var altered = token[..10] + (token[10] == 'A' ? "B" : "A") + token[11..];
        Assert.Null(codes.Read(altered));
        Assert.Null(await Preview(altered));
        Assert.Equal(HttpStatusCode.Forbidden, (await recipient.PostAsJsonAsync("/api/auth/register",
            new { password, inviteToken = altered })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await RegisterAccount(recipient, "other@example.com", token)).StatusCode);
        var edited = workspace ? "Edited Name" : null;
        var signup = await recipient.PostAsJsonAsync("/api/auth/register", new { password, inviteToken = token, displayName = edited });
        signup.EnsureSuccessStatusCode();
        var joined = await recipient.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(email, joined.GetProperty("user").GetProperty("email").GetString());
        Assert.Equal(edited ?? displayName, joined.GetProperty("user").GetProperty("displayName").GetString());
        Assert.Null(await Preview(token));
        Assert.Equal(workspace, joined.GetProperty("activeWorkspaceId").GetGuid() == id);
        Assert.Equal(HttpStatusCode.Forbidden, (await recipient.PostAsJsonAsync("/api/auth/register",
            new { password, inviteToken = token })).StatusCode);
    }

    [Fact]
    public async Task ExistingInviteeUsesCurrentPasswordAndKeepsTheirName()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var admin = factory.CreateClient();
        using var recipient = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        const string email = "existing@example.com";
        (await RegisterAccount(recipient, email)).EnsureSuccessStatusCode();
        (await recipient.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        var id = (await admin.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("activeWorkspaceId").GetGuid();
        var route = $"/api/workspaces/{id}/invites";
        var response = await admin.PostAsJsonAsync(route, new { email, displayName = "Changed name" });
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal(HttpStatusCode.Unauthorized, (await recipient.PostAsJsonAsync("/api/auth/login",
            new { password = "WrongPassword!", inviteToken = token })).StatusCode);
        (await recipient.PostAsJsonAsync("/api/auth/login", new { password = "Password123!", inviteToken = token })).EnsureSuccessStatusCode();
        var joined = await recipient.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(id, joined.GetProperty("activeWorkspaceId").GetGuid());
        Assert.Equal(email, joined.GetProperty("user").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task DemoSharesFiveDistinctRecipientsAcrossAccountAndWorkspaceInvitations()
    {
        await using var factory = CreateFactory("MultiUser", "Open", new()
        {
            ["Demo:UserRetentionDays"] = "10",
            ["Auth:Google:ClientId"] = "demo-client",
            ["Auth:Google:ClientSecret"] = "demo-secret"
        });
        using var admin = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, admin, "Google", "admin@example.com"));
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(5, me.GetProperty("demo").GetProperty("maxInvitedUsersPerUser").GetInt32());
        var endpoint = $"/api/workspaces/{me.GetProperty("activeWorkspaceId").GetGuid()}/invites";
        var token = await Invite(admin, "one@example.com", endpoint);
        using var first = factory.CreateClient();
        (await RegisterAccount(first, "one@example.com", token)).EnsureSuccessStatusCode();
        await Invite(admin, "two@example.com", "/api/admin/invites");
        for (var n = 3; n <= 5; n++) await Invite(admin, $"guest{n}@example.com");
        await Invite(admin, " ONE@EXAMPLE.COM ", endpoint);

        foreach (var route in new[] { endpoint, "/api/invites", "/api/admin/invites" })
        {
            var rejected = await admin.PostAsJsonAsync(route, new { email = "six@example.com" });
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.Contains("5 people", await rejected.Content.ReadAsStringAsync());
        }

        // Each sender has their own allowance.
        (await admin.PutAsJsonAsync("/api/auth/settings", new { adminInvitesOnly = false })).EnsureSuccessStatusCode();
        await Invite(first, "six@example.com");
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        foreach (var invite in await db.WorkspaceInvites.Where(i => i.Email == "one@example.com").ToListAsync())
            invite.ExpiresUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PostAsJsonAsync(endpoint, new { email = "six@example.com" })).StatusCode);
        (await db.WorkspaceInvites.SingleAsync(i => i.Email == "two@example.com")).ExpiresUtc = DateTime.UtcNow.AddMinutes(-1);
        await db.SaveChangesAsync();
        await Invite(admin, "six@example.com", endpoint);
    }

    [Theory]
    [InlineData(0, 0, 2)]
    [InlineData(10, 0, 0)]
    [InlineData(10, 1, 1)]
    public async Task InvitationLimitIsConfigurableAndOnlyAppliesInDemoMode(int days, int limit, int expected)
    {
        await using var factory = CreateFactory("MultiUser", "Open", new()
        {
            ["Demo:UserRetentionDays"] = days.ToString(),
            ["Demo:MaxInvitedUsersPerUser"] = limit.ToString(),
            ["Auth:Google:ClientId"] = "demo-client",
            ["Auth:Google:ClientSecret"] = "demo-secret"
        });
        using var admin = factory.CreateClient(new() { AllowAutoRedirect = false });
        if (days > 0)
            Assert.Equal("/", await ExternalCallback(factory, admin, "Google", "admin@example.com"));
        else
            (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();

        var attempts = await Task.WhenAll(
            admin.PostAsJsonAsync("/api/invites", new { email = "first@example.com" }),
            admin.PostAsJsonAsync("/api/invites", new { email = "second@example.com" }));
        Assert.Equal(expected, attempts.Count(result => result.StatusCode == HttpStatusCode.OK));
        Assert.Equal(2 - expected, attempts.Count(result => result.StatusCode == HttpStatusCode.BadRequest));
        using var scope = factory.Services.CreateScope();
        Assert.Equal(expected, await scope.ServiceProvider.GetRequiredService<AppDbContext>().WorkspaceInvites.CountAsync());
    }

    [Fact]
    public async Task AdminApiTokenCannotBrowseOrAddRegisteredUsers()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var admin = factory.CreateClient();
        using var api = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var path = $"/api/workspaces/{me.GetProperty("activeWorkspaceId").GetGuid()}";
        var token = await admin.PostAsJsonAsync("/api/tokens", new { name = "Reader", scopes = "read" });
        var secret = (await token.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rawToken").GetString();
        api.DefaultRequestHeaders.Authorization = new("Bearer", secret);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.GetAsync(path + "/member-candidates")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PostAsJsonAsync(path + "/members",
            new { userId = Guid.NewGuid(), role = "Viewer" })).StatusCode);
    }

    [Theory]
    [InlineData("Viewer")]
    [InlineData("Editor")]
    [InlineData("Owner")]
    public async Task DirectoryAccessAndDirectMembershipRespectWorkspaceAndPolicy(string role)
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var admin = factory.CreateClient();
        using var owner = factory.CreateClient();
        using var guest = factory.CreateClient();
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        (await RegisterAccount(owner, "owner@example.com")).EnsureSuccessStatusCode();
        (await guest.PostAsJsonAsync("/api/auth/register", new
        {
            email = "guest@example.com", password = "Password123!", displayName = "Alex Grant"
        })).EnsureSuccessStatusCode();

        var me = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var workspace = $"/api/workspaces/{me.GetProperty("activeWorkspaceId").GetGuid()}";
        var search = workspace + "/member-candidates";
        var members = workspace + "/members";
        var userId = (await guest.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("user").GetProperty("id").GetGuid();
        var add = new { userId, role };
        var policy = new { allowOwnerDirectory = true, adminInvitesOnly = true };
        Assert.False(me.GetProperty("canBrowseUsers").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PutAsJsonAsync("/api/auth/settings", policy)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(search)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(members, add)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await admin.GetAsync(search)).StatusCode);
        (await admin.PutAsJsonAsync("/api/auth/settings", policy)).EnsureSuccessStatusCode();
        (await admin.PutAsJsonAsync("/api/auth/settings", new { loginBanner = "Test" })).EnsureSuccessStatusCode();
        me = await owner.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.True(me.GetProperty("canBrowseUsers").GetBoolean());
        Assert.False(me.GetProperty("canInviteUsers").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.GetAsync(search)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsJsonAsync(members, add)).StatusCode);
        foreach (var query in new[] { "aleX", "GUEST@" })
        {
            var match = Assert.Single((await owner.GetFromJsonAsync<JsonElement>(search + "?q=" + query)).EnumerateArray());
            Assert.Equal(userId, match.GetProperty("id").GetGuid());
            Assert.Equal(3, match.EnumerateObject().Count());
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(members, new { userId, role = "Admin" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(members, new { userId = Guid.NewGuid(), role })).StatusCode);
        (await owner.PostAsJsonAsync(members, add)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await owner.PostAsJsonAsync(members, new { userId, role = "Owner" })).StatusCode);
        var people = await guest.GetFromJsonAsync<JsonElement>(members);
        Assert.Contains(people.EnumerateArray(), m => m.GetProperty("email").GetString() == "guest@example.com"
            && m.GetProperty("role").GetString() == role);
        Assert.Single((await owner.GetFromJsonAsync<JsonElement>(search)).EnumerateArray());
        Assert.Equal(role == "Owner" ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await guest.GetAsync(search)).StatusCode);
        (await admin.PutAsJsonAsync("/api/auth/settings", new { allowOwnerDirectory = false })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.GetAsync(search)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await owner.PostAsJsonAsync(members, add)).StatusCode);
        using var scope = factory.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<AppDbContext>().WorkspaceInvites.ToListAsync());
    }

    [Theory]
    [InlineData("Google", true)]
    [InlineData("EntraId", false)]
    public async Task AdminCanAddExternalAccountsAndDemoCountsThemOnce(string scheme, bool demo)
    {
        await using var factory = CreateFactory("MultiUser", "Open", new()
        {
            ["Demo:UserRetentionDays"] = demo ? "10" : "0",
            ["Demo:MaxInvitedUsersPerUser"] = "1",
            [$"Auth:{scheme}:Enabled"] = "true",
            [$"Auth:{scheme}:ClientId"] = "test-client",
            [$"Auth:{scheme}:ClientSecret"] = "test-secret",
            ["Auth:EntraId:TenantId"] = "test-tenant"
        });
        using var admin = factory.CreateClient(new() { AllowAutoRedirect = false });
        using var user = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, admin, scheme, "admin@example.com"));
        Assert.Equal("/", await ExternalCallback(factory, user, scheme, "external@example.com"));
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.True(me.GetProperty("canBrowseUsers").GetBoolean());
        Assert.False((await user.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("canBrowseUsers").GetBoolean());
        var path = $"/api/workspaces/{me.GetProperty("activeWorkspaceId").GetGuid()}";
        var candidate = Assert.Single((await admin.GetFromJsonAsync<JsonElement>(path + "/member-candidates")).EnumerateArray());
        Assert.Equal("external@example.com", candidate.GetProperty("email").GetString());
        (await admin.PostAsJsonAsync(path + "/members", new { userId = candidate.GetProperty("id").GetGuid(), role = "Viewer" })).EnsureSuccessStatusCode();
        await Invite(admin, "external@example.com");
        Assert.Equal(demo ? HttpStatusCode.BadRequest : HttpStatusCode.OK,
            (await admin.PostAsJsonAsync("/api/invites", new { email = "next@example.com" })).StatusCode);
    }

    [Theory]
    [InlineData("Google")]
    [InlineData("EntraId")]
    public async Task ExternalInvitationsUseProviderNamesAndPreserveThemWhenClaimsAreMissing(string scheme)
    {
        await using var factory = CreateFactory("MultiUser", "InviteOnly", new()
        {
            [$"Auth:{scheme}:Enabled"] = "true",
            [$"Auth:{scheme}:ClientId"] = "test-client",
            [$"Auth:{scheme}:ClientSecret"] = "test-secret",
            ["Auth:EntraId:TenantId"] = "test-tenant"
        });
        using var admin = factory.CreateClient();
        using var guest = factory.CreateClient(new() { AllowAutoRedirect = false });
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        const string email = "external@example.com";
        var id = (await admin.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("activeWorkspaceId").GetGuid();
        var invitation = await admin.PostAsJsonAsync("/api/invites", new { email, displayName = "Suggested" });
        var link = (await invitation.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("token").GetString();
        Assert.Equal("/", await ExternalCallback(factory, guest, scheme, email, link, "Søren Jensen"));
        var me = await guest.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("Søren Jensen", me.GetProperty("user").GetProperty("displayName").GetString());
        var workspaceLink = await Invite(admin, email, $"/api/workspaces/{id}/invites");
        Assert.Equal("/", await ExternalCallback(factory, guest, scheme, email, workspaceLink));
        me = await guest.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(id, me.GetProperty("activeWorkspaceId").GetGuid());
        Assert.Equal("Søren Jensen", me.GetProperty("user").GetProperty("displayName").GetString());
        Assert.Equal("/", await ExternalCallback(factory, guest, scheme, email, name: "Updated Name"));
        var members = await admin.GetFromJsonAsync<JsonElement>($"/api/workspaces/{id}/members");
        Assert.Contains(members.EnumerateArray(), m => m.GetProperty("email").GetString() == email
            && m.GetProperty("displayName").GetString() == "Updated Name");

        me = await guest.GetFromJsonAsync<JsonElement>("/api/auth/me");
        guest.DefaultRequestHeaders.Add("X-CSRF-TOKEN", me.GetProperty("csrfToken").GetString());
        (await guest.PutAsJsonAsync("/api/auth/profile", new { displayName = "My chosen name" })).EnsureSuccessStatusCode();
        (await guest.PostAsync("/api/auth/logout", null)).EnsureSuccessStatusCode();
        using var returning = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, returning, scheme, email, name: "Another provider name"));
        var profile = await returning.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("My chosen name", profile.GetProperty("user").GetProperty("displayName").GetString());
    }

    [Fact]
    public async Task ProfileRenameRequiresSessionAndCsrfAndChangesOnlyTheCurrentUsersName()
    {
        await using var factory = CreateFactory("MultiUser", "Open");
        using var admin = factory.CreateClient();
        using var user = factory.CreateClient();
        using var api = factory.CreateClient(new() { AllowAutoRedirect = false });
        const string email = "invited@example.com";
        (await RegisterAccount(admin, "admin@example.com")).EnsureSuccessStatusCode();
        var owner = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var workspace = owner.GetProperty("activeWorkspaceId").GetGuid();
        var token = await Invite(admin, email, $"/api/workspaces/{workspace}/invites");
        (await RegisterAccount(user, email, token)).EnsureSuccessStatusCode();
        const string path = "/api/auth/profile";
        var update = new { displayName = "  Søren J.  ", userId = owner.GetProperty("user").GetProperty("id"),
            email = "changed@example.com", isSystemAdmin = true };
        Assert.Equal(HttpStatusCode.Unauthorized, (await api.PutAsJsonAsync(path, update)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsJsonAsync(path, update)).StatusCode);
        var me = await user.GetFromJsonAsync<JsonElement>("/api/auth/me");
        user.DefaultRequestHeaders.Add("X-CSRF-TOKEN", me.GetProperty("csrfToken").GetString());
        foreach (var displayName in new string?[] { null, " ", "two\nlines", new string('x', 201) })
            Assert.Equal(HttpStatusCode.BadRequest, (await user.PutAsJsonAsync(path, new { displayName })).StatusCode);

        var pat = await admin.PostAsJsonAsync("/api/tokens", new { name = "Test", scopes = "read" });
        var secret = (await pat.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("rawToken").GetString();
        api.DefaultRequestHeaders.Authorization = new("Bearer", secret);
        Assert.Equal(HttpStatusCode.Forbidden, (await api.PutAsJsonAsync(path, update)).StatusCode);

        (await user.PutAsJsonAsync(path, update)).EnsureSuccessStatusCode();
        me = await user.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var profile = me.GetProperty("user");
        Assert.Equal("Søren J.", profile.GetProperty("displayName").GetString());
        Assert.Equal(email, profile.GetProperty("email").GetString());
        Assert.False(profile.GetProperty("isSystemAdmin").GetBoolean());
        var members = await admin.GetFromJsonAsync<JsonElement>($"/api/workspaces/{workspace}/members");
        Assert.Contains(members.EnumerateArray(), m => m.GetProperty("email").GetString() == email
            && m.GetProperty("displayName").GetString() == "Søren J." && m.GetProperty("role").GetString() == "Viewer");
        var unchanged = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal(owner.GetProperty("user").GetProperty("displayName").GetString(),
            unchanged.GetProperty("user").GetProperty("displayName").GetString());
    }

    private static async Task<string?> ExternalCallback(TestServerFactory factory, HttpClient browser,
        string scheme, string email, string? invitation = null, string? name = null)
    {
        // Simulate the provider's completed sign-in using the test server's external cookie.
        using var scope = factory.Services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.NameIdentifier, email)], scheme);
        if (name is not null)
            identity.AddClaim(new Claim(scheme == "Google" ? ClaimTypes.Name : "name", name));
        var properties = new AuthenticationProperties();
        properties.Items["scheme"] = scheme;
        properties.Items["inviteToken"] = invitation;
        await context.SignInAsync(IdentityConstants.ExternalScheme, new ClaimsPrincipal(identity), properties);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/api/auth/external-callback");
        request.Headers.Add("Cookie", context.Response.Headers.SetCookie.Single()!.Split(';')[0]);
        var callback = await browser.SendAsync(request);
        Assert.Equal(HttpStatusCode.Redirect, callback.StatusCode);
        return callback.Headers.Location?.OriginalString;
    }
}
