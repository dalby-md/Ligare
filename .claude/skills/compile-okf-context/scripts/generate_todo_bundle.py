#!/usr/bin/env python3
"""Generate the structural Ligare OKF bundle from extracted SQLite schema JSON."""

from __future__ import annotations

import argparse
import json
import re
from datetime import datetime, timezone
from pathlib import Path


OKF_VERSION = "0.3"
GENERATOR = "process:compile-okf-context"
SOURCE_URL = "https://github.com/dalby-md/Ligare/blob/main/"
ROOT_FRONTMATTER = (
    "---\n"
    f'okf_version: "{OKF_VERSION}"\n'
    "title: Ligare database\n"
    "description: Tables, relationships, integrity rules, schema lifecycle, and the supported command path of the Ligare SQLite database. Use it before reading or changing task data.\n"
    "license: MIT\n"
    "---\n\n"
)

DESCRIPTIONS = {
    "ApiTokens": "Stores hashed personal access tokens, workspace scopes, expiration and revocation.",
    "AspNetRoleClaims": "Associates Identity claims with application roles.",
    "AspNetRoles": "Defines application roles managed by ASP.NET Core Identity.",
    "AspNetUserClaims": "Stores Identity claims for individual users.",
    "AspNetUserLogins": "Links external provider identities to local accounts.",
    "AspNetUserRoles": "Associates users with Identity roles independently of workspace membership.",
    "AspNetUserTokens": "Stores provider tokens managed by ASP.NET Core Identity.",
    "AspNetUsers": "Stores Identity accounts, sign-in state and the last login time.",
    "BodyFormats": "Defines selectable body formats referenced by tasks.",
    "Images": "Stores issue and task image bytes with exactly one owning record.",
    "Issues": "Stores the legacy rich-text issue records.",
    "TaskAttachments": "Stores task attachment metadata, with content or a storage key.",
    "TaskChecklistItems": "Stores ordered checklist items owned by tasks.",
    "TaskComments": "Stores human-written comments owned by tasks.",
    "TaskItems": "Stores the primary task records and lifecycle state.",
    "TaskLists": "Stores user-managed task lists and their manual display order.",
    "TaskLogEntries": "Stores automatic append-oriented task history entries.",
    "TaskLogTypes": "Defines stable types for automatic task history entries.",
    "TaskPriorities": "Defines selectable task priorities.",
    "TaskRelationTypes": "Defines forward and reverse labels for task relationships.",
    "TaskRelations": "Stores directed typed relationships between distinct tasks.",
    "TaskSources": "Defines selectable origins for tasks.",
    "TaskStatuses": "Defines stable task lifecycle statuses.",
    "TaskTags": "Stores tags with case-insensitively unique values per workspace.",
    "TaskTaskTags": "Associates tasks and tags through a composite primary key.",
    "TaskTypes": "Defines selectable task categories.",
    "TaskWaitingFors": "Stores task wait-target history with at most one active target per task.",
    "UserPreferences": "Stores account settings, including the administrator preference for showing external sign-in guidance.",
    "WorkspaceInvites": "Tracks workspace invitation hashes, roles, expiry and acceptance.",
    "WorkspaceMembers": "Associates users with workspaces and records their access roles.",
    "Workspaces": "Defines personal and shared workspaces that scope task data.",
}

