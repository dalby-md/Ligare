---
type: SQLite Table
title: TaskAttachments
description: Stores task attachment metadata, with content or a storage key.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# TaskAttachments

## Purpose

Stores task attachment metadata, with content or a storage key.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `INTEGER` | No | `-` | primary key position 1 |
| `TaskId` | `INTEGER` | No | `-` | foreign key to TaskItems.Id |
| `FileName` | `TEXT` | No | `-` | value |
| `ContentType` | `TEXT` | Yes | `-` | value |
| `FileSize` | `INTEGER` | No | `-` | value |
| `Sha256Hash` | `TEXT` | Yes | `-` | value |
| `ContentBlob` | `BLOB` | No | `-` | value |
| `StorageKey` | `TEXT` | Yes | `-` | value |
| `Description` | `TEXT` | Yes | `-` | value |
| `CreatedAt` | `TEXT` | No | `-` | value |

## Relationships

- `TaskId` references [TaskItems](task-items.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_TaskAttachments_TaskId` on `TaskId`: non-unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
