---
type: SQLite Table
title: WorkspaceInvites
description: Tracks workspace invitation hashes, roles, expiry and acceptance.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# WorkspaceInvites

## Purpose

Tracks workspace invitation hashes, roles, expiry and acceptance.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `TEXT` | No | `-` | primary key position 1 |
| `WorkspaceId` | `TEXT` | Yes | `-` | foreign key to Workspaces.Id |
| `Email` | `TEXT` | No | `-` | value |
| `Role` | `TEXT` | No | `-` | value |
| `TokenHash` | `TEXT` | No | `-` | value |
| `InvitedByUserId` | `TEXT` | No | `-` | value |
| `CreatedUtc` | `TEXT` | No | `-` | value |
| `ExpiresUtc` | `TEXT` | No | `-` | value |
| `AcceptedUtc` | `TEXT` | Yes | `-` | value |

## Relationships

- `WorkspaceId` references [Workspaces](workspaces.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_WorkspaceInvites_Email_AcceptedUtc` on `Email`, `AcceptedUtc`: non-unique.
- `IX_WorkspaceInvites_TokenHash` on `TokenHash`: unique.
- `IX_WorkspaceInvites_WorkspaceId` on `WorkspaceId`: non-unique.
- `sqlite_autoindex_WorkspaceInvites_1` on `Id`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