APPLICATION_SEMANTICS = {
    "Issues": [
        "Unused legacy v1 prototype table retained for `CK_Images_OneOwner` compatibility. Application workflows and AI harnesses must read and write [TaskItems](task-items.md) instead.",
    ],
    "TaskLists": [
        "Every task belongs to exactly one concrete task list; the UI's `All lists` scope is synthetic and is not stored here.",
        "Names are trimmed and case-insensitively unique within each workspace, and at least one list must exist.",
        "The list currently named `Default list` is an ordinary list after creation and may be renamed, reordered, or deleted when another list remains.",
        "Zero-list recovery inserts `Default list` with sort order 10 and current UTC creation and update timestamps.",
        "Deleting a list never deletes tasks: affected tasks, including trashed tasks, are moved to a required destination in the same transaction.",
    ],
    "TaskItems": [
        "`TaskListId` is required and identifies the task's concrete owning list.",
        "Missing list assignment resolves in this order: explicit list, contextual task list, the list named `Default list`, first manually ordered list, then creation of `Default list` when no lists exist.",
        "`Owner` is optional free text identifying the person or team accountable for the task.",
        "`Responsible` is optional free text identifying the person currently expected to perform or coordinate the work.",
        "`IsSampleData` is an internal ownership marker set by the built-in sample-data seeder; it is authoritative for selective sample removal, while the editable `sample-data` tag is not.",
        "Removing sample data deletes only tasks where `IsSampleData = 1`, their owned rows, and relationships involving those tasks; personal tasks remain.",
        "The overview text search includes both values even when their independently controlled task-detail fields are hidden.",
    ],
}


def slug(value: str) -> str:
    return re.sub(r"(?<!^)(?=[A-Z])", "-", value).lower()


def frontmatter(kind: str, title: str, description: str, resource: str, generated_at: str) -> str:
    """Write OKF v0.3 concept frontmatter; `resource` is a repository path, published as a GitHub URL."""
    return (
        "---\n"
        f"type: {kind}\n"
        f"title: {title}\n"
        f"description: {description}\n"
        f"resource: {SOURCE_URL}{resource}\n"
        "tags:\n"
        "  - sqlite\n"
        "  - todo\n"
        "generated:\n"
        f'  by: "{GENERATOR}"\n'
        f'  at: "{generated_at}"\n'
        "---\n\n"
    )


def root_frontmatter(path: Path) -> str:
    """Keep existing bundle-root frontmatter, as OKF v0.3 section 8.1 requires."""
    if path.is_file():
        text = path.read_text(encoding="utf-8")
        match = re.match(r"\A---\n.*?\n---\n", text, re.DOTALL)
        if match:
            return match.group(0) + "\n"
    return ROOT_FRONTMATTER


def index(group: str, entries: list[tuple[str, str, str]]) -> str:
    lines = [f"# {group}", ""]
    lines.extend(f"* [{title}]({target}) - {description}" for title, target, description in entries)
    return "\n".join(lines) + "\n"


