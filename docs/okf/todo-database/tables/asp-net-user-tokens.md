---
type: SQLite Table
title: AspNetUserTokens
description: Stores provider tokens managed by ASP.NET Core Identity.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetUserTokens

## Purpose

Stores provider tokens managed by ASP.NET Core Identity.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `UserId` | `TEXT` | No | `-` | primary key position 1; foreign key to AspNetUsers.Id |
| `LoginProvider` | `TEXT` | No | `-` | primary key position 2 |
| `Name` | `TEXT` | No | `-` | primary key position 3 |
| `Value` | `TEXT` | Yes | `-` | value |

## Relationships

- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `sqlite_autoindex_AspNetUserTokens_1` on `UserId`, `LoginProvider`, `Name`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
