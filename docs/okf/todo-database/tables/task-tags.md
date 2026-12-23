---
type: SQLite Table
title: TaskTags
description: Stores tags with case-insensitively unique values per workspace.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# TaskTags

## Purpose

Stores tags with case-insensitively unique values per workspace.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `INTEGER` | No | `-` | primary key position 1 |
| `WorkspaceId` | `TEXT` | No | `-` | foreign key to Workspaces.Id |
| `Value` | `TEXT` | No | `-` | value |

## Relationships

- `WorkspaceId` references [Workspaces](workspaces.md).`Id`; delete `RESTRICT`, update `NO ACTION`.

## Indexes

- `IX_TaskTags_WorkspaceId_Value` on `WorkspaceId`, `Value`: unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
