---
type: SQLite Table
title: Workspaces
description: Defines personal and shared workspaces that scope task data.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# Workspaces

## Purpose

Defines personal and shared workspaces that scope task data.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `TEXT` | No | `-` | primary key position 1 |
| `Name` | `TEXT` | No | `-` | value |
| `Slug` | `TEXT` | No | `-` | value |
| `IsPersonal` | `INTEGER` | No | `-` | value |
| `CreatedUtc` | `TEXT` | No | `-` | value |

## Relationships

No foreign keys originate from this table.

## Indexes

- `IX_Workspaces_Slug` on `Slug`: unique.
- `sqlite_autoindex_Workspaces_1` on `Id`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
