# Progressive Web App (PWA) Specification

Ship Ligare as an **online-first, browser-installable PWA** (standalone app shell). Skip offline task storage and local sync. This fits [ADR 0004 (minimal hosting)](adr-0004-minimal-hosting.md): everything stays static files over HTTPS with no extra server services, background workers, or external stores.

## Current state

- `Ligare.Web/wwwroot/manifest.webmanifest` exists with `"display": "standalone"` and is linked from `Ligare.Web/wwwroot/index.html` and `Ligare.Web/wwwroot/login.html`.
- `Ligare.Web/wwwroot/css/app.css` already includes responsive breakpoints.

Gaps:

- `manifest.webmanifest` references only one `1024x1024` image (`/icons/icon-512.png`) with `"purpose": "any maskable"`.
- Proper `192x192` and `512x512` icons and separate `any` and `maskable` entries are missing.
- `index.html` and `login.html` lack `<meta name="theme-color">` and `<link rel="apple-touch-icon">`.
- There is no offline fallback page.

## In scope (recommended)

### Manifest and icons

Files: `Ligare.Web/wwwroot/manifest.webmanifest` and `Ligare.Web/wwwroot/icons/`

- Provide valid PNG icons:
  - `192x192` (`"purpose": "any"`)
  - `512x512` (`"purpose": "any"`)
  - `512x512` maskable (`"purpose": "maskable"`, with safe-zone padding so Android/Windows masks do not crop the mark)
  - `180x180` `apple-touch-icon.png` for iOS Home Screen installs
- Set `"id": "/"`, `"start_url": "/"`, `"scope": "/"`, `"display": "standalone"`, `"background_color": "#0f172a"`, and `"theme_color": "#2563eb"`.

### HTML metadata

Files: `Ligare.Web/wwwroot/index.html` and `Ligare.Web/wwwroot/login.html`

- Keep `<link rel="manifest" href="/manifest.webmanifest">`.
- Add `<meta name="theme-color" content="#2563eb">`.
- Add `<link rel="apple-touch-icon" href="/icons/apple-touch-icon.png">`.

### Optional minimal service worker and offline fallback

Files: `Ligare.Web/wwwroot/sw.js` and `Ligare.Web/wwwroot/offline.html`

Chrome no longer requires a service worker `fetch` handler for installability (since Chrome 108 on Android and Chrome 112 on desktop). `sw.js` is optional and exists only to show a clean "Server unreachable / Retry" page instead of the browser's default offline error screen.

If enabled:

- Precache only `/offline.html` (and any minimal inline or static asset it depends on).
- Intercept navigation requests only, using a **network-first** strategy that falls back to `/offline.html` when the network fails.
- **Strict caching boundaries:**
  - Never intercept or cache `/api/*`, `/mcp`, `/signin-google`, `/signin-oidc`, or uploaded attachments.
  - Never cache-first `/js/*` or `/css/*`. `Ligare.Web/Program.cs` (`RevalidateUiFile`) serves un-hashed static URLs with `Cache-Control: no-cache` and ETag revalidation so deployments pick up UI updates cleanly.

### Headers and authentication

File: `Ligare.Web/Program.cs`

- Keep `sw.js` served with `Cache-Control: no-cache` (already handled by `RevalidateUiFile`).
- Keep the Content-Security-Policy compatible with same-origin service workers (`default-src 'self'` covers `worker-src` when `worker-src` is not overridden).
- Confirm that Google and Microsoft Entra ID OAuth redirects return to the installed standalone window on Android and iOS without losing the session cookie.

## Out of scope (not recommended)

- **Offline task storage, editing, and sync.** Ligare is server-authoritative: multiple users and `/mcp` clients can edit the same workspace concurrently, EF Core enforces `WorkspaceId` and role boundaries on the server, and the browser refreshes via 10-second `WorkspaceRevisions` polling (`Ligare.Web/wwwroot/js/transport.js`). Adding IndexedDB state, a mutation queue, and conflict resolution for rich HTML/Markdown bodies, checklists, attachments, and server-owned timelines conflicts with that model.
- **Caching API responses or attachments locally.** Storing `/api/bridge` payloads or uploaded files in Cache Storage or IndexedDB risks leaking workspace data across users, after sign-out, or after a membership or role revocation on shared devices.
- **Cache-first app shell assets.** Without a content-hashing build pipeline, cache-first service worker rules risk serving stale `app.js`, CSS, or editor bundles against a newer backend after deployment.
- **Web Push notifications.** Requires VAPID keys, subscription storage, and background delivery, which goes against [ADR 0004](adr-0004-minimal-hosting.md) unless added later as an optional feature.

## Distribution: browser install vs. Google Play (TWA)

- **Self-hosted instances (default):** Recommend **browser-installed PWA** directly from Chrome or Edge on Android and desktop, and **Add to Home Screen** on iOS. It works automatically on every operator's HTTPS domain with no app store review or packaging overhead.
- **Google Play Store via Trusted Web Activity (TWA):** Only practical for a **single centrally hosted Ligare domain**. A TWA hides the browser toolbar by verifying `https://<domain>/.well-known/assetlinks.json` against the fixed origin(s) compiled into the Android package. One Play Store package cannot verify arbitrary self-hosted domains; those fall back to a Chrome Custom Tab with an address bar.
- If a centrally hosted instance later targets Google Play, offline task sync is still not required. To clear Google Play's Minimum Functionality review without showing a default browser error page, include:
  - `offline.html` via the minimal service worker above,
  - an Android-side first-launch offline fallback screen in the TWA launcher (before the service worker has registered),
  - proper Android back-button handling across views and dialogs, and
  - valid Digital Asset Links at `/.well-known/assetlinks.json`.

## Verification checklist

- Chrome DevTools → Application → Manifest reports no icon or installability errors.
- Install and launch in standalone mode work on desktop (Chrome/Edge), Android (Chrome), and iOS (Safari).
- Local sign-in, Google/Entra ID sign-in (when configured), workspace switching, and sign-out work in standalone mode.
- If `sw.js` is enabled:
  - Cache Storage contains only `offline.html` (and its minimal assets) — no `/api/*`, `/mcp`, or attachments.
  - Navigating while offline renders `offline.html` cleanly and recovers on retry when connectivity returns.
  - `sw.js` is served with `Cache-Control: no-cache`.
