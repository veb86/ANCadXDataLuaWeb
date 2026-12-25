$ErrorActionPreference = 'Stop'
Push-Location "$PSScriptRoot/.."
try {
    python dependencies.py
    if ($LASTEXITCODE) { throw 'Dependency checkout failed' }
    npm ci --ignore-scripts
    if ($LASTEXITCODE) { throw 'npm ci failed' }
    npm run build
    if ($LASTEXITCODE) { throw 'Vite build failed' }
    foreach ($sdk in '23.1.0','24.0.0') {
        dotnet build src -c Release -m:1 -p:UseInstalledAcad=false "-p:AutoCADApiVersion=$sdk"
        if ($LASTEXITCODE) { throw "AutoCAD $sdk build failed" }
    }
    dotnet run --project examples/Workbench -c Release -- --test
    if ($LASTEXITCODE) { throw 'Workbench failed' }
} finally { Pop-Location }
