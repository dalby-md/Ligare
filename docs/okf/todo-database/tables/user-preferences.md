---
type: SQLite Table
title: UserPreferences
description: Stores account settings, including the administrator preference for showing external sign-in guidance.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T21:47:36Z"
---

# UserPreferences

## Purpose

Stores account settings, including the administrator preference for showing external sign-in guidance.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `UserId` | `TEXT` | No | `-` | primary key position 1; foreign key to AspNetUsers.Id |
| `PreferencesJson` | `TEXT` | No | `-` | value |
| `UpdatedUtc` | `TEXT` | No | `-` | value |

## Relationships

- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `sqlite_autoindex_UserPreferences_1` on `UserId`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
