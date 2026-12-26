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
        Assert.False(config.GetProperty("enableLocalLogin").GetBoolean());
        Assert.False(config.GetProperty("entraIdEnabled").GetBoolean());
        Assert.True(config.GetProperty("googleEnabled").GetBoolean());
        var shared = (await admin.GetFromJsonAsync<JsonElement>("/api/auth/me")).GetProperty("activeWorkspaceId").GetGuid();
        var token = await Invite(admin, "viewer@example.com", $"/api/workspaces/{shared}/invites");
        using var passwordUser = factory.CreateClient();
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAccount(passwordUser, "viewer@example.com", token)).StatusCode);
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

    private static async Task<string?> ExternalCallback(TestServerFactory factory, HttpClient browser,
        string scheme, string email, string? invitation = null)
    {
        // Simulate the provider's completed sign-in using the test server's external cookie.
        using var scope = factory.Services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        var identity = new ClaimsIdentity([new Claim(ClaimTypes.Email, email), new Claim(ClaimTypes.NameIdentifier, email)], scheme);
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
