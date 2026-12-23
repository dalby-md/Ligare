---
type: SQLite Table
title: AspNetRoles
description: Defines application roles managed by ASP.NET Core Identity.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetRoles

## Purpose

Defines application roles managed by ASP.NET Core Identity.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `TEXT` | No | `-` | primary key position 1 |
| `Name` | `TEXT` | Yes | `-` | value |
| `NormalizedName` | `TEXT` | Yes | `-` | value |
| `ConcurrencyStamp` | `TEXT` | Yes | `-` | value |

## Relationships

No foreign keys originate from this table.

## Indexes

- `RoleNameIndex` on `NormalizedName`: unique.
- `sqlite_autoindex_AspNetRoles_1` on `Id`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
