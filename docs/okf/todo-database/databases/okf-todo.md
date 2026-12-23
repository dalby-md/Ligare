---
type: SQLite Database
title: Ligare SQLite Database
description: Describes how the Ligare server stores workspaces in SQLite.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Data.Sqlite/SqliteDatabaseExtensions.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T21:47:36Z"
---

# Ligare SQLite Database

## Purpose

Ligare stores personal and shared workspaces in the same server database. The SQLite provider uses `Database:ConnectionString` (default `Data Source=data/ligare.db`). Users access tasks through their [workspace memberships](../tables/workspace-members.md).

## Contents

The database currently contains 31 physical application tables. Browse them through the [table index](../tables/index.md).

## Integrity

Every writable file connection configures `ForeignKeys = true`, `PRAGMA journal_mode = WAL;`, and `PRAGMA busy_timeout = 5000;` through `SqliteConnectionSetupInterceptor`. See [Database Integrity Rules](../references/integrity-rules.md) and [Database Relationships](../references/relationships.md).

## Lifecycle

See [Database Schema Lifecycle](../references/schema-lifecycle.md).
