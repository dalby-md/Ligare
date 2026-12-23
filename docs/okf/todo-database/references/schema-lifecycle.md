---
type: Database Schema Lifecycle
title: Database Schema Lifecycle
description: Explains SQLite migrations, lookup seeding and workspace list recovery.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Web/Program.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# Database Schema Lifecycle

The initial SQLite migration is `20261223132042_InitialWebMultiUser`. Ligare keeps provider migrations in separate projects. SQLite uses `Ligare.Data.Sqlite`.

When `Database:AutoMigrateOnStartup` is enabled, the server applies pending migrations through `Database.MigrateAsync()`, seeds lookups and ensures a default list for workspaces with no lists. With automatic migration disabled, operators must apply pending migrations separately.

CI migrates a fresh SQLite database and checks all application tables, columns, indexes, constraints and foreign keys against this bundle.
