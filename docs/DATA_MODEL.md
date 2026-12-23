# Ligare Data Model

Ligare uses **Entity Framework Core 10** (`AppDbContext : IdentityDbContext<AppUser, IdentityRole<Guid>, Guid>`) with separate migration projects for **SQLite** (`Ligare.Data.Sqlite`), **SQL Server** (`Ligare.Data.SqlServer`) and **PostgreSQL** (`Ligare.Data.Postgres`). [Generate migrations for all three providers](workstation-setup.md#adding-ef-core-migrations) whenever the schema changes.

## Multi-User & Workspace Entities (`Ligare.Core/Data/MultiUserEntities.cs`)

| Entity | Purpose |
| :--- | :--- |
| `AppUser` | ASP.NET Core Identity user (`Guid` key) with `DisplayName`, `IsSystemAdmin`, `CreatedUtc`, and `LastLoginUtc`. |
| `Workspace` | Tenant boundary (`Id`, `Name`, `Slug`, `IsPersonal`, `CreatedUtc`). Every task list, task, tag, comment, checklist item, and attachment belongs to a workspace. |
| `WorkspaceMember` | Join table (`WorkspaceId`, `UserId`, `Role`: `Owner` \| `Editor` \| `Viewer`, `JoinedUtc`). |
| `WorkspaceInvite` | Expiring invite tokens (`TokenHash`, `WorkspaceId`, `Email`, `Role`, `ExpiresUtc`, `AcceptedUtc`) for `InviteOnly` registration and workspace sharing. |
| `ApiToken` | Scoped Personal Access Tokens (`Name`, `TokenHash` SHA-256, `WorkspaceId`, `UserId`, `Scopes`, `ExpiresUtc`, `RevokedUtc`) for `/mcp` and API Bearer auth. |
| `UserPreference` | Account settings (`UserId`, `PreferencesJson`, `UpdatedUtc`). Ligare saves UI preferences separately in `data/preferences/<userId>.json`. |

## Legacy issues

The `Issues` table and `Images.IssueId` preserve the original desktop schema. The web application accepts uploads only for tasks in the active workspace and excludes legacy issue images from workspace queries.

## Workspace-Scoped Task Entities

`TaskList`, `TaskItem` and `TaskTag` implement `IWorkspaceScoped` and carry a `WorkspaceId`. Global query filters in `AppDbContext` also scope related records through their parent entities. Lookup values are shared across workspaces.

- `TaskList` — Named task lists inside a workspace.
- `TaskItem` — Core task record with title, HTML/Markdown body, status, priority, type, deadline, owner, responsible, star state, trash state, and concurrency stamp.
- `TaskChecklistItem` — Ordered sub-steps inside a task.
- `TaskComment` & `TaskLogEntry` — Timeline comments and automatic audit log.
- `TaskAttachment` — File attachments (stored in DB blobs or filesystem depending on `Attachments:Storage`).
- `TaskRelation` & `TaskRelationType` — Directed task-to-task links (blocks, depends on, duplicates, relates to, etc.).
- `TaskTag` & `TaskWaitingFor` — Tags and waiting-on metadata.
- Lookups (`TaskStatus`, `TaskPriority`, `TaskType`) — Seeded from `lookup-seed.json`.
