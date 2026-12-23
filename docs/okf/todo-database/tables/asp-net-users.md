---
type: SQLite Table
title: AspNetUsers
description: Stores Identity accounts, sign-in state and the last selected workspace.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetUsers

## Purpose

Stores Identity accounts, sign-in state and the last selected workspace.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `TEXT` | No | `-` | primary key position 1 |
| `DisplayName` | `TEXT` | No | `-` | value |
| `IsSystemAdmin` | `INTEGER` | No | `-` | value |
| `CreatedUtc` | `TEXT` | No | `-` | value |
| `LastLoginUtc` | `TEXT` | Yes | `-` | value |
| `UserName` | `TEXT` | Yes | `-` | value |
| `NormalizedUserName` | `TEXT` | Yes | `-` | value |
| `Email` | `TEXT` | Yes | `-` | value |
| `NormalizedEmail` | `TEXT` | Yes | `-` | value |
| `EmailConfirmed` | `INTEGER` | No | `-` | value |
| `PasswordHash` | `TEXT` | Yes | `-` | value |
| `SecurityStamp` | `TEXT` | Yes | `-` | value |
| `ConcurrencyStamp` | `TEXT` | Yes | `-` | value |
| `PhoneNumber` | `TEXT` | Yes | `-` | value |
| `PhoneNumberConfirmed` | `INTEGER` | No | `-` | value |
| `TwoFactorEnabled` | `INTEGER` | No | `-` | value |
| `LockoutEnd` | `TEXT` | Yes | `-` | value |
| `LockoutEnabled` | `INTEGER` | No | `-` | value |
| `AccessFailedCount` | `INTEGER` | No | `-` | value |

## Relationships

No foreign keys originate from this table.

## Indexes

- `EmailIndex` on `NormalizedEmail`: non-unique.
- `UserNameIndex` on `NormalizedUserName`: unique.
- `sqlite_autoindex_AspNetUsers_1` on `Id`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
