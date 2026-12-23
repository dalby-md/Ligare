# Ligare Data Model

Ligare uses **Entity Framework Core 10** (`AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`) with dual-provider support for **SQLite** (`Ligare.Data.Sqlite`) and **SQL Server (MSSQL)** (`Ligare.Data.SqlServer`).

## Multi-User & Workspace Entities (`Ligare.Core/Data/MultiUserEntities.cs`)

| Entity | Purpose |
| :--- | :--- |
| `AppUser` | ASP.NET Core Identity user (`Guid` key) with `DisplayName`, `IsSystemAdmin`, `CreatedUtc`, and `LastWorkspaceId`. |
| `Workspace` | Tenant boundary (`Id`, `Name`, `Slug`, `IsPersonal`, `CreatedUtc`). Every task list, task, tag, comment, checklist item, and attachment belongs to a workspace. |
| `WorkspaceMember` | Join table (`WorkspaceId`, `UserId`, `Role`: `Owner` \| `Editor` \| `Viewer`, `JoinedUtc`). |
| `WorkspaceInvite` | Expiring invite tokens (`Token`, `WorkspaceId`, `Email`, `Role`, `ExpiresUtc`, `AcceptedUtc`) for `InviteOnly` registration and workspace sharing. |
| `ApiToken` | Scoped Personal Access Tokens (`Name`, `TokenHash` SHA-256, `WorkspaceId`, `UserId`, `Scopes`, `ExpiresUtc`, `RevokedUtc`) for `/mcp` and API Bearer auth. |
| `UserPreference` | Per-user UI preferences (`UserId`, `Key`, `Value`). |

## Workspace-Scoped Task Entities

All task entities implement `IWorkspaceScoped` (`WorkspaceId`) and are isolated automatically by EF Core global query filters in `AppDbContext`:

- `TaskList` — Named task lists inside a workspace.
- `TaskItem` — Core task record with title, HTML/Markdown body, status, priority, type, deadline, owner, responsible, star state, trash state, and concurrency stamp.
- `TaskChecklistItem` — Ordered sub-steps inside a task.
- `TaskComment` & `TaskLogEntry` — Timeline comments and automatic audit log.
- `TaskAttachment` — File attachments (stored in DB blobs or filesystem depending on `Attachments:Storage`).
- `TaskRelation` & `TaskRelationType` — Directed task-to-task links (blocks, depends on, duplicates, relates to, etc.).
- `TaskTag` & `TaskWaitingFor` — Tags and waiting-on metadata.
- Lookups (`TaskStatus`, `TaskPriority`, `TaskType`) — Seeded from `lookup-seed.json`.
