# Runs the test suite, rebuilds the QA dashboard and opens it in the browser.
# Usage: .\run_all.ps1 -BaseUrl https://svcdemoaz.puremonitor.supercom.com/AQApplication/Gal
param(
    [string]$BaseUrl = $env:BASE_URL,
    [string]$EnvName = "Gal instance"
)
if (-not $BaseUrl) { Write-Error "Pass -BaseUrl or set the BASE_URL environment variable"; exit 1 }

# Run from the script's folder, so pytest.ini, docs\ and reports\ are found from any location
Set-Location $PSScriptRoot

pytest --base-url $BaseUrl
$testExitCode = $LASTEXITCODE          # remember pytest's result before running anything else

python generate_dashboard.py --env "$EnvName ($BaseUrl)"
Start-Process "reports\dashboard.html" # opens the dashboard in the browser
exit $testExitCode
