using System.Net;
using Ligare.Core.Options;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace Ligare.Core.Services;

public interface IEmailSender
{
    Task<bool> SendAsync(string recipient, string subject, string description, string action, string url, CancellationToken ct);
}

public sealed class SmtpEmailSender(IOptions<EmailOptions> settings, ILogger<SmtpEmailSender> logger) : IEmailSender
{
    public static bool IsMailbox(string? value) =>
        !string.IsNullOrWhiteSpace(value) && value.Length <= 256 && !value.Any(char.IsControl) &&
        MailboxAddress.TryParse(value, out var address) && address.Address == value && value.Contains('@');

    public async Task<bool> SendAsync(string recipient, string subject, string description, string action, string url, CancellationToken ct)
    {
        var config = settings.Value;
        if (!config.Enabled || !IsMailbox(recipient)) return false;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(12));
        try
        {
            var message = new MimeMessage();
            message.From.Add(new MailboxAddress(config.FromName, config.FromAddress));
            message.To.Add(new MailboxAddress("", recipient));
            message.Subject = subject;
            var body = new BodyBuilder
            {
                TextBody = $"Ligare\n\n{description}\n\n{action}\n{url}\n\nIf you didn't expect this email, you can ignore it.",
                HtmlBody = $"""
                    <div style="font:16px/1.5 system-ui,sans-serif;color:#142a39;max-width:520px;margin:auto;padding:24px">
                      <strong style="font-size:22px">Ligare</strong>
                      <h1 style="font-size:20px">{WebUtility.HtmlEncode(subject)}</h1>
                      <p>{WebUtility.HtmlEncode(description)}</p>
                      <a style="display:inline-block;padding:10px 18px;background:#176e67;color:white;border-radius:6px" href="{WebUtility.HtmlEncode(url)}">{WebUtility.HtmlEncode(action)}</a>
                      <p style="font-size:14px">If you didn't expect this email, you can ignore it.</p>
                    </div>
                    """
            };
            message.Body = body.ToMessageBody();
            using var client = new SmtpClient();
            var security = config.UseStartTls ? SecureSocketOptions.StartTls : SecureSocketOptions.SslOnConnect;
            // Allow an unauthenticated relay only on the same host without TLS.
            if (!config.UseStartTls && config.Username.Length == 0 &&
                IPAddress.TryParse(config.SmtpHost, out var ip) && IPAddress.IsLoopback(ip))
                security = SecureSocketOptions.None;
            await client.ConnectAsync(config.SmtpHost, config.SmtpPort, security, timeout.Token);
            if (config.Username.Length > 0)
                await client.AuthenticateAsync(config.Username, config.Password, timeout.Token);
            await client.SendAsync(message, timeout.Token);
            logger.LogInformation("SMTP accepted {MessageType}", subject);
            return true;
        }
        catch (Exception ex) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning("SMTP delivery failed for {MessageType} ({Failure})", subject, ex.GetType().Name);
            return false;
        }
    }
}
