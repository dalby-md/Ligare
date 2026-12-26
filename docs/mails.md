# Email Sending and Related Issues

Ligare does **not** currently send email. There is no SMTP, MailKit, or transactional email API integration in the codebase yet. Workspace invitations are shared as copyable links generated in the **Invite** dialog.

This document records the recommended design, hosting considerations, DNS requirements, and operational issues to address if email sending is added later.

## Fit with minimal hosting

Per [ADR 0004 (minimal hosting)](adr-0004-minimal-hosting.md), email must remain **optional**:

- Default to `Email:Enabled = false` so single-instance installs work without an SMTP server or API key.
- Send email directly in the HTTP request path (with a short timeout) rather than requiring a background worker or external queue service.
- Keep copyable invite links working even when email is disabled or delivery fails.

## Recommended .NET 10 implementation

### Library

Use **`MailKit`** (`MailKit.Net.Smtp.SmtpClient` and `MimeKit`) in `Ligare.Core` instead of the obsolete `System.Net.Mail.SmtpClient`.

### Options (`EmailOptions`)

Add a configuration section to `Ligare.Core/Options/AppOptions.cs`:

```json
"Email": {
  "Enabled": false,
  "SmtpHost": "websmtp.simply.com",
  "SmtpPort": 587,
  "UseStartTls": true,
  "Username": "ligare@dalby.md",
  "Password": "",
  "FromAddress": "ligare@dalby.md",
  "FromName": "Ligare"
}
```

Store `Email:Password` outside Git:

- **Local development:** `dotnet user-secrets set "Email:Password" "..." --project Ligare.Web` and run with `ASPNETCORE_ENVIRONMENT=Development` (PowerShell: `$env:ASPNETCORE_ENVIRONMENT = "Development"; dotnet run --project Ligare.Web`; Bash: `ASPNETCORE_ENVIRONMENT=Development dotnet run --project Ligare.Web`).
- **Production, Docker, or IIS:** Set `Email__Enabled`, `Email__SmtpHost`, `Email__SmtpPort`, `Email__UseStartTls`, `Email__Username`, `Email__Password`, `Email__FromAddress`, and `Email__FromName` as environment variables (or in `appsettings.Production.json` outside source control).

### Service abstraction

Register a scoped or singleton `IEmailSender`:

- `SmtpEmailSender` — uses `MailKit.Net.Smtp.SmtpClient` with `SecureSocketOptions.StartTls` (when `UseStartTls` is `true`), `ILogger<SmtpEmailSender>`, and a **10–15 second timeout** so slow or unreachable SMTP servers do not hang HTTP requests.
- `NoOpEmailSender` — registered (or selected) when `Email:Enabled` is `false`.

### Candidate send triggers

| Use case | Notes |
| :--- | :--- |
| Workspace invites (`POST /api/workspaces/{workspaceId}/invites`) | Email the invite link when enabled. Always return the copyable link in the UI response even if sending fails. |
| Local-account password reset / email confirmation | Only relevant when local Identity accounts are enabled; not needed on Google-only Demo Mode instances. |
| Admin test email (**Settings → System admin**) | Useful for verifying SMTP host, port, TLS, and credentials from the live host. |
| Scheduled reminders (e.g. Demo Mode pre-deletion warning) | **Does not fit request-only minimal hosting** cleanly — would require an external cron/scheduled task hitting an endpoint or an optional background worker. |

## Hosting and provider notes

### Shared web hosting (example: Simply.com)

- **SMTP host:**
  - `websmtp.simply.com` on port `587` (STARTTLS) when running **inside** Simply.com's web hosting environment.
  - `smtp.simply.com` on port `587` (STARTTLS) when sending from outside Simply.com (for example, local development).
- **Authentication:** Required — use the full mailbox address on your domain (e.g. `ligare@dalby.md`) and that mailbox's password.
- **From address:** Must match the authenticated mailbox/domain to pass provider checks and avoid spam filters.
- **Outbound port restrictions:** Shared webhotels often block outbound SMTP connections to third-party servers on ports `25` and `587`. Check your host's rules before relying on an external SMTP relay.
- **Volume limits:** Provider `websmtp` relays are meant for low-volume transactional messages (invites, password resets), not bulk mailings or high-frequency task notifications.

### HTTPS transactional email APIs (alternative)

If outbound SMTP ports are blocked or deliverability/bounce visibility matters, use a transactional HTTP API (such as Postmark, Resend, or Brevo):

- Runs over standard HTTPS port `443` (works even when SMTP ports are blocked).
- Avoids shared-hosting SMTP IP reputation issues.
- Provides delivery logs, bounce handling, and easier rate limiting.

## Deliverability and DNS issues

Without proper DNS records, automated mail frequently lands in spam or is rejected outright by Gmail, Outlook, and corporate gateways:

- **SPF:** Ensure the domain's SPF TXT record authorizes the server sending mail (for example, Simply.com's mail servers or your API provider's include entry).
- **DKIM:** Enable DKIM signing for the sending domain in your ISP or email provider control panel.
- **DMARC:** Publish a `_dmarc.<domain>` TXT record (for example, `v=DMARC1; p=none;` to start monitoring, then tighten to `quarantine` or `reject` once SPF/DKIM alignment is verified).
- **Alignment and subdomains:** When Ligare runs on a subdomain such as `ligare.dalby.md`, sending from `ligare@dalby.md` lets you reuse the root domain's existing mailbox and SPF/DKIM/DMARC records. If you send from `noreply@ligare.dalby.md` instead, configure separate SPF, DKIM, and DMARC records for the subdomain.

## Security, reliability, and operational issues

- **Secret handling:** Never commit SMTP passwords or API keys to `appsettings.json` or Git. Use `dotnet user-secrets` locally and environment variables or host secret stores in production.
- **Graceful failure and timeouts:** Keep SMTP timeouts short (10–15 s). On invite creation, log the failure with `ILogger` and still return the copyable invite link so a mail outage does not block team onboarding.
- **Rate limiting and abuse:** Rate limit every endpoint that sends email (especially on public or Demo Mode instances) so attackers cannot turn Ligare into a spam relay or trigger mail bombing.
- **Header injection:** Never put raw user-supplied strings with CR/LF (`\r`, `\n`) into subjects, display names, or custom headers (`MimeKit` helps enforce valid headers, and inputs should still be trimmed/sanitized).
- **Canonical HTTPS links:** Links embedded in emails (invite URLs, password resets) must use the public `https://<your-domain>` origin. Behind a reverse proxy, make sure `X-Forwarded-Proto: https` and `Host` are forwarded so links are not generated with `http://` or `localhost`.
- **Logging hygiene:** Log delivery outcomes, recipient domain or message type, and error codes — never log passwords, API keys, invite tokens, or password-reset links.
- **Compliance and privacy:** Only send transactional messages requested by a user or admin action. On Demo Mode instances, keep email disabled or strictly limited to avoid emailing unverified addresses.
