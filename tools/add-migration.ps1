<#
.SYNOPSIS
    Generates matching EF Core migrations for SQLite, SQL Server and PostgreSQL.
.EXAMPLE
    .\tools\add-migration.ps1 -Name AddTaskPriority
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, Position = 0)]
    [ValidatePattern('^[^\s-]')]
    [string] $Name
)

$ErrorActionPreference = 'Stop'
$projects = 'Ligare.Data.Sqlite', 'Ligare.Data.SqlServer', 'Ligare.Data.Postgres'

Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    dotnet tool restore
    if ($LASTEXITCODE -ne 0) {
        throw 'Failed to restore the local .NET tools.'
    }

    # EF reads project metadata before its implicit build on a fresh checkout.
    foreach ($project in $projects) {
        dotnet restore $project
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to restore $project."
        }
    }

    foreach ($project in $projects) {
        dotnet tool run dotnet-ef migrations add $Name --project $project --startup-project $project --output-dir Migrations
        if ($LASTEXITCODE -ne 0) {
            throw "Failed to generate '$Name' for $project. Check previously generated migrations before retrying."
        }
    }

    Write-Host "Generated '$Name' for SQLite, SQL Server and PostgreSQL."
}
finally {
    Pop-Location
}
