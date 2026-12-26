using System.Security.Cryptography;
using System.Text.Json;
using Ligare.Core.Options;
using Ligare.Core.Services;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace Ligare.Web.Security;

public sealed record MailboxProof(string Email, Guid? InvitationId);

public sealed class AccountMail(IOptions<EmailOptions> settings, IDataProtectionProvider protection,
    IEmailSender sender, TimeProvider clock)
{
    private readonly EmailOptions options = settings.Value;
    private readonly ITimeLimitedDataProtector proofs = protection
        .CreateProtector("Ligare.MailboxProof.v1").ToTimeLimitedDataProtector();
    private readonly List<(string Address, DateTimeOffset Sent)> recent = [];

    public bool Enabled => options.Enabled;
    public bool Ready => Enabled && !string.IsNullOrWhiteSpace(options.SmtpHost)
        && options.SmtpPort is > 0 and <= 65535 && SmtpEmailSender.IsMailbox(options.FromAddress)
        && !options.FromName.Any(char.IsControl)
        && string.IsNullOrEmpty(options.Username) == string.IsNullOrEmpty(options.Password)
        && Uri.TryCreate(options.PublicBaseUrl, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps && uri.UserInfo == "" && uri.Query == "" && uri.Fragment == ""
        && uri.AbsolutePath == "/";
    public string Status => !Enabled ? "disabled" : Ready ? "configured" : "incomplete";
    private string LoginUrl => options.PublicBaseUrl.TrimEnd('/') + "/login.html";

    public MailboxProof? ReadProof(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Length > 8192) return null;
        try
        {
            return JsonSerializer.Deserialize<MailboxProof>(proofs.Unprotect(code));
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    private string VerificationUrl(string address, Guid? invitationId, string? inviteToken, DateTimeOffset expires)
    {
        var proof = proofs.Protect(JsonSerializer.Serialize(new MailboxProof(address, invitationId)), expires);
        return LoginUrl + "#verify=" + Uri.EscapeDataString(proof)
            + (inviteToken is null ? "" : "&invite=" + Uri.EscapeDataString(inviteToken));
    }

    // One instance, bounded memory. Count attempts, including failed SMTP deliveries.
    private Task<bool> SendAsync(string address, string subject, string body, string action, string url, CancellationToken ct)
    {
        if (!Ready || !SmtpEmailSender.IsMailbox(address)) return Task.FromResult(false);
        lock (recent)
        {
            var now = clock.GetUtcNow();
            recent.RemoveAll(x => x.Sent <= now.AddMinutes(-15));
            if (recent.Count >= 300 || recent.Count(x => x.Sent > now.AddMinutes(-1)) >= 30 ||
                recent.Count(x => string.Equals(x.Address, address, StringComparison.OrdinalIgnoreCase)) >= 5)
                return Task.FromResult(false);
            recent.Add((address, now));
        }
        return sender.SendAsync(address, subject, body, action, url, ct);
    }

    public Task<bool> VerifyAsync(string address, Guid? invitationId, string? inviteToken, CancellationToken ct) =>
        SendAsync(address, "Verify your email for Ligare",
            "Open this link within one hour to verify your email and set your password.",
            "Verify email", VerificationUrl(address, invitationId, inviteToken, clock.GetUtcNow().AddHours(1)), ct);

    public async Task<IResult> InvitationAsync(WorkspaceInviteCreatedDto invite, bool local, CancellationToken ct)
    {
        var delivery = "manual";
        if (Enabled && local)
        {
            var purpose = invite.WorkspaceId is null ? "create a Ligare account" : $"join a workspace as {invite.Role}";
            var sent = await SendAsync(invite.Email, "You’re invited to Ligare",
                $"You’ve been invited to {purpose}. This invitation expires {invite.ExpiresUtc:u}.",
                "Accept invitation", VerificationUrl(invite.Email, invite.Id, invite.Token, invite.ExpiresUtc), ct);
            delivery = sent ? "sent" : "failed";
        }
        // The sender can copy the invitation but must never receive the proof of mailbox access.
        return Results.Ok(new { invite.Id, invite.WorkspaceId, invite.Email, invite.Role, invite.Token, invite.ExpiresUtc, delivery });
    }

    public Task<bool> ResetAsync(string address, Guid id, string token, CancellationToken ct) =>
        SendAsync(address, "Reset your Ligare password",
            "Choose a new password within one hour. Your current password stays valid until you make the change.",
            "Reset password", $"{LoginUrl}#reset={Uri.EscapeDataString(token)}&user={id}", ct);

    public Task<bool> TestAsync(string address, CancellationToken ct) =>
        SendAsync(address, "Ligare email test", "Your Ligare server sent this test message.", "Open Ligare", LoginUrl, ct);
}
