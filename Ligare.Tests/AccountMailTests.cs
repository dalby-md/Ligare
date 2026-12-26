using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Ligare.Core.Data;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using MimeKit;

namespace Ligare.Tests;

public sealed partial class WebIntegrationTests
{
    // One loopback SMTP session per message. No DNS, mailbox, credentials or external network.
    private sealed class TestMailbox : IDisposable
    {
        private readonly TcpListener listener = new(IPAddress.Loopback, 0);
        public TestMailbox() => listener.Start();

        public Dictionary<string, string?> Settings => new()
        {
            ["Email:Enabled"] = "true",
            ["Email:SmtpHost"] = "127.0.0.1",
            ["Email:SmtpPort"] = ((IPEndPoint)listener.LocalEndpoint).Port.ToString(),
            ["Email:UseStartTls"] = "false",
            ["Email:Username"] = "",
            ["Email:Password"] = "",
            ["Email:PublicBaseUrl"] = "https://accounts.example.test",
            ["Email:FromAddress"] = "noreply@example.test"
        };

        public async Task<MimeMessage> ReceiveAsync()
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            var ct = timeout.Token;
            using var connection = await listener.AcceptTcpClientAsync(ct);
            await using var stream = connection.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { AutoFlush = true, NewLine = "\r\n" };
            await writer.WriteLineAsync("220 localhost ESMTP");
            while (await reader.ReadLineAsync(ct) is { } command)
            {
                if (command == "DATA")
                {
                    await writer.WriteLineAsync("354 Start mail");
                    var content = new StringBuilder();
                    while (await reader.ReadLineAsync(ct) is { } line && line != ".")
                        content.Append(line.StartsWith("..", StringComparison.Ordinal) ? line[1..] : line).Append("\r\n");
                    await writer.WriteLineAsync("250 OK");
                    using var bytes = new MemoryStream(Encoding.ASCII.GetBytes(content.ToString()));
                    return await MimeMessage.LoadAsync(bytes, ct);
                }
                await writer.WriteLineAsync("250 localhost");
            }
            throw new InvalidOperationException("SMTP session ended before DATA");
        }

