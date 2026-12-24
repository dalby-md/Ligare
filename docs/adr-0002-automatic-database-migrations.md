# ADR 0002: Automatic Database Migrations

## Status

Accepted

## Context

Ligare defaults to SQLite and also supports SQL Server and PostgreSQL. Each provider has its own migration history. Schema changes must preserve user data across upgrades.

## Decision

Use EF Core migrations as the database schema history. The first migration for SQLite, SQL Server and PostgreSQL is `InitialWebMultiUser`.

By default, the server calls `Database.MigrateAsync()` for the selected provider before seeding lookups and serving requests. Operators who disable `Database:AutoMigrateOnStartup` must apply migrations before starting the server. In both modes, startup seeds empty lookup tables and creates a default list for any workspace without lists. EF Core creates a missing database and applies only migrations not recorded in `__EFMigrationsHistory`.

For every physical schema change, [generate and review migrations](workstation-setup.md#adding-ef-core-migrations) for SQLite, SQL Server and PostgreSQL together. Do not call `EnsureCreated()` in application startup and do not delete the database automatically.

Disposable tests may continue to use `EnsureCreated()` when they are testing the current EF model rather than migration behavior. Migration-specific integration tests must create a database through `Migrate()`.

## Consequences

- New installations are created from the migration history.
- With automatic migration enabled, existing supported databases are upgraded at startup while retaining data.
- Application startup fails rather than continuing against an incompatible schema when a migration fails.
- Database downgrades are not automatic.
- The web application supports databases created from the selected provider’s `InitialWebMultiUser` migration onward.
