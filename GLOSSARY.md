# Glossary (Ligare)

- **Ligare** — Multi-user, browser-based ASP.NET Core 10 task workspace server forked from [OKF Todo](https://github.com/dalby-md/OKF-Todo) and powered by OKF.
- **OKF (Open Knowledge Format)** — Structured domain/schema documentation exposed via MCP resources (`okf://todo/index.md`) and `GET /api/okf/index.md`.
- **Workspace** — Tenant isolation boundary containing task lists, tasks, tags, comments, checklists, attachments, and members (`Owner`, `Editor`, `Viewer`).
- **Deployment Mode** — `Personal` (single owner, workspace UI hidden) or `MultiUser` (shared workspaces, invites, RBAC).
- **Registration Mode** — `SingleUser`, `InviteOnly`, or `Open`.
- **External sign-in** — Each provider has an `Enabled` flag. System Admins separately control setup guidance with `showExternalAuthInfo`.
- **Personal Access Token (PAT)** — Scoped `Bearer` token (`read` or `read,write`) bound to a user and workspace for `/mcp` and API clients.
