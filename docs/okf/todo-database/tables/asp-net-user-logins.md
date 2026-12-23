---
type: SQLite Table
title: AspNetUserLogins
description: Links external provider identities to local accounts.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetUserLogins

## Purpose

Links external provider identities to local accounts.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `LoginProvider` | `TEXT` | No | `-` | primary key position 1 |
| `ProviderKey` | `TEXT` | No | `-` | primary key position 2 |
| `ProviderDisplayName` | `TEXT` | Yes | `-` | value |
| `UserId` | `TEXT` | No | `-` | foreign key to AspNetUsers.Id |

## Relationships

- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_AspNetUserLogins_UserId` on `UserId`: non-unique.
- `sqlite_autoindex_AspNetUserLogins_1` on `LoginProvider`, `ProviderKey`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
