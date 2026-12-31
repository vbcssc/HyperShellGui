[CmdletBinding()]
param([ValidateSet("Debug", "Release")][string]$Configuration = "Release", [switch]$NoBuild)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $cliArgs = @("test", "tests/HyperShell.UnitTests/HyperShell.UnitTests.csproj", "-c", $Configuration, "--nologo", "-v:minimal")
    if ($NoBuild) { $cliArgs += "--no-build" }
    & dotnet @cliArgs
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed with exit code $LASTEXITCODE" }
    & (Join-Path $PSScriptRoot "audit-host.ps1")
    if ($LASTEXITCODE -ne 0) { throw "Host static audit or mocked execution failed with exit code $LASTEXITCODE" }
    & (Join-Path $PSScriptRoot "test-host-rules.ps1")
    if ($LASTEXITCODE -ne 0) { throw "Host mock-based write-rule tests failed with exit code $LASTEXITCODE" }
    Write-Host "Unit tests, static Hyper-V cmdlet/property audit, mocked metrics execution, and mocked write-rule tests passed. Real Hyper-V writes remain opt-in: run scripts/run-real-host-tests.ps1 -ConfirmRealHost from an elevated prompt on a disposable test host."
} finally { Pop-Location }

