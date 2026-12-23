---
type: Database Relationships
title: Database Relationships
description: Summarizes the foreign-key graph and delete behavior.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# Database Relationships

- [ApiTokens](../tables/api-tokens.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [ApiTokens](../tables/api-tokens.md).`WorkspaceId` -> [Workspaces](../tables/workspaces.md).`Id`; delete `SET NULL`.
- [AspNetRoleClaims](../tables/asp-net-role-claims.md).`RoleId` -> [AspNetRoles](../tables/asp-net-roles.md).`Id`; delete `CASCADE`.
- [AspNetUserClaims](../tables/asp-net-user-claims.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [AspNetUserLogins](../tables/asp-net-user-logins.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [AspNetUserRoles](../tables/asp-net-user-roles.md).`RoleId` -> [AspNetRoles](../tables/asp-net-roles.md).`Id`; delete `CASCADE`.
- [AspNetUserRoles](../tables/asp-net-user-roles.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [AspNetUserTokens](../tables/asp-net-user-tokens.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [Images](../tables/images.md).`IssueId` -> [Issues](../tables/issues.md).`Id`; delete `CASCADE`.
- [Images](../tables/images.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskAttachments](../tables/task-attachments.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskChecklistItems](../tables/task-checklist-items.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskComments](../tables/task-comments.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskItems](../tables/task-items.md).`BodyFormatId` -> [BodyFormats](../tables/body-formats.md).`Id`; delete `RESTRICT`.
- [TaskItems](../tables/task-items.md).`TaskListId` -> [TaskLists](../tables/task-lists.md).`Id`; delete `RESTRICT`.
- [TaskItems](../tables/task-items.md).`TaskPriorityId` -> [TaskPriorities](../tables/task-priorities.md).`Id`; delete `RESTRICT`.
- [TaskItems](../tables/task-items.md).`TaskSourceId` -> [TaskSources](../tables/task-sources.md).`Id`; delete `RESTRICT`.
- [TaskItems](../tables/task-items.md).`TaskStatusId` -> [TaskStatuses](../tables/task-statuses.md).`Id`; delete `RESTRICT`.
- [TaskItems](../tables/task-items.md).`TaskTypeId` -> [TaskTypes](../tables/task-types.md).`Id`; delete `RESTRICT`.
- [TaskItems](../tables/task-items.md).`WorkspaceId` -> [Workspaces](../tables/workspaces.md).`Id`; delete `RESTRICT`.
- [TaskLists](../tables/task-lists.md).`WorkspaceId` -> [Workspaces](../tables/workspaces.md).`Id`; delete `RESTRICT`.
- [TaskLogEntries](../tables/task-log-entries.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskLogEntries](../tables/task-log-entries.md).`TaskLogTypeId` -> [TaskLogTypes](../tables/task-log-types.md).`Id`; delete `RESTRICT`.
- [TaskRelations](../tables/task-relations.md).`SourceTaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskRelations](../tables/task-relations.md).`TargetTaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `RESTRICT`.
- [TaskRelations](../tables/task-relations.md).`TaskRelationTypeId` -> [TaskRelationTypes](../tables/task-relation-types.md).`Id`; delete `RESTRICT`.
- [TaskTags](../tables/task-tags.md).`WorkspaceId` -> [Workspaces](../tables/workspaces.md).`Id`; delete `RESTRICT`.
- [TaskTaskTags](../tables/task-task-tags.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [TaskTaskTags](../tables/task-task-tags.md).`TaskTagId` -> [TaskTags](../tables/task-tags.md).`Id`; delete `CASCADE`.
- [TaskWaitingFors](../tables/task-waiting-fors.md).`TaskId` -> [TaskItems](../tables/task-items.md).`Id`; delete `CASCADE`.
- [UserPreferences](../tables/user-preferences.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [WorkspaceInvites](../tables/workspace-invites.md).`WorkspaceId` -> [Workspaces](../tables/workspaces.md).`Id`; delete `CASCADE`.
- [WorkspaceMembers](../tables/workspace-members.md).`UserId` -> [AspNetUsers](../tables/asp-net-users.md).`Id`; delete `CASCADE`.
- [WorkspaceMembers](../tables/workspace-members.md).`WorkspaceId` -> [Workspaces](../tables/workspaces.md).`Id`; delete `CASCADE`.
