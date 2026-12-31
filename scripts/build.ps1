[CmdletBinding()]
param([ValidateSet("Debug", "Release")][string]$Configuration = "Release", [switch]$NoRestore)
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    $cliArgs = @("build", "HyperShellGui.sln", "-c", $Configuration, "--nologo", "-v:minimal")
    if (-not $NoRestore) { $cliArgs += "--restore" }
    & dotnet @cliArgs
    if ($LASTEXITCODE -ne 0) { throw "dotnet build failed with exit code $LASTEXITCODE" }
    Write-Host "Build succeeded ($Configuration)."
} finally { Pop-Location }

