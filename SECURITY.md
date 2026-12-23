# Security Policy

## Reporting a Vulnerability

If you discover a security vulnerability in **Ligare**, [report it privately on GitHub](https://github.com/dalby-md/Ligare/security/advisories/new). Keep the details out of public issues and discussions.

## Security Architecture Highlights

- **Authentication:** ASP.NET Core Identity (PBKDF2 password hashing, HttpOnly SameSite cookies), optional Google OAuth and Microsoft Entra ID OIDC, and SHA-256 hashed scoped Personal Access Tokens (`Bearer`) for `/mcp` and API access.
- **Multi-tenant isolation:** EF Core global query filters enforce `WorkspaceId` scoping across task lists, tasks, comments, checklists, attachments, and tags, combined with role-based access (`Owner`, `Editor`, `Viewer`).
- **Web hardening:** CSRF antiforgery tokens on cookie-authenticated mutations, HTML sanitization for rich-text task bodies, security response headers, and rate limiting on auth endpoints.
- **Secrets management:** Never store OAuth secrets or SQL Server credentials in `appsettings.json`; use `dotnet user-secrets`, environment variables, or a secret manager in production.
