[CmdletBinding()]
param([switch] $Headless)

$ErrorActionPreference = 'Stop'
Push-Location -LiteralPath (Split-Path -Parent $PSScriptRoot)
try {
    dotnet test Ligare.slnx -c Release
    if ($LASTEXITCODE -ne 0) { throw 'The .NET tests failed.' }

    npm --prefix tests/playwright test
    if ($LASTEXITCODE -ne 0) { throw 'The browser tests failed.' }

    if (-not $Headless) {
        npm --prefix tests/playwright run test:ui
        if ($LASTEXITCODE -ne 0) { throw 'Playwright UI failed.' }
    }
}
finally {
    Pop-Location
}
