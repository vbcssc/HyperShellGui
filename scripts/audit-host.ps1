[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$hostPath = Join-Path $root "src\HyperShell.PowerShellHost\HyperShell.Host.ps1"
$bytes = [IO.File]::ReadAllBytes($hostPath)
if ($bytes.Length -lt 3 -or $bytes[0] -ne 0xEF -or $bytes[1] -ne 0xBB -or $bytes[2] -ne 0xBF) { throw "Host script must be UTF-8 with BOM" }
$tokens = $null; $parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($hostPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -gt 0) { throw ("Host parse failed: " + (($parseErrors | ForEach-Object { $_.Message }) -join "; ")) }
Write-Output "PASS PowerShell 5.1-compatible AST parse and UTF-8 BOM"
$hostText = [IO.File]::ReadAllText($hostPath)
if ($hostText -match "Rename-VM\s+-Name\b" -or $hostText -match "Remove-VMSavedState\s+-VMName\b") { throw "VM-targeting mutations must not resolve existing machines by name" }
Write-Output "PASS VM-targeting mutations avoid name/wildcard lookup"
Import-Module Hyper-V -ErrorAction Stop
$hyperV = @{}; foreach ($command in Get-Command -Module Hyper-V) { $hyperV[$command.Name] = $command }
$commands = @($ast.FindAll({ param($node) $node -is [System.Management.Automation.Language.CommandAst] }, $true))
$checkedCommands = 0; $checkedParameters = 0; $issues = @(); $used = @{}
foreach ($node in $commands) {
    $name = $node.GetCommandName(); if ([string]::IsNullOrWhiteSpace($name) -or -not $hyperV.ContainsKey($name)) { continue }
    $checkedCommands++; $meta = $hyperV[$name]; $used[$name] = $true
    foreach ($element in @($node.CommandElements | Select-Object -Skip 1)) {
        if ($element -isnot [System.Management.Automation.Language.CommandParameterAst]) { continue }
        $pname = $element.ParameterName; if ([string]::IsNullOrWhiteSpace($pname)) { continue }; $checkedParameters++
        $found = $false
        foreach ($p in $meta.Parameters.Values) { if ($p.Name -ieq $pname -or @($p.Aliases | Where-Object { $_ -ieq $pname }).Count -gt 0) { $found = $true; break } }
        if (-not $found) { $issues += ("line " + $element.Extent.StartLineNumber + ": " + $name + " has no parameter -" + $pname) }
    }
}
foreach ($required in @("Start-VM","Stop-VM","Restart-VM","Set-VMMemory","New-VHD","Optimize-VHD","Convert-VHD","Add-VMHardDiskDrive","Remove-VMHardDiskDrive","Mount-VHD","Dismount-VHD","Set-VMDvdDrive","Set-VMFirmware","Restore-VMSnapshot","Export-VM","Import-VM","Remove-VM","Set-VMHost")) { if (-not $used.ContainsKey($required)) { $issues += ("Expected cmdlet was not audited: " + $required) } }
if ($issues.Count -gt 0) { $issues | ForEach-Object { Write-Output ("FAIL " + $_) }; exit 1 }
Write-Output ("PASS " + $checkedCommands + " Hyper-V cmdlet call sites; " + $checkedParameters + " named parameters resolve to real parameters or aliases")
$adapter = [Microsoft.HyperV.PowerShell.VMNetworkAdapterBase]; if ($null -eq $adapter.GetProperty("IsManagementOs") -or $null -ne $adapter.GetProperty("ManagementOs")) { throw "Adapter ownership property contract changed" }
$integration = [Microsoft.HyperV.PowerShell.VMIntegrationComponent]; foreach ($prop in @("Enabled","PrimaryOperationalStatus","PrimaryStatusDescription")) { if ($null -eq $integration.GetProperty($prop)) { throw ("Missing integration property " + $prop) } }
$boot = [Microsoft.HyperV.PowerShell.VMComponentObject].Assembly.GetType("Microsoft.HyperV.PowerShell.VMBootSource"); if ($null -ne $boot.GetProperty("Name") -or $null -eq $boot.GetProperty("Description")) { throw "UEFI boot source property contract changed" }
Write-Output "PASS reflected Hyper-V object properties used by heartbeat, switch ownership, and firmware boot labels"

# Exercise the real helper and metrics functions from the host AST with in-memory mocks only.
foreach ($fnName in @("State-String","Test-HeartbeatService","Get-HeartbeatService","Get-IntegrationStatusText","Add-OwnerKey","Find-MetricVm","Get-BootLabel","Invoke-Metrics")) {
    $definition = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $fnName }, $true)
    if ($null -eq $definition) { throw ("Missing function in host AST: " + $fnName) }; Invoke-Expression $definition.Extent.Text
}
$bootSource = [pscustomobject]@{ BootType = "Drive"; Description = "EFI Hard Drive"; FirmwarePath = $null; Device = [pscustomobject]@{ Name = "SCSI 0:0" } }; $l1 = Get-BootLabel $bootSource 0; $l2 = Get-BootLabel $bootSource 1
if ($l1 -ne "EFI Hard Drive · SCSI 0:0 〔1〕" -or $l1 -eq $l2) { throw "Boot labels must be readable and unique per position" }
$fileBoot = [pscustomobject]@{ BootType = "File"; Description = ""; FirmwarePath = "\EFI\Microsoft\Boot\bootmgfw.efi"; Device = $null }; if ((Get-BootLabel $fileBoot 0) -notmatch "bootmgfw\.efi") { throw "File boot label missing firmware path" }
$hbId = [pscustomobject]@{ Id = "84eaae65-2f2e-45f5-9bb5-0e857dc8eb47"; Name = "Localized heartbeat name" }; if (-not (Test-HeartbeatService $hbId)) { throw "Heartbeat GUID was not recognized" }
if ((Get-IntegrationStatusText ([pscustomobject]@{ PrimaryStatusDescription = ""; PrimaryOperationalStatus = "Ok" })) -ne "Ok") { throw "Integration status fallback failed" }
$script:auditVmId = [guid]::NewGuid(); $script:auditNicId = [guid]::NewGuid(); $script:auditDiskId = [guid]::NewGuid()
function Get-VM { return @([pscustomobject]@{ Id = $script:auditVmId; Name = "HSG Lab VM"; State = "Running"; ProcessorCount = 2; MemoryAssigned = 1073741824L; MemoryDemand = 536870912L }) }
function Get-VMNetworkAdapter { param([object]$VM) return @([pscustomobject]@{ Id = $script:auditNicId.ToString(); AdapterId = $script:auditNicId.ToString() }) }
function Get-VMHardDiskDrive { param([object]$VM) return @([pscustomobject]@{ Id = $script:auditDiskId.ToString() }) }
function Get-VMIntegrationService { param([object]$VM) return @([pscustomobject]@{ Id = "84eaae65-2f2e-45f5-9bb5-0e857dc8eb47"; Name = "Heartbeat"; Enabled = $true; PrimaryStatusDescription = "OK"; PrimaryOperationalStatus = "Ok" }) }
function Get-Counter { [CmdletBinding()] param([string[]]$Counter,[int]$SampleInterval,[int]$MaxSamples) return @([pscustomobject]@{ CounterSamples = @(
    [pscustomobject]@{ InstanceName = "HSG Lab VM:0"; Path = "\host\hyper-v hypervisor virtual processor(hsg lab vm:0)\% guest run time"; CookedValue = 50.0; Status = 0 },
    [pscustomobject]@{ InstanceName = "HSG Lab VM:1"; Path = "\host\hyper-v hypervisor virtual processor(hsg lab vm:1)\% guest run time"; CookedValue = 25.0; Status = 0 },
    [pscustomobject]@{ InstanceName = "unrelated_" + $script:auditDiskId.ToString(); Path = "\host\hyper-v virtual storage device(x)\read bytes/sec"; CookedValue = 1000.0; Status = 0 },
    [pscustomobject]@{ InstanceName = "unrelated_" + $script:auditDiskId.ToString(); Path = "\host\hyper-v virtual storage device(x)\write bytes/sec"; CookedValue = 2000.0; Status = 0 },
    [pscustomobject]@{ InstanceName = "unrelated_" + $script:auditNicId.ToString(); Path = "\host\hyper-v virtual network adapter(x)\bytes/sec"; CookedValue = 300.0; Status = 0 },
    [pscustomobject]@{ InstanceName = "HSG Lab VM:2"; Path = "\host\hyper-v hypervisor virtual processor(x)\% guest run time"; CookedValue = 99.0; Status = 1 }
) }) }
$metrics = Invoke-Metrics; if (@($metrics.samples).Count -ne 1) { throw "Expected one in-memory metric sample" }; $row = $metrics.samples[0]; $sample = $row.sample
if ([guid]$row.vmId -ne $script:auditVmId -or $sample.cpuPercent -ne 37.5 -or $sample.diskReadBytesPerSec -ne 1000.0 -or $sample.diskWriteBytesPerSec -ne 2000.0 -or $sample.networkBytesPerSec -ne 300.0) { throw ("Metrics aggregation mismatch: " + ($metrics | ConvertTo-Json -Depth 8 -Compress)) }
if ($sample.heartbeat -ne "OK" -or $sample.assignedMemoryBytes -ne 1073741824L -or $sample.demandMemoryBytes -ne 536870912L) { throw "Heartbeat or memory projection mismatch" }
if ($sample.timestamp -isnot [string]) { throw "Timestamp must be a string for System.Text.Json DateTimeOffset" }; $parsed = [DateTimeOffset]::MinValue; if (-not [DateTimeOffset]::TryParse($sample.timestamp, [Globalization.CultureInfo]::InvariantCulture, [Globalization.DateTimeStyles]::RoundtripKind, [ref]$parsed)) { throw "Timestamp is not round-trip ISO text" }
Write-Output ("PASS host AST helper and metrics-function execution with mocks (ISO " + $sample.timestamp + ")")
