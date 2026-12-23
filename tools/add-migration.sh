#!/usr/bin/env bash
set -euo pipefail

if [ $# -lt 1 ]; then
  echo "Usage: $0 <MigrationName>"
  exit 1
fi

MIGRATION_NAME="$1"
ROOT_DIR="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"

dotnet tool restore
dotnet tool run dotnet-ef migrations add "$MIGRATION_NAME" \
  --project "$ROOT_DIR/OkfTodo.Data.Sqlite/OkfTodo.Data.Sqlite.csproj" \
  --startup-project "$ROOT_DIR/OkfTodo.Data.Sqlite/OkfTodo.Data.Sqlite.csproj" \
  --output-dir Migrations

dotnet tool run dotnet-ef migrations add "$MIGRATION_NAME" \
  --project "$ROOT_DIR/OkfTodo.Data.SqlServer/OkfTodo.Data.SqlServer.csproj" \
  --startup-project "$ROOT_DIR/OkfTodo.Data.SqlServer/OkfTodo.Data.SqlServer.csproj" \
  --output-dir Migrations

echo "Generated SQLite and SQL Server migrations for '$MIGRATION_NAME'."
