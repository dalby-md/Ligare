---
type: SQLite Table
title: WorkspaceMembers
description: Associates users with workspaces and records their access roles.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# WorkspaceMembers

## Purpose

Associates users with workspaces and records their access roles.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `WorkspaceId` | `TEXT` | No | `-` | primary key position 1; foreign key to Workspaces.Id |
| `UserId` | `TEXT` | No | `-` | primary key position 2; foreign key to AspNetUsers.Id |
| `Role` | `TEXT` | No | `-` | value |
| `JoinedUtc` | `TEXT` | No | `-` | value |

## Relationships

- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.
- `WorkspaceId` references [Workspaces](workspaces.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_WorkspaceMembers_UserId` on `UserId`: non-unique.
- `sqlite_autoindex_WorkspaceMembers_1` on `WorkspaceId`, `UserId`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
