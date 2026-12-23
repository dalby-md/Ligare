# SQLite Tables

* [ApiTokens](api-tokens.md) - Stores hashed personal access tokens, workspace scopes, expiration and revocation.
* [AspNetRoleClaims](asp-net-role-claims.md) - Associates Identity claims with application roles.
* [AspNetRoles](asp-net-roles.md) - Defines application roles managed by ASP.NET Core Identity.
* [AspNetUserClaims](asp-net-user-claims.md) - Stores Identity claims for individual users.
* [AspNetUserLogins](asp-net-user-logins.md) - Links external provider identities to local accounts.
* [AspNetUserRoles](asp-net-user-roles.md) - Associates users with Identity roles independently of workspace membership.
* [AspNetUserTokens](asp-net-user-tokens.md) - Stores provider tokens managed by ASP.NET Core Identity.
* [AspNetUsers](asp-net-users.md) - Stores Identity accounts, sign-in state and the last login time.
* [BodyFormats](body-formats.md) - Defines selectable body formats referenced by tasks.
* [Images](images.md) - Stores issue and task image bytes with exactly one owning record.
* [Issues](issues.md) - Stores the legacy rich-text issue records.
* [TaskAttachments](task-attachments.md) - Stores task attachment metadata, with content or a storage key.
* [TaskChecklistItems](task-checklist-items.md) - Stores ordered checklist items owned by tasks.
* [TaskComments](task-comments.md) - Stores human-written comments owned by tasks.
* [TaskItems](task-items.md) - Stores the primary task records and lifecycle state.
* [TaskLists](task-lists.md) - Stores user-managed task lists and their manual display order.
* [TaskLogEntries](task-log-entries.md) - Stores automatic append-oriented task history entries.
* [TaskLogTypes](task-log-types.md) - Defines stable types for automatic task history entries.
* [TaskPriorities](task-priorities.md) - Defines selectable task priorities.
* [TaskRelationTypes](task-relation-types.md) - Defines forward and reverse labels for task relationships.
* [TaskRelations](task-relations.md) - Stores directed typed relationships between distinct tasks.
* [TaskSources](task-sources.md) - Defines selectable origins for tasks.
* [TaskStatuses](task-statuses.md) - Defines stable task lifecycle statuses.
* [TaskTags](task-tags.md) - Stores tags with case-insensitively unique values per workspace.
* [TaskTaskTags](task-task-tags.md) - Associates tasks and tags through a composite primary key.
* [TaskTypes](task-types.md) - Defines selectable task categories.
* [TaskWaitingFors](task-waiting-fors.md) - Stores task wait-target history with at most one active target per task.
* [UserPreferences](user-preferences.md) - Stores account settings, including the administrator preference for showing external sign-in guidance.
* [WorkspaceInvites](workspace-invites.md) - Tracks workspace invitation hashes, roles, expiry and acceptance.
* [WorkspaceMembers](workspace-members.md) - Associates users with workspaces and records their access roles.
* [Workspaces](workspaces.md) - Defines personal and shared workspaces that scope task data.
