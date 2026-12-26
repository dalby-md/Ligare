# Account email

Ligare sends transactional messages over SMTP when both local sign-in and `Email:Enabled` are on. MailKit sends during the HTTP request with a 12-second timeout. There is no background queue or additional service requirement. See [minimal hosting](adr-0004-minimal-hosting.md).

## Configure delivery

Use the following environment settings or the equivalent keys under `Email` in the host configuration. Replace example values with the values for your installation.

| Environment variable | Example | Purpose |
| --- | --- | --- |
| `Email__Enabled` | `true` | Defaults to `false`. Turning this on requires email verification for new local accounts. |
| `Email__PublicBaseUrl` | `https://tasks.example.org` | Public HTTPS origin, without a path, query, credentials or fragment. The request Host header is never used for links in mail. |
| `Email__SmtpHost` | `smtp.example.org` | SMTP server |
| `Email__SmtpPort` | `587` | SMTP port |
| `Email__UseStartTls` | `true` | Require STARTTLS. Use `false` for implicit TLS, typically port 465. An unauthenticated relay on a literal loopback IP with this set to false uses plain SMTP. |
| `Email__Username` | `ligare@example.org` | SMTP login. Leave both credentials empty only for a trusted relay. |
| `Email__Password` | Host secret | Keep the password out of source control. For development, use the Ligare.Web user secrets store. |
| `Email__FromAddress` | `ligare@example.org` | An address your relay permits |
| `Email__FromName` | `Ligare` | Sender name |

Restart the server. In **Settings → System admin**, check **Account email** and choose **Send test email**. The test goes only to the signed-in administrator. A configured status checks the settings. SMTP acceptance does not guarantee inbox delivery. On a new installation, verify SMTP access before opening initial administrator registration to the public.

## What users receive

- **Registration** — The user requests a verification link, opens it and chooses a password. No account or password is stored before this step. The link expires after one hour. Repeating the request sends a new email.
- **Invitation** — The emailed link proves mailbox access and expires with the invitation (seven days by default). A private copy is always available to the sender, even on delivery failure. It omits mailbox proof. A new local user following a copied link requests verification before choosing a password. Existing users sign in as usual.
- **Recovery** — **Forgot password?** sends a one-hour, single-use reset link for an eligible local account. The same confirmation appears for unknown addresses, external-only accounts and failed delivery. Users can retry without disclosing whether an account exists.

## When delivery is unavailable

- With email **disabled**, local registration follows the configured admission policy without checking mailbox ownership. Invitations are copyable. Password reset is unavailable. Never use unverified email addresses as evidence of ownership.
- With email **enabled** but incomplete or temporarily unreachable, keep verification on and fix delivery. Check the relay, credentials, TLS setting, public origin and spam folder. Retry from the form. Existing accounts can still sign in.
- With local sign-in **disabled**, no account email is sent. Invitations can still be shared for external sign-in.
- Keep the Data Protection key ring and application identity stable across restarts. A lost key ring invalidates outstanding links.
- Each instance limits delivery attempts to five per recipient per 15 minutes, 30 per minute overall, and 300 per 15 minutes overall. Existing authentication limits and demo invitation limits also apply. Limits reset when the process restarts.

## Hosting and provider notes

### Shared web hosting (example: Simply.com)

- **SMTP host:**
  - `websmtp.simply.com` on port `587` (STARTTLS) when running **inside** Simply.com's web hosting environment.
  - `smtp.simply.com` on port `587` (STARTTLS) when sending from outside Simply.com (for example, local development).
- **Authentication:** Required — use the full mailbox address on your domain (e.g. `ligare@dalby.md`) and that mailbox's password.
- **From address:** Must match the authenticated mailbox/domain to pass provider checks and avoid spam filters.
- **Outbound port restrictions:** Shared webhotels often block outbound SMTP connections to third-party servers on ports `25` and `587`. Check your host's rules before relying on an external SMTP relay.
- **Volume limits:** Provider `websmtp` relays are meant for low-volume transactional messages (invites, password resets), not bulk mailings or high-frequency task notifications.

## Deliverability and DNS issues

Without proper DNS records, automated mail frequently lands in spam or is rejected outright by Gmail, Outlook, and corporate gateways:

- **SPF:** Ensure the domain's SPF TXT record authorizes the server sending mail (for example, Simply.com's mail servers or your API provider's include entry).
- **DKIM:** Enable DKIM signing for the sending domain in your ISP or email provider control panel.
- **DMARC:** Publish a `_dmarc.<domain>` TXT record (for example, `v=DMARC1; p=none;` to start monitoring, then tighten to `quarantine` or `reject` once SPF/DKIM alignment is verified).
- **Alignment and subdomains:** When Ligare runs on a subdomain such as `ligare.dalby.md`, sending from `ligare@dalby.md` lets you reuse the root domain's existing mailbox and SPF/DKIM/DMARC records. If you send from `noreply@ligare.dalby.md` instead, configure separate SPF, DKIM, and DMARC records for the subdomain.

## Operations

Keep messages and links private. Delivery logs contain the message type and outcome without the link, credentials or recipient address. Avoid logging request bodies. Monitor outbound quotas, especially on public installations. Google and Microsoft sign-in continue to use their existing provider policies.
