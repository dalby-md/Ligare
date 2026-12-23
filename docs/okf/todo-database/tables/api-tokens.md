---
type: SQLite Table
title: ApiTokens
description: Stores hashed personal access tokens, workspace scopes, expiration and revocation.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# ApiTokens

## Purpose

Stores hashed personal access tokens, workspace scopes, expiration and revocation.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `TEXT` | No | `-` | primary key position 1 |
| `UserId` | `TEXT` | No | `-` | foreign key to AspNetUsers.Id |
| `WorkspaceId` | `TEXT` | Yes | `-` | foreign key to Workspaces.Id |
| `Name` | `TEXT` | No | `-` | value |
| `TokenPrefix` | `TEXT` | No | `-` | value |
| `TokenHash` | `TEXT` | No | `-` | value |
| `Scopes` | `TEXT` | No | `-` | value |
| `CreatedUtc` | `TEXT` | No | `-` | value |
| `ExpiresUtc` | `TEXT` | Yes | `-` | value |
| `RevokedUtc` | `TEXT` | Yes | `-` | value |
| `LastUsedUtc` | `TEXT` | Yes | `-` | value |

## Relationships

- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.
- `WorkspaceId` references [Workspaces](workspaces.md).`Id`; delete `SET NULL`, update `NO ACTION`.

## Indexes

- `IX_ApiTokens_TokenHash` on `TokenHash`: unique.
- `IX_ApiTokens_UserId_RevokedUtc` on `UserId`, `RevokedUtc`: non-unique.
- `IX_ApiTokens_WorkspaceId` on `WorkspaceId`: non-unique.
- `sqlite_autoindex_ApiTokens_1` on `Id`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
