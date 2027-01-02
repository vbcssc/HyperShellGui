[CmdletBinding()]
param([ValidateSet("Release")][string]$Configuration = "Release", [string]$Runtime = "win-x64")
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$version = "1.9.0"
$expectedQemuSha256 = "d248c5850385c93e74eeb6d33b86052733d03f4c73c89513757998de0ca00f9a"
$name = "HyperShellGui-$version-$Runtime"
$artifacts = Join-Path $root "artifacts"
$release = Join-Path $artifacts "release"
$publishRoot = Join-Path $artifacts "publish"
$workerStage = Join-Path $publishRoot "worker"
$appStage = Join-Path $publishRoot "app"
$bundle = Join-Path $publishRoot $name
foreach ($dir in @($publishRoot)) { if (Test-Path -LiteralPath $dir) { Remove-Item -LiteralPath $dir -Recurse -Force } }
New-Item -ItemType Directory -Path $release, $workerStage, $appStage, $bundle -Force | Out-Null
Push-Location $root
try {
    $common = @("-c", $Configuration, "-r", $Runtime, "--self-contained", "true", "--nologo", "-v:minimal", "-p:DebugType=None", "-p:DebugSymbols=false", "-p:PublishReadyToRun=false")
    & dotnet publish "src/HyperShell.Worker/HyperShell.Worker.csproj" @common -o $workerStage
    if ($LASTEXITCODE -ne 0) { throw "Worker publish failed with exit code $LASTEXITCODE" }
    & dotnet publish "src/HyperShell.App/HyperShell.App.csproj" @common -o $appStage
    if ($LASTEXITCODE -ne 0) { throw "App publish failed with exit code $LASTEXITCODE" }
    Copy-Item -Path (Join-Path $workerStage "*") -Destination $bundle -Recurse -Force
    Copy-Item -Path (Join-Path $appStage "*") -Destination $bundle -Recurse -Force
    Copy-Item -LiteralPath (Join-Path $root "README.md") -Destination (Join-Path $bundle "README.md") -Force
    Copy-Item -LiteralPath (Join-Path $root "LICENSE") -Destination (Join-Path $bundle "LICENSE") -Force
    Copy-Item -LiteralPath (Join-Path $root "THIRD-PARTY-NOTICES.md") -Destination (Join-Path $bundle "THIRD-PARTY-NOTICES.md") -Force
    Copy-Item -LiteralPath (Join-Path $root "guest") -Destination (Join-Path $bundle "guest") -Recurse -Force
    New-Item -ItemType Directory -Path (Join-Path $bundle "docs") -Force | Out-Null
    foreach ($doc in @("docs/development-plan.md", "docs/VALIDATION.md")) { $src = Join-Path $root $doc; if (Test-Path -LiteralPath $src) { Copy-Item -LiteralPath $src -Destination (Join-Path $bundle "docs") -Force } }
    if (Test-Path -LiteralPath (Join-Path $root "docs/images")) { Copy-Item -LiteralPath (Join-Path $root "docs/images") -Destination (Join-Path $bundle "docs/images") -Recurse -Force }
    $required = @("LICENSE", "HyperShellGui.exe", "HyperShell.Worker.exe", "HyperShell.Worker.dll", "HyperShell.Worker.runtimeconfig.json", "HyperShell.Contracts.dll", "HyperShell.Images.dll", "HyperShell.Host.ps1", "qemu/qemu-img.exe", "qemu/COPYING", "qemu/COPYING.LIB", "THIRD-PARTY-NOTICES.md", "coreclr.dll", "hostfxr.dll", "PresentationFramework.dll", "wpfgfx_cor3.dll", "System.Windows.Forms.dll", "System.Drawing.Common.dll")
    foreach ($file in $required) { if (-not (Test-Path -LiteralPath (Join-Path $bundle $file) -PathType Leaf)) { throw "Published bundle is missing $file" } }
    $enginePath = Join-Path $bundle "qemu\qemu-img.exe"
    $engineHash = (Get-FileHash -LiteralPath $enginePath -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($engineHash -ne $expectedQemuSha256) { throw ("Bundled qemu-img.exe SHA-256 mismatch: " + $engineHash) }
    if (@(Get-ChildItem -LiteralPath (Join-Path $bundle "qemu") -Filter *.dll -File).Count -ne 26) { throw "Bundled qemu runtime must contain exactly 26 non-system DLLs" }
    $hostPath = Join-Path $bundle "HyperShell.Host.ps1"
    $bytes = [IO.File]::ReadAllBytes($hostPath); if ($bytes.Length -lt 3 -or $bytes[0] -ne 0xEF -or $bytes[1] -ne 0xBB -or $bytes[2] -ne 0xBF) { throw "Host script must remain UTF-8 with BOM for Windows PowerShell 5.1" }
    $workerCfg = Get-Content -LiteralPath (Join-Path $bundle "HyperShell.Worker.runtimeconfig.json") -Raw -Encoding UTF8
    if ($workerCfg -notmatch "includedFrameworks") { throw "Worker is not a self-contained runtimeconfig" }
    $guiCfg = Get-Content -LiteralPath (Join-Path $bundle "HyperShellGui.runtimeconfig.json") -Raw -Encoding UTF8
    if ($guiCfg -notmatch "includedFrameworks") { throw "GUI is not a self-contained runtimeconfig" }
    Add-Type -AssemblyName System.Drawing
    $iconSource = Join-Path $root "src\HyperShell.App\Assets\HyperShellGui.ico"
    $expectedIcon = New-Object System.Drawing.Icon($iconSource, 32, 32)
    $embeddedIcon = [System.Drawing.Icon]::ExtractAssociatedIcon((Join-Path $bundle "HyperShellGui.exe"))
    if ($null -eq $embeddedIcon) { throw "GUI executable has no embedded application icon" }
    try {
        $expectedBitmap = $expectedIcon.ToBitmap()
        $embeddedBitmap = $embeddedIcon.ToBitmap()
        try {
            if ($expectedBitmap.Width -ne 32 -or $expectedBitmap.Height -ne 32 -or $embeddedBitmap.Width -ne 32 -or $embeddedBitmap.Height -ne 32) { throw "Unexpected application icon dimensions" }
            $differentPixels = 0
            for ($y = 0; $y -lt 32; $y++) { for ($x = 0; $x -lt 32; $x++) { if ($expectedBitmap.GetPixel($x, $y).ToArgb() -ne $embeddedBitmap.GetPixel($x, $y).ToArgb()) { $differentPixels++ } } }
            if ($differentPixels -ne 0) { throw "GUI executable icon does not match Assets\HyperShellGui.ico" }
        } finally { $expectedBitmap.Dispose(); $embeddedBitmap.Dispose() }
    } finally { $expectedIcon.Dispose(); $embeddedIcon.Dispose() }
    $zip = Join-Path $release ($name + ".zip")
    if (Test-Path -LiteralPath $zip) { Remove-Item -LiteralPath $zip -Force }
    Add-Type -AssemblyName System.IO.Compression
    Add-Type -AssemblyName System.IO.Compression.FileSystem
    $expectedFiles = @(Get-ChildItem -LiteralPath $bundle -Recurse -File -Force).Count
    $bundlePrefix = $bundle.TrimEnd('\') + '\'
    $archive = [IO.Compression.ZipFile]::Open($zip, [IO.Compression.ZipArchiveMode]::Create)
    try {
        [void]$archive.CreateEntry($name + "/")
        foreach ($file in @(Get-ChildItem -LiteralPath $bundle -Recurse -File -Force | Sort-Object FullName)) {
            $entryName = $name + "/" + $file.FullName.Substring($bundlePrefix.Length).Replace('\', '/')
            [void][IO.Compression.ZipFileExtensions]::CreateEntryFromFile($archive, $file.FullName, $entryName, [IO.Compression.CompressionLevel]::Optimal)
        }
    } finally { $archive.Dispose() }
    $archive = [IO.Compression.ZipFile]::OpenRead($zip)
    try {
        $rootPrefix = $name + "/"
        foreach ($entry in $archive.Entries) {
            $entryName = $entry.FullName.Replace('\', '/')
            if ($entryName -eq $rootPrefix) { continue }
            if (-not $entryName.StartsWith($rootPrefix, [StringComparison]::Ordinal)) { throw ("ZIP entry is outside the single top-level directory " + $name + ": " + $entry.FullName) }
        }
        $archivedFiles = @($archive.Entries | Where-Object { $_.Name.Length -gt 0 }).Count
        if ($archivedFiles -ne $expectedFiles) { throw ("ZIP file count mismatch: " + $archivedFiles + " archived, " + $expectedFiles + " in bundle") }
    } finally { $archive.Dispose() }
    $hash = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
    $shaPath = Join-Path $release ($name + ".sha256.txt")
    [IO.File]::WriteAllText($shaPath, ($hash + "  " + $name + ".zip" + "`n"), (New-Object Text.UTF8Encoding($false)))
    Write-Host ("Portable ZIP: " + $zip)
    Write-Host ("SHA-256: " + $hash)
    Write-Host ("Top-level folder in ZIP: " + $name + "/")
    Write-Host "Application icon: embedded (32x32 resource matches Assets/HyperShellGui.ico)"
    Write-Host ("Bundled qemu-img SHA-256: " + $engineHash)
    Write-Host ("Files in bundle: " + $expectedFiles)
} finally { Pop-Location }

