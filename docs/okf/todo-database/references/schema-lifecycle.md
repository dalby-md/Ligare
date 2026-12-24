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
  at: "2026-12-24T06:58:19Z"
---

# Database Schema Lifecycle

The initial SQLite migration is `20261223132042_InitialWebMultiUser`. Ligare keeps provider migrations in separate projects. SQLite uses `Ligare.Data.Sqlite`.

By default, the server applies pending migrations through `Database.MigrateAsync()`. If you disable `Database:AutoMigrateOnStartup`, apply the migrations before starting Ligare. In both cases the server seeds empty lookup tables and creates a default list in each workspace that has no lists.

CI migrates a fresh SQLite database and checks all application tables, columns, indexes, constraints and foreign keys against this bundle.
