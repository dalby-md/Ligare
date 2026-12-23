---
type: SQLite Table
title: AspNetUserClaims
description: Stores Identity claims for individual users.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetUserClaims

## Purpose

Stores Identity claims for individual users.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `INTEGER` | No | `-` | primary key position 1 |
| `UserId` | `TEXT` | No | `-` | foreign key to AspNetUsers.Id |
| `ClaimType` | `TEXT` | Yes | `-` | value |
| `ClaimValue` | `TEXT` | Yes | `-` | value |

## Relationships

- `UserId` references [AspNetUsers](asp-net-users.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_AspNetUserClaims_UserId` on `UserId`: non-unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
