---
type: SQLite Table
title: AspNetRoleClaims
description: Associates Identity claims with application roles.
resource: https://github.com/dalby-md/Ligare/blob/main/Ligare.Core/Data/AppDbContext.cs
tags:
  - sqlite
  - todo
generated:
  by: "process:compile-okf-context"
  at: "2026-12-23T18:36:20Z"
---

# AspNetRoleClaims

## Purpose

Associates Identity claims with application roles.

## Schema

| Column | SQLite type | Null | Default | Role |
| --- | --- | --- | --- | --- |
| `Id` | `INTEGER` | No | `-` | primary key position 1 |
| `RoleId` | `TEXT` | No | `-` | foreign key to AspNetRoles.Id |
| `ClaimType` | `TEXT` | Yes | `-` | value |
| `ClaimValue` | `TEXT` | Yes | `-` | value |

## Relationships

- `RoleId` references [AspNetRoles](asp-net-roles.md).`Id`; delete `CASCADE`, update `NO ACTION`.

## Indexes

- `IX_AspNetRoleClaims_RoleId` on `RoleId`: non-unique.

## Integrity Rules

See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.

## Application Semantics

Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.

## Sources

- [Data model](https://github.com/dalby-md/Ligare/blob/main/docs/DATA_MODEL.md)
- `Ligare.Core/Data/AppDbContext.cs`
