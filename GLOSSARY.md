# Glossary (Ligare)

- **Ligare** — Multi-user, browser-based ASP.NET Core 10 task workspace server forked from `Ligare` and powered by OKF.
- **OKF (Operational Knowledge Framework)** — Structured domain/schema documentation exposed via MCP resources (`okf://todo/index.md`) and `GET /api/okf/index.md`.
- **Workspace** — Tenant isolation boundary containing task lists, tasks, tags, comments, checklists, attachments, and members (`Owner`, `Editor`, `Viewer`).
- **Deployment Mode** — `Personal` (single owner, workspace UI hidden) or `MultiUser` (shared workspaces, invites, RBAC).
- **Registration Mode** — `SingleUser`, `InviteOnly`, or `Open`.
- **Auth Provider Mode** — `Enabled`, `Disabled`, or `ShowInfo` (default) controlling external OAuth/OIDC sign-in buttons and setup guidance on `/login.html`.
- **Personal Access Token (PAT)** — Scoped `Bearer` token (`read` or `read,write`) bound to a user and workspace for `/mcp` and API clients.