        public void Dispose() => listener.Stop();
    }

    private static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> MailLink(MimeMessage message, string email)
    {
        Assert.Equal(email, Assert.Single(message.To.Mailboxes).Address);
        Assert.Equal("noreply@example.test", Assert.Single(message.From.Mailboxes).Address);
        var url = Assert.Single(message.TextBody!.Split('\n'), x => x.StartsWith("https://", StringComparison.Ordinal)).Trim();
        Assert.StartsWith("https://accounts.example.test/login.html#", url);
        Assert.Contains(WebUtility.HtmlEncode(url), message.HtmlBody);
        return QueryHelpers.ParseQuery(new Uri(url).Fragment[1..]);
    }

    private const string MailPassword = "FirstPassword123!";

    private static async Task RegisterByEmail(TestMailbox mailbox, HttpClient client, string email)
    {
        var incoming = mailbox.ReceiveAsync();
        (await client.PostAsJsonAsync("/api/auth/request-verification", new { email })).EnsureSuccessStatusCode();
        var proof = MailLink(await incoming, email)["verify"].ToString();
        (await client.PostAsJsonAsync("/api/auth/register", new { verificationToken = proof, password = MailPassword })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task VerificationRequiresMailboxAccessAndResetIsPrivateAndSingleUse()
    {
        using var mailbox = new TestMailbox();
        await using var factory = CreateFactory("MultiUser", "Open", mailbox.Settings);
        using var client = factory.CreateClient();
        const string email = "owner@example.test";
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAccount(client, email)).StatusCode);
        var incoming = mailbox.ReceiveAsync();
        (await client.PostAsJsonAsync("/api/auth/request-verification", new { email })).EnsureSuccessStatusCode();
        var proof = MailLink(await incoming, email)["verify"].ToString();
        Assert.False((await client.GetFromJsonAsync<JsonElement>("/api/auth/config")).GetProperty("hasAnyUsers").GetBoolean());
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/auth/register",
            new { email = "other@example.test", password = MailPassword, verificationToken = proof })).StatusCode);
        var create = new { password = MailPassword, verificationToken = proof, displayName = "Owner" };
        (await client.PostAsJsonAsync("/api/auth/register", create)).EnsureSuccessStatusCode();
        using var second = factory.CreateClient();
        Assert.False((await second.PostAsJsonAsync("/api/auth/register", create)).IsSuccessStatusCode);
        using (var scope = factory.Services.CreateScope())
            Assert.True(scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.Single().EmailConfirmed);

        var unknown = await second.PostAsJsonAsync("/api/auth/forgot-password", new { email = "unknown@example.test" });
        incoming = mailbox.ReceiveAsync();
        var known = await second.PostAsJsonAsync("/api/auth/forgot-password", new { email });
        Assert.Equal(unknown.StatusCode, known.StatusCode);
        Assert.Equal(await unknown.Content.ReadAsStringAsync(), await known.Content.ReadAsStringAsync());
        var link = MailLink(await incoming, email);
        var userId = link["user"].ToString();
        var token = link["reset"].ToString();
        const string password = "Replacement123!";
        const string reset = "/api/auth/reset-password";
        Assert.Equal(HttpStatusCode.BadRequest, (await second.PostAsJsonAsync(reset, new { userId, token = proof, password })).StatusCode);
        (await second.PostAsJsonAsync(reset, new { userId, token, password })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.BadRequest, (await second.PostAsJsonAsync(reset, new { userId, token, password })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await second.PostAsJsonAsync("/api/auth/login", new { email, password = MailPassword })).StatusCode);
        (await second.PostAsJsonAsync("/api/auth/login", new { email, password })).EnsureSuccessStatusCode();
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task EmailedInvitationsVerifyAddressButTheCopyableCodeAloneDoesNot(bool workspace)
    {
        using var mailbox = new TestMailbox();
        await using var factory = CreateFactory("MultiUser", "InviteOnly", mailbox.Settings);
        using var admin = factory.CreateClient();
        using var guest = factory.CreateClient();
        await RegisterByEmail(mailbox, admin, "admin@example.test");
        var me = await admin.GetFromJsonAsync<JsonElement>("/api/auth/me");
        var id = me.GetProperty("activeWorkspaceId").GetGuid();
        var endpoint = workspace ? $"/api/workspaces/{id}/invites" : "/api/invites";
        const string email = "guest@example.test";
        var incoming = mailbox.ReceiveAsync();
        var invitation = await admin.PostAsJsonAsync(endpoint, new { email, displayName = "Anna", role = "Viewer" });
        invitation.EnsureSuccessStatusCode();
        var response = await invitation.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("sent", response.GetProperty("delivery").GetString());
        var inviteToken = response.GetProperty("token").GetString();
        var link = MailLink(await incoming, email);
        Assert.Equal(inviteToken, link["invite"].ToString());
        var verificationToken = link["verify"].ToString();
        Assert.DoesNotContain(verificationToken, response.ToString());
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAccount(guest, email, inviteToken)).StatusCode);
        var signup = new { verificationToken, inviteToken, password = MailPassword };
        (await guest.PostAsJsonAsync("/api/auth/register", signup)).EnsureSuccessStatusCode();
        var profile = await guest.GetFromJsonAsync<JsonElement>("/api/auth/me");
        Assert.Equal("Anna", profile.GetProperty("user").GetProperty("displayName").GetString());
        Assert.Equal(workspace ? "Viewer" : "Owner", profile.GetProperty("activeRole").GetString());
        Assert.False((await guest.PostAsJsonAsync("/api/auth/register", signup)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await guest.PostAsync("/api/auth/test-email", null)).StatusCode);
        admin.DefaultRequestHeaders.Add("X-CSRF-TOKEN", me.GetProperty("csrfToken").GetString());
        incoming = mailbox.ReceiveAsync();
        (await admin.PostAsync("/api/auth/test-email", null)).EnsureSuccessStatusCode();
        Assert.Equal("admin@example.test", Assert.Single((await incoming).To.Mailboxes).Address);
    }

    [Fact]
    public async Task CopiedInvitationsCanRequestVerificationOnlyForTheirOwnMailboxAndInvitation()
    {
        using var mailbox = new TestMailbox();
        await using var factory = CreateFactory("MultiUser", "InviteOnly", mailbox.Settings);
        using var admin = factory.CreateClient();
        using var guest = factory.CreateClient();
        await RegisterByEmail(mailbox, admin, "admin@example.test");
        const string email = "invitee@example.test";
        const string request = "/api/auth/request-verification";
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync(request, new { email })).StatusCode);
        var incoming = mailbox.ReceiveAsync();
        var inviteToken = await Invite(admin, email);
        await incoming;
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync(request,
            new { inviteToken, email = "wrong@example.test" })).StatusCode);
        incoming = mailbox.ReceiveAsync();
        (await guest.PostAsJsonAsync(request, new { inviteToken })).EnsureSuccessStatusCode();
        var proof = MailLink(await incoming, email)["verify"].ToString();
        incoming = mailbox.ReceiveAsync();
        var other = await Invite(admin, email);
        await incoming;
        Assert.Equal(HttpStatusCode.BadRequest, (await guest.PostAsJsonAsync("/api/auth/register",
            new { verificationToken = proof, inviteToken = other, password = MailPassword })).StatusCode);
        (await guest.PostAsJsonAsync("/api/auth/register",
            new { verificationToken = proof, inviteToken, password = MailPassword })).EnsureSuccessStatusCode();
    }

    [Fact]
    public async Task LocalLoginDisabledSuppressesMailAndRecovery()
    {
        using var mailbox = new TestMailbox();
        var settings = mailbox.Settings;
        settings["Auth:EnableLocalLogin"] = "false";
        settings["Auth:Google:Enabled"] = "true";
        settings["Auth:Google:ClientId"] = "test";
        settings["Auth:Google:ClientSecret"] = "test";
        await using var factory = CreateFactory("MultiUser", "Open", settings);
        using var admin = factory.CreateClient(new() { AllowAutoRedirect = false });
        Assert.Equal("/", await ExternalCallback(factory, admin, "Google", "admin@example.test"));
        var result = await admin.PostAsJsonAsync("/api/invites", new { email = "guest@example.test" });
        result.EnsureSuccessStatusCode();
        Assert.Equal("manual", (await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("delivery").GetString());
        foreach (var route in new[] { "request-verification", "forgot-password" })
            Assert.Equal(HttpStatusCode.ServiceUnavailable,
                (await admin.PostAsJsonAsync("/api/auth/" + route, new { email = "admin@example.test" })).StatusCode);
    }

    [Fact]
    public async Task VerificationRejectsHeaderInjectionAndLimitsRepeatedDelivery()
    {
        using var mailbox = new TestMailbox();
        await using var factory = CreateFactory("MultiUser", "Open", mailbox.Settings);
        using var client = factory.CreateClient();
        const string endpoint = "/api/auth/request-verification";
        const string email = "test@example.test";
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(endpoint,
            new { email = "test@example.test\r\nBcc: other@example.test" })).StatusCode);
        for (var i = 0; i < 5; i++)
        {
            var incoming = mailbox.ReceiveAsync();
            (await client.PostAsJsonAsync(endpoint, new { email })).EnsureSuccessStatusCode();
            MailLink(await incoming, email);
        }
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync(endpoint,
            new { email = email.ToUpperInvariant() })).StatusCode);
    }

    [Fact]
    public async Task MailOutageKeepsCopyableInvitesAndNeverBypassesVerification()
    {
        using var mailbox = new TestMailbox();
        await using var factory = CreateFactory("MultiUser", "Open", mailbox.Settings);
        using var admin = factory.CreateClient();
        await RegisterByEmail(mailbox, admin, "admin@example.test");
        mailbox.Dispose();
        const string email = "next@example.test";
        var invitation = await admin.PostAsJsonAsync("/api/invites", new { email });
        invitation.EnsureSuccessStatusCode();
        var response = await invitation.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("failed", response.GetProperty("delivery").GetString());
        var token = response.GetProperty("token").GetString();
        Assert.False(string.IsNullOrEmpty(token));
        using var guest = factory.CreateClient();
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await guest.PostAsJsonAsync("/api/auth/request-verification", new { email })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await RegisterAccount(guest, email, token)).StatusCode);
    }

    [Theory]
    [InlineData(false, "disabled")]
    [InlineData(true, "incomplete")]
    public async Task MailFallbackIsOnlyUsedWhenDisabled(bool enabled, string expected)
    {
        await using var factory = CreateFactory("MultiUser", "Open", new()
        {
            ["Email:Enabled"] = enabled.ToString(), ["Email:PublicBaseUrl"] = "http://insecure.example"
        });
        using var client = factory.CreateClient();
        var config = await client.GetFromJsonAsync<JsonElement>("/api/auth/config");
        Assert.Equal(expected, config.GetProperty("emailStatus").GetString());
        const string email = "local@example.test";
        Assert.Equal(!enabled, (await RegisterAccount(client, email)).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/auth/forgot-password", new { email })).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await client.PostAsJsonAsync("/api/auth/reset-password",
            new { userId = Guid.NewGuid(), token = "unused", password = MailPassword })).StatusCode);
    }
}
