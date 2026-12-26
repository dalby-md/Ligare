# Microsoft Entra ID (OIDC) Sign-In

Ligare uses `Microsoft.AspNetCore.Authentication.OpenIdConnect` with the Authorization Code flow to sign users in with Microsoft Entra ID (formerly Azure AD).

- Authority: `https://login.microsoftonline.com/<TenantId>/v2.0`
- Callback path: `/signin-oidc`
- Requested scopes: `openid`, `profile`, `email` (`SaveTokens = false`)
- The first account created on an empty database becomes the **System Admin** (`IsSystemAdmin = true`).

For Google OAuth, see [google-auth.md](google-auth.md). For hosting, databases, Docker, and IIS, see [DEPLOYMENT.md](DEPLOYMENT.md).

## 1. Register an app in Microsoft Entra admin center

1. Open [Microsoft Entra admin center](https://entra.microsoft.com/) (or Azure Portal → Microsoft Entra ID).
2. Go to **Identity → Applications → App registrations → New registration**:
   - **Name:** Enter a display name (for example, `Ligare`).
   - **Supported account types:**
     - **Accounts in this organizational directory only (Single tenant)** — recommended for one company or team. Use your tenant's GUID as `TenantId`.
     - **Accounts in any organizational directory (Multitenant)** — only if users from multiple Entra ID tenants should sign in. Set `TenantId` to `organizations` (or `common` if personal Microsoft accounts are also enabled).
   - **Redirect URI:** Select platform **Web** and enter the exact callback URL:
     - Local development (HTTP): `http://localhost:5000/signin-oidc`
     - Local development (HTTPS, if used): `https://localhost:5001/signin-oidc`
     - Production / subdomain: `https://<your-domain>/signin-oidc` (for example, `https://ligare.dalby.md/signin-oidc`)
3. After creating the registration, copy these values from **Overview**:
   - **Application (client) ID** → `Auth:EntraId:ClientId`
   - **Directory (tenant) ID** → `Auth:EntraId:TenantId`
4. Create a client secret under **Certificates & secrets → Client secrets → New client secret**:
   - Enter a description and choose an expiration period (plan to rotate the secret before it expires).
   - Copy the secret **Value** immediately — it is only shown once.
   - > **Important:** Copy the **Value**, **not** the **Secret ID**. Using the Secret ID fails with `AADSTS7000215`.
5. Check **API permissions** and **Token configuration**:
   - Ensure delegated OpenID permissions `openid`, `profile`, and `email` are present (added by default on new Web registrations).
   - Ligare reads the user's email from the `email` claim or falls back to `preferred_username`. At least one must be populated on the user's account, otherwise sign-in redirects to `/login.html?error=missing_claims`.

## 2. Configure Ligare

### Local development (`dotnet user-secrets`)

Keep client secrets out of Git by storing them in user secrets. `Ligare.Web.csproj` already defines a `UserSecretsId`, so you do not need to run `dotnet user-secrets init` again unless you want a new ID.

```powershell
dotnet user-secrets set "Auth:EntraId:Enabled" "true" --project Ligare.Web
dotnet user-secrets set "Auth:EntraId:TenantId" "YOUR_TENANT_ID" --project Ligare.Web
dotnet user-secrets set "Auth:EntraId:ClientId" "YOUR_CLIENT_ID" --project Ligare.Web
dotnet user-secrets set "Auth:EntraId:ClientSecret" "YOUR_CLIENT_SECRET_VALUE" --project Ligare.Web
```

> **Important:** `Ligare.Web` does not ship with a `Properties/launchSettings.json` file, so `dotnet run` defaults to the `Production` environment. ASP.NET Core only loads `dotnet user-secrets` in `Development`.

Start Ligare in `Development` so user secrets are loaded:

**PowerShell:**
```powershell
$env:ASPNETCORE_ENVIRONMENT = "Development"
dotnet run --project Ligare.Web
```

**Bash:**
```bash
ASPNETCORE_ENVIRONMENT=Development dotnet run --project Ligare.Web
```

### Production, Docker, or IIS (environment variables)

Set these environment variables on your host (double underscore `__` maps to `:` in .NET configuration):

```text
Auth__EntraId__Enabled=true
Auth__EntraId__TenantId=YOUR_TENANT_ID
Auth__EntraId__ClientId=YOUR_CLIENT_ID
Auth__EntraId__ClientSecret=YOUR_CLIENT_SECRET_VALUE
Auth__EntraId__AutoProvisionTenantUsers=true
```

Alternatively, configure the `Auth:EntraId` section in `appsettings.Production.json` outside source control.

### How `AutoProvisionTenantUsers` works

| Setting | Behavior for new users |
| :--- | :--- |
| `true` *(default)* | In `MultiUser` mode, valid Entra ID tenant users are provisioned automatically even if `Auth:RegistrationMode` is `InviteOnly` or `SingleUser`. If the user arrived with an invite link, the invite is still accepted so they join that shared workspace. |
| `false` | New Entra ID users follow `Auth:RegistrationMode` (`InviteOnly` requires an invite link, `SingleUser` blocks new users, `Open` allows registration). |

In `Personal` deployment mode (`Deployment:Mode = Personal`), auto-provisioning is always disabled after the first user is created.

### Reverse proxy and HTTPS

[Program.cs](../Ligare.Web/Program.cs) enables `UseForwardedHeaders()` for `X-Forwarded-For` and `X-Forwarded-Proto`. If TLS terminates at a reverse proxy (IIS, nginx, Caddy, Cloudflare), make sure the proxy forwards:

- `X-Forwarded-Proto: https`
- `Host: <your-domain>` (for example, `ligare.dalby.md`)

If the app receives `http://` instead of `https://`, ASP.NET Core sends `http://<your-domain>/signin-oidc` as the redirect URI and Entra ID rejects the login with `AADSTS50011`.

## 3. Runtime control in Settings → System admin and Demo Mode

Ligare registers the Entra ID OpenID Connect scheme at startup whenever `TenantId`, `ClientId`, and `ClientSecret` are all present — even if `Auth:EntraId:Enabled` is `false`.

- Once credentials are configured at startup, a System Admin can toggle **Microsoft Entra ID sign-in** On/Off at runtime in **Settings → System admin** without restarting the server (at least one sign-in method must remain enabled).
- When **Demo Mode** is active (`Demo:UserRetentionDays > 0`), Entra ID sign-in is disabled on the server while the button remains visible (disabled) on `/login.html` so visitors can see all supported options.

## 4. Verification

1. Open `https://<your-domain>/api/auth/config` (or `http://localhost:5000/api/auth/config`).
2. Confirm:
   - `entraIdEnabled`: `true`
   - `entraIdHasCredentials`: `true`
   - `entraIdMissingCredentials`: `false`
3. Open `/login.html` and click **Continue with Microsoft Entra ID**.
4. Confirm you return to `/` signed in with the expected account and workspace.

## 5. Troubleshooting

| Symptom / error | Cause and fix |
| :--- | :--- |
| `AADSTS50011` (redirect URI mismatch) | The callback URL sent by Ligare does not match a **Web** redirect URI on the Entra app registration. Verify scheme (`http` vs `https`), hostname, port, and `/signin-oidc` spelling. Behind a proxy, confirm `X-Forwarded-Proto: https` and `Host` are forwarded. |
| `AADSTS7000215` (invalid client secret) | Usually caused by pasting the **Secret ID** instead of the **Secret Value**, or using an expired secret. Create a new secret in **Certificates & secrets** and copy its **Value**. |
| Redirect to `/login.html?error=missing_claims` | The ID token did not include a user identifier (`nameidentifier` / `oid` / `sub`) or email (`email` / `preferred_username`). Ensure the account has a valid email or UPN and OpenID scopes (`openid`, `profile`, `email`) are enabled. |
| Redirect to `/login.html?error=invite_required` | `AutoProvisionTenantUsers` is `false` and `Auth:RegistrationMode` is `InviteOnly`, so a valid invite link is required. |
| Redirect to `/login.html?error=registration_closed` | `Deployment:Mode` is `Personal`, or `AutoProvisionTenantUsers` is `false` with `Auth:RegistrationMode = SingleUser`, and an account already exists. |
| Redirect to `/login.html?error=demo_google_only` | Demo Mode (`Demo:UserRetentionDays > 0`) is enabled, which restricts login to Google accounts only. |
| Redirect to `/login.html?error=provider_disabled` | Microsoft Entra ID was turned Off in **Settings → System admin** during the sign-in flow. Re-enable it there or set `Auth:EntraId:Enabled=true`. |
| `entraIdHasCredentials` is `false` after setting `dotnet user-secrets` | `Ligare.Web` started in `Production` instead of `Development`. Set `ASPNETCORE_ENVIRONMENT=Development` before running `dotnet run`, or pass `Auth__EntraId__*` as environment variables. |
