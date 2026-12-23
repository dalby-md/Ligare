---
type: SQLite Table
title: AspNetUserRoles
description: Associates users with Identity roles independently of workspace membership.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetUserRoles

## Purpose

Associates users with Identity roles independently of workspace membership.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `UserId` | `TEXT` | No | `-` | primary key position 1; foreign key to AspNetUsers.Id |
| `RoleId` | `TEXT` | No | `-` | primary key position 2; foreign key to AspNetRoles.Id |

## Relationships

- `RoleId` references [AspNetRoles](asp-net-roles.md).`Id`; delete `CASCADE`, update `NO ACTION`.
- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_AspNetUserRoles_RoleId` on `RoleId`: non-unique.
- `sqlite_autoindex_AspNetUserRoles_1` on `UserId`, `RoleId`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