def write(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8", newline="\n")


def table_document(table: dict[str, object], table_names: set[str], timestamp: str) -> str:
    name = str(table["name"])
    description = DESCRIPTIONS.get(name, f"Stores records for the {name} application concept.")
    content = [frontmatter("SQLite Table", name, description, "Ligare.Core/Data/AppDbContext.cs", timestamp).removesuffix("\n")]
    content.extend([f"# {name}", "", "## Purpose", "", description, "", "## Schema", ""])
    content.append("| Column | SQLite type | Null | Default | Role |")
    content.append("| --- | --- | --- | --- | --- |")
    foreign_columns = {str(item["from"]): str(item["table"]) for item in table["foreign_keys"]}
    for column in table["columns"]:
        column_name = str(column["name"])
        roles = []
        if int(column["pk"]):
            roles.append(f"primary key position {column['pk']}")
        if column_name in foreign_columns:
            roles.append(f"foreign key to {foreign_columns[column_name]}.Id")
        role = "; ".join(roles) if roles else "value"
        default = str(column["dflt_value"]) if column["dflt_value"] is not None else "-"
        nullable = "No" if int(column["notnull"]) or int(column["pk"]) else "Yes"
        content.append(f"| `{column_name}` | `{column['type'] or 'ANY'}` | {nullable} | `{default}` | {role} |")

    content.extend(["", "## Relationships", ""])
    if table["foreign_keys"]:
        for relationship in sorted(table["foreign_keys"], key=lambda item: str(item["from"])):
            target = str(relationship["table"])
            target_text = f"[{target}]({slug(target)}.md)" if target in table_names else target
            content.append(
                f"- `{relationship['from']}` references {target_text}.`{relationship['to']}`; "
                f"delete `{relationship['on_delete']}`, update `{relationship['on_update']}`."
            )
    else:
        content.append("No foreign keys originate from this table.")

    content.extend(["", "## Indexes", ""])
    if table["indexes"]:
        for item in sorted(table["indexes"], key=lambda value: str(value["name"])):
            columns = ", ".join(f"`{column['name']}`" for column in item["columns"])
            properties = ["unique" if int(item["unique"]) else "non-unique"]
            if int(item["partial"]):
                properties.append("partial")
            content.append(f"- `{item['name']}` on {columns}: {', '.join(properties)}.")
    else:
        content.append("No secondary indexes are defined.")

    create_sql = str(table["sql"] or "")
    checks = re.findall(r'CONSTRAINT\s+"([^"]+)"\s+CHECK\s+\((.*?)\)(?:,|\r?\n)', create_sql, re.DOTALL)
    content.extend(["", "## Integrity Rules", ""])
    content.append("See [Database Integrity Rules](../references/integrity-rules.md) for cross-table policy.")
    for check_name, expression in checks:
        normalized = " ".join(expression.split())
        content.append(f"- Check `{check_name}` enforces `{normalized}`.")

    content.extend(
        [
            "",
            "## Application Semantics",
            "",
            "Structural facts are generated from the inspected SQLite database. Application behavior is governed by the product data model and services.",
        ]
    )
    content.extend(f"- {semantic}" for semantic in APPLICATION_SEMANTICS.get(name, []))
    content.extend(
        [
            "",
            "## Sources",
            "",
            f"- [Data model]({SOURCE_URL}docs/DATA_MODEL.md)",
            "- `Ligare.Core/Data/AppDbContext.cs`",
            "",
        ]
    )
    return "\n".join(content)


def main() -> int:
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--schema", required=True, type=Path)
    parser.add_argument("--out", required=True, type=Path)
    parser.add_argument("--generated-at", "--timestamp", dest="timestamp", default=datetime.now(timezone.utc).replace(microsecond=0).isoformat().replace("+00:00", "Z"))
    args = parser.parse_args()
    schema = json.loads(args.schema.read_text(encoding="utf-8"))
    tables = sorted(
        (
            table
            for table in schema["tables"]
            if not str(table["name"]).startswith("__EFMigrations")
            and not str(table["name"]).startswith("sqlite_")
        ),
        key=lambda item: str(item["name"]),
    )
    table_names = {str(table["name"]) for table in tables}

    root = args.out
    table_entries = [
        (str(table["name"]), f"{slug(str(table['name']))}.md", DESCRIPTIONS.get(str(table["name"]), f"Stores records for the {table['name']} application concept."))
        for table in tables
    ]
    write(root / "index.md", root_frontmatter(root / "index.md") + index("Ligare database", [
        ("Ligare SQLite Database", "databases/okf-todo.md", "Describes how the Ligare server stores workspaces in SQLite."),
        ("Tables", "tables/index.md", "Indexes the physical application tables."),
        ("Database References", "references/index.md", "Indexes relationships, integrity rules, and schema lifecycle guidance."),
    ]))
    write(root / "tables" / "index.md", index("SQLite Tables", table_entries))
    for table in tables:
        write(root / "tables" / f"{slug(str(table['name']))}.md", table_document(table, table_names, args.timestamp))

    database_description = "Describes how the Ligare server stores workspaces in SQLite."
    write(root / "databases" / "index.md", index("SQLite Databases", [
        ("Ligare SQLite Database", "okf-todo.md", database_description),
    ]))
    write(root / "databases" / "okf-todo.md", frontmatter("SQLite Database", "Ligare SQLite Database", database_description, "Ligare.Data.Sqlite/SqliteDatabaseExtensions.cs", args.timestamp) + f"""# Ligare SQLite Database

## Purpose

Ligare stores personal and shared workspaces in the same server database. The SQLite provider uses `Database:ConnectionString` (default `Data Source=data/ligare.db`). Users access tasks through their [workspace memberships](../tables/workspace-members.md).

## Contents

The database currently contains {len(tables)} physical application tables. Browse them through the [table index](../tables/index.md).

## Integrity

Every writable file connection configures `ForeignKeys = true`, `PRAGMA journal_mode = WAL;`, and `PRAGMA busy_timeout = 5000;` through `SqliteConnectionSetupInterceptor`. See [Database Integrity Rules](../references/integrity-rules.md) and [Database Relationships](../references/relationships.md).

## Lifecycle

See [Database Schema Lifecycle](../references/schema-lifecycle.md).
""")

    reference_entries = [
        ("Task Application Command Interface", "application-command-interface.md", "Defines the supported command path for agents that consume the OKF bundle and need to read or mutate tasks."),
        ("Database Integrity Rules", "integrity-rules.md", "Summarizes database-enforced and service-level integrity rules."),
        ("Database Relationships", "relationships.md", "Summarizes the foreign-key graph and delete behavior."),
        ("Database Schema Lifecycle", "schema-lifecycle.md", "Explains SQLite migrations, lookup seeding and workspace list recovery."),
    ]
    write(root / "references" / "index.md", index("Database References", reference_entries))
    relationships = []
    for table in tables:
        for relation in table["foreign_keys"]:
            relationships.append(
                f"- [{table['name']}](../tables/{slug(str(table['name']))}.md).`{relation['from']}` -> "
                f"[{relation['table']}](../tables/{slug(str(relation['table']))}.md).`{relation['to']}`; delete `{relation['on_delete']}`."
            )
    write(root / "references" / "relationships.md", frontmatter("Database Relationships", "Database Relationships", reference_entries[2][2], "Ligare.Core/Data/AppDbContext.cs", args.timestamp) + "# Database Relationships\n\n" + "\n".join(sorted(relationships)) + "\n")
    write(root / "references" / "integrity-rules.md", frontmatter("Database Integrity Rules", "Database Integrity Rules", reference_entries[1][2], "docs/DATA_MODEL.md", args.timestamp) + """# Database Integrity Rules

- Every application connection enables SQLite foreign-key enforcement, and writable file connections enable WAL journaling and a 5-second busy timeout.
- Required relationships use non-null foreign keys.
- Task-owned rows cascade when the owning task is deleted.
- Lookup and retained-history references use restricted deletion where configured.
- Lookup `Code` values are unique per lookup table, and `AppDbContext` normalizes lookup saves so at most one row per lookup table has `IsSelected = 1`.
- Every task has one required `TaskListId`; deleting a referenced list is restricted until application services move its tasks.
- `TaskLists.Name` is unique per workspace with SQLite `NOCASE` collation.
- Tag `Value` is unique per workspace with SQLite `NOCASE` collation.
- `TaskTaskTags` uses `(TaskId, TaskTagId)` as its composite key.
- `TaskWaitingFors` has a filtered unique index allowing at most one unresolved row per task.
- `Images` requires exactly one owner: an issue or a task.
- `TaskRelations` prohibits a task from relating to itself.

Lifecycle transitions and append-oriented history behavior are service-level rules; they are not fully expressible as SQLite constraints.
""")
    write(root / "references" / "schema-lifecycle.md", frontmatter("Database Schema Lifecycle", "Database Schema Lifecycle", reference_entries[3][2], "Ligare.Web/Program.cs", args.timestamp) + """# Database Schema Lifecycle

The initial SQLite migration is `20261223132042_InitialWebMultiUser`. Ligare keeps provider migrations in separate projects. SQLite uses `Ligare.Data.Sqlite`.

By default, the server applies pending migrations through `Database.MigrateAsync()`. If you disable `Database:AutoMigrateOnStartup`, apply the migrations before starting Ligare. In both cases the server seeds empty lookup tables and creates a default list in each workspace that has no lists.

CI migrates a fresh SQLite database and checks all application tables, columns, indexes, constraints and foreign keys against this bundle.
""")
    print(f"Generated {len(tables)} table concepts in {root.resolve()}.")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
