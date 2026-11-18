# Every automated check of ForgeSuite, in one go, with one summary at the end:
#   backend tests → frontend checks and tests → the Docker stack (built and started) → the end-to-end suite.
#
#   powershell -ExecutionPolicy Bypass -File S:\Project\ForgeSuite\e2e\run-all.ps1            (from any folder)
#   … -SkipStack     to use a stack that's already running
#   … -Down          to stop the stack (and delete its data) at the end
#
# Needs: .NET 10 SDK, Node 24, Docker Desktop running, deploy\docker\.env and the exported certificate
# (backend\README.md › The whole stack in Docker), and Microsoft Edge (the tests use the installed Edge).
param([switch]$SkipStack, [switch]$Down)

$ErrorActionPreference = 'Continue'
$root = Split-Path -Parent $PSScriptRoot
$compose = Join-Path $root 'deploy\docker\compose.yml'
$results = [System.Collections.Generic.List[object]]::new()

function Step([string]$name, [string]$folder, [scriptblock]$run) {
    Write-Host "`n=== $name ($folder)" -ForegroundColor Cyan
    $started = Get-Date
    Push-Location $folder
    try { & $run; $ok = ($LASTEXITCODE -eq 0) } catch { Write-Host $_; $ok = $false } finally { Pop-Location }
    $results.Add([pscustomobject]@{ Step = $name; Result = $(if ($ok) { 'PASS' } else { 'FAIL' }); Seconds = [int]((Get-Date) - $started).TotalSeconds })
}

Step 'Backend: build and test' (Join-Path $root 'backend') { dotnet test ForgeSuite.sln }
Step 'Frontend: install' (Join-Path $root 'frontend') { npm ci --no-audit --no-fund }
Step 'Frontend: format, lint, types, contract' (Join-Path $root 'frontend') {
    npm run format:check; if ($LASTEXITCODE -ne 0) { return }
    npm run lint; if ($LASTEXITCODE -ne 0) { return }
    npm run typecheck; if ($LASTEXITCODE -ne 0) { return }
    npm run check:api
}
Step 'Frontend: tests' (Join-Path $root 'frontend') { npm test }

if (-not $SkipStack) {
    Step 'Stack: build and start' $root { docker compose -f $compose up -d --build }
}
Step 'End-to-end: install' $PSScriptRoot { $env:PLAYWRIGHT_SKIP_BROWSER_DOWNLOAD = '1'; npm ci --no-audit --no-fund }
Step 'End-to-end: tests (Edge)' $PSScriptRoot { npx playwright test }

if ($Down) {
    Step 'Stack: stop and delete data' $root { docker compose -f $compose down -v }
}

Write-Host "`n=== Summary" -ForegroundColor Cyan
$results | Format-Table -AutoSize | Out-String | Write-Host
if ($results.Result -contains 'FAIL') {
    Write-Host "Something failed. End-to-end details: npx playwright show-report (in $PSScriptRoot)" -ForegroundColor Red
    exit 1
}
Write-Host 'Everything passed.' -ForegroundColor Green
