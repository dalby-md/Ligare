# Google OAuth Sign-In

Ligare uses `Microsoft.AspNetCore.Authentication.Google` to sign users in with Google accounts. The callback path is `/signin-google`.

- The first account created on an empty database becomes the **System Admin** (`IsSystemAdmin = true`).
- Outside demo mode, new Google accounts follow **Settings → System admin → Registration and invitations → Google and Microsoft Entra ID**. Demo mode accepts any Google account without an invitation. Existing accounts keep their sign-in access. Outside demo mode, Personal and SingleUser deployments remain closed after setup.
- Google OAuth is the only way to create an account without an invitation in Demo Mode (`Demo:UserRetentionDays > 0`).

For Microsoft Entra ID, see [entra-auth.md](entra-auth.md). For hosting, databases, Docker, and IIS, see [DEPLOYMENT.md](DEPLOYMENT.md).

## 1. Configure Google Cloud Console (Google Auth Platform)

1. Open [Google Cloud Console](https://console.cloud.google.com/) and create or select a project.
2. Open **Google Auth Platform → Branding / Audience** (OAuth consent screen):
   - **User Type:** Choose **External** so any Google account can sign in. Choose **Internal** only if access should be restricted to your Google Workspace organization.
   - Enter the app name (for example, `Ligare`), a support email, and a developer contact email.
   - **Authorized domain:** Add the root domain (for example, `dalby.md`). Google automatically covers subdomains such as `ligare.dalby.md`.
   - **Scopes:** Keep the default non-sensitive scopes (`openid`, `email`, `profile`). Non-sensitive scopes do not require a Google verification review.
   - **Publishing status:**
     - While in **Testing**, only addresses explicitly added under **Test users** can sign in.
     - Click **Publish App** when you want any Google account to sign in. For non-sensitive scopes, publishing takes effect immediately.
3. Open **Clients → Create client → Web application**:
   - Name the client (for example, `Ligare Web`).
   - Add the exact **Authorized redirect URI(s)** (scheme, host, and port must match what users open in the browser):
     - Local development (HTTP): `http://localhost:5000/signin-google`
     - Local development (HTTPS, if used): `https://localhost:5001/signin-google`
     - Production / subdomain: `https://<your-domain>/signin-google` (for example, `https://ligare.dalby.md/signin-google`)
   - *(Optional)* Add `https://<your-domain>` under **Authorized JavaScript origins** (not required for ASP.NET Core's server-side redirect flow).
4. Copy the **Client ID** and **Client Secret**.

## 2. Configure Ligare

### Local development (`dotnet user-secrets`)

Keep client secrets out of Git by storing them in user secrets. `Ligare.Web.csproj` already defines a `UserSecretsId`, so you do not need to run `dotnet user-secrets init` again unless you want a new ID.

```powershell
dotnet user-secrets set "Auth:Google:Enabled" "true" --project Ligare.Web
dotnet user-secrets set "Auth:Google:ClientId" "YOUR_GOOGLE_CLIENT_ID" --project Ligare.Web
dotnet user-secrets set "Auth:Google:ClientSecret" "YOUR_GOOGLE_CLIENT_SECRET" --project Ligare.Web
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
Auth__Google__Enabled=true
Auth__Google__ClientId=YOUR_GOOGLE_CLIENT_ID
Auth__Google__ClientSecret=YOUR_GOOGLE_CLIENT_SECRET
```

Optional related settings:

- `Auth__RegistrationMode=Open` — sets the initial registration policy for both local and external accounts. Saved provider settings take precedence.
- `Demo__UserRetentionDays=30` — enables Demo Mode (Google sign-in and invitation-only local registration, blocking `UNDERSTOOD` acknowledgement modal, upper expiry warning bar, and automatic deletion of non-admin users and the workspaces they own after `N` days).

Alternatively, configure the `Auth:Google` section in `appsettings.Production.json` outside source control.

### Reverse proxy and HTTPS

[Program.cs](../Ligare.Web/Program.cs) enables `UseForwardedHeaders()` for `X-Forwarded-For` and `X-Forwarded-Proto`. If TLS terminates at a reverse proxy (IIS, nginx, Caddy, Cloudflare), make sure the proxy forwards:

- `X-Forwarded-Proto: https`
- `Host: <your-domain>` (for example, `ligare.dalby.md`)

If the app receives `http://` instead of `https://`, ASP.NET Core sends `http://<your-domain>/signin-google` as the redirect URI and Google rejects the login with `redirect_uri_mismatch`.

## 3. Runtime control in Settings → System admin

Ligare registers the Google authentication scheme at startup whenever both `Auth:Google:ClientId` and `Auth:Google:ClientSecret` are present — even if `Auth:Google:Enabled` is `false`.

Once credentials are configured at startup, a System Admin can use **Settings → System admin** to:

- Toggle **Google sign-in** On/Off at runtime without restarting the server. Ligare prevents disabling all sign-in methods at once (Local, Google, and Entra ID cannot all be Off simultaneously).
- Toggle **Show setup info on sign-in page** to show or hide the collapsible setup guides on `/login.html` for unconfigured providers.

## 4. Verification

1. Open `https://<your-domain>/api/auth/config` (or `http://localhost:5000/api/auth/config`).
2. Confirm:
   - `googleEnabled`: `true`
   - `googleHasCredentials`: `true`
   - `googleMissingCredentials`: `false`
3. Open `/login.html` and click **Continue with Google**.
4. Confirm you return to `/` signed in (or, in Demo Mode as a non-admin user, that the `UNDERSTOOD` acknowledgement modal appears first).

## 5. Troubleshooting

| Symptom / error | Cause and fix |
| :--- | :--- |
| `redirect_uri_mismatch` | The callback URL sent by Ligare does not match the Authorized redirect URI in Google Cloud Console. Check scheme (`http` vs `https`), hostname, port, and `/signin-google` spelling. Behind a proxy, verify `X-Forwarded-Proto: https` and `Host` are forwarded. |
| `Access blocked: app has not completed Google verification` or `403 access_denied` | The consent screen is still in **Testing** mode and the user is not listed under **Test users**. Add the user for testing or click **Publish App** (default scopes are non-sensitive). |
| Redirect to `/login.html?error=missing_claims` | Google did not return both a user ID and an email claim. Ensure `openid`, `email`, and `profile` scopes are allowed on the consent screen. |
| Redirect to `/login.html?error=invite_required` | The external registration policy requires an invitation or the link is invalid for this address. Create a matching invite or review the registration policy in **Settings → System admin**. |
| Redirect to `/login.html?error=registration_closed` | `Deployment:Mode` is `Personal` or `Auth:RegistrationMode` is `SingleUser`, and an account already exists on the server. |
| Redirect to `/login.html?error=provider_disabled` | Google sign-in was turned Off in **Settings → System admin** while the OAuth flow was in progress. Re-enable it in **Settings → System admin** or set `Auth:Google:Enabled=true`. |
| `googleHasCredentials` is `false` after setting `dotnet user-secrets` | `Ligare.Web` started in `Production` instead of `Development`. Set `ASPNETCORE_ENVIRONMENT=Development` before running `dotnet run`, or pass `Auth__Google__*` as environment variables. |
