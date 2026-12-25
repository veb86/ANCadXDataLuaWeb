param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot/.."
try {
    if (!$NoBuild) { & "$PSScriptRoot/build.ps1" }
    python package.py --reuse-widgets --external-http
    if ($LASTEXITCODE) { throw 'External bundle failed' }
    dotnet run --file examples/verify-package.cs -- --external-http
    if ($LASTEXITCODE) { throw 'External verification failed' }
    python package.py --reuse-widgets
    if ($LASTEXITCODE) { throw 'Manual bundle failed' }
    dotnet run --file examples/verify-package.cs
    if ($LASTEXITCODE) { throw 'Manual verification failed' }
} finally { Pop-Location }
