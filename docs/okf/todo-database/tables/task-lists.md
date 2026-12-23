---
type: SQLite Table
title: TaskLists
description: Stores user-managed task lists and their manual display order.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# TaskLists

## Purpose

Stores user-managed task lists and their manual display order.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `INTEGER` | No | `-` | primary key position 1 |
| `WorkspaceId` | `TEXT` | No | `-` | foreign key to Workspaces.Id |
| `Name` | `TEXT` | No | `-` | value |
| `SortOrder` | `INTEGER` | No | `-` | value |
| `CreatedAt` | `TEXT` | No | `-` | value |
| `UpdatedAt` | `TEXT` | No | `-` | value |

## Relationships

- `WorkspaceId` references [Workspaces](workspaces.md).`Id`; delete `RESTRICT`, update `NO ACTION`.

## Indexes

- `IX_TaskLists_WorkspaceId_Name` on `WorkspaceId`, `Name`: unique.
- `IX_TaskLists_WorkspaceId_SortOrder` on `WorkspaceId`, `SortOrder`: non-unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.
- Every task belongs to exactly one concrete task list; the UI's `All lists` scope is synthetic and is not stored here.
- Names are trimmed and case-insensitively unique within each workspace, and at least one list must exist.
- The list currently named `Default list` is an ordinary list after creation and may be renamed, reordered, or deleted when another list remains.
- Zero-list recovery inserts `Default list` with sort order 10 and current UTC creation and update timestamps.
- Deleting a list never deletes tasks: affected tasks, including trashed tasks, are moved to a required destination in the same transaction.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
