[CmdletBinding()]
param([switch]$ConfirmRealHost, [int]$TimeoutSeconds = 45)
$ErrorActionPreference = "Stop"
if (-not $ConfirmRealHost) {
    Write-Host "DRY RUN: no Hyper-V commands were executed."
    Write-Host "This opt-in test creates one disposable, prefix-accounted VM lab on THIS host."
    Write-Host "Run from an elevated PowerShell on a disposable Hyper-V host: .\scripts\run-real-host-tests.ps1 -ConfirmRealHost"
    exit 0
}
$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) { throw "This opt-in test needs an already elevated PowerShell. It never elevates itself and never touches existing VMs or physical adapters." }
Import-Module Hyper-V -ErrorAction Stop
$root = Split-Path -Parent $PSScriptRoot
$hostScript = Join-Path $root "src\HyperShell.PowerShellHost\HyperShell.Host.ps1"
if (-not (Test-Path -LiteralPath $hostScript -PathType Leaf)) { throw "Host script not found: $hostScript" }
$runId = [guid]::NewGuid().ToString("N").Substring(0, 10)
$prefix = "HSG-Test-$runId-"
$ledgerDir = Join-Path $env:LOCALAPPDATA "HyperShellGui\test-runs"
$runRoot = Join-Path $ledgerDir ("work\" + $runId)
$ledgerPath = Join-Path $ledgerDir ($runId + ".json")
New-Item -ItemType Directory -Path $ledgerDir -Force | Out-Null
if (Test-Path -LiteralPath $runRoot) { throw "Unique work directory already exists; refusing to reuse it." }
$ledger = [ordered]@{ schemaVersion = 1; runId = $runId; prefix = $prefix; startedAt = (Get-Date).ToString("o"); runRoot = $runRoot; hostPid = $null; vms = @(); switches = @(); cleanup = "pending"; cleanupErrors = @(); passed = @(); failure = $null }
$proc = $null; $script:seq = 0; $script:passed = @(); $script:failure = $null; $script:step = "bootstrap"
function Save-Ledger { $ledger | ConvertTo-Json -Depth 12 | Set-Content -LiteralPath $ledgerPath -Encoding UTF8 }
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw ("ASSERTION FAILED: " + $Message) } }
function Add-PlannedVm([string]$Kind, [string]$Name) { $ledger.vms = @($ledger.vms) + @([ordered]@{ id = ""; name = $Name; kind = $Kind }); Save-Ledger }
function Set-RecordedVmId([string]$Name, [guid]$Id, [string]$NewName = "") { foreach ($v in $ledger.vms) { if ([string]$v.id -eq $Id.ToString() -or ([string]$v.id -eq "" -and $v.name -eq $Name)) { $v.id = $Id.ToString(); if ($NewName) { $v.name = $NewName }; Save-Ledger; return } }; throw "Ledger reservation missing for $Name" }
function Check-Step([string]$Name) { $script:step = $Name; Write-Host ("[TEST] " + $Name) }
function Pass-Step { $script:passed = @($script:passed) + $script:step; $ledger.passed = $script:passed; Write-Host ("  PASS " + $script:step) }
function Invoke-Host([string]$Operation, [hashtable]$Arguments, [string]$VmId = "") {
    if ($null -eq $Arguments) { $Arguments = @{} }; $script:seq++
    $envelope = @{ id = "hsg-real-$runId-$($script:seq)"; op = $Operation; vmId = $VmId; args = $Arguments }
    $script:stdin.WriteLine(($envelope | ConvertTo-Json -Depth 10 -Compress))
    $line = $script:stdout.ReadLine()
    if ($null -eq $line) { throw "Backend closed stdout while waiting for $Operation" }
    $reply = $line | ConvertFrom-Json
    if (-not $reply.ok) { throw ("BACKEND " + $Operation + " [" + $reply.errorCode + "]: " + $reply.errorMessage) }
    return $reply.data
}
function Wait-VmState([guid]$Id, [string[]]$Expected, [int]$Seconds = $TimeoutSeconds) {
    $until = (Get-Date).AddSeconds($Seconds)
    do { $rows = (Invoke-Host "ListVms" @{}).vms; $row = @($rows | Where-Object { [guid]$_.id -eq $Id }) | Select-Object -First 1; if ($null -ne $row -and $Expected -contains [string]$row.state) { return $row }; Start-Sleep -Milliseconds 400 } while ((Get-Date) -lt $until)
    $actual = if ($null -eq $row) { "missing" } else { [string]$row.state }; throw ("Timed out waiting for VM $Id state in [$($Expected -join ", ")]. Actual: $actual")
}
function Invoke-Cleanup {
    $errors = @()
    try { if ($null -ne $script:stdin) { $script:stdin.Close() } } catch { }
    try { if ($null -ne $proc -and -not $proc.HasExited) { if (-not $proc.WaitForExit(1200)) { $proc.Kill() } } } catch { }
    foreach ($record in @($ledger.vms)) {
        try {
            if ($record.id) { $vm = Get-VM -Id ([guid]$record.id) -ErrorAction SilentlyContinue } else { $vm = Get-VM -Name $record.name -ErrorAction SilentlyContinue | Where-Object { $_.Name -ceq $record.name } }
            if ($null -eq $vm) { continue }
            if (-not $record.id -and -not ([string]$vm.Name).StartsWith($prefix)) { throw "Refusing to touch unaccounted VM $($vm.Name)" }
            $st = [string]$vm.State
            if ($st -match "Saved") { Start-VM -VM $vm -ErrorAction Stop; for ($i = 0; $i -lt 80; $i++) { Start-Sleep -Milliseconds 300; $cur = Get-VM -Id $vm.Id -ErrorAction SilentlyContinue; if ($null -eq $cur -or [string]$cur.State -notmatch "Saved") { break } } }
            $cur = Get-VM -Id $vm.Id -ErrorAction SilentlyContinue; if ($null -eq $cur) { continue }
            if ([string]$cur.State -ne "Off") { Stop-VM -VM $cur -TurnOff -Force -Confirm:$false -ErrorAction Stop }
            for ($i = 0; $i -lt 80; $i++) { Start-Sleep -Milliseconds 300; $cur = Get-VM -Id $vm.Id -ErrorAction SilentlyContinue; if ($null -eq $cur -or [string]$cur.State -eq "Off") { break } }
            if ($null -ne $cur -and [string]$cur.State -ne "Off") { throw "VM did not reach Off for cleanup" }
            Remove-VM -VM $cur -Force -Confirm:$false -ErrorAction Stop
        } catch { $errors += ("VM " + $record.name + ": " + $_.Exception.Message) }
    }
    foreach ($record in @($ledger.switches)) {
        try {
            $sw = Get-VMSwitch -Name $record.name -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($null -eq $sw) { continue }
            if (-not ([string]$sw.Name).StartsWith($prefix) -or [string]$sw.SwitchType -eq "External") { throw "Refusing to remove unaccounted or external switch" }
            Remove-VMSwitch -VMSwitch $sw -Force -Confirm:$false -ErrorAction Stop
        } catch { $errors += ("Switch " + $record.name + ": " + $_.Exception.Message) }
    }
    $remaining = 0; foreach ($record in @($ledger.vms)) { if ($record.id -and (Get-VM -Id ([guid]$record.id) -ErrorAction SilentlyContinue)) { $remaining++ } elseif (-not $record.id -and (Get-VM -Name $record.name -ErrorAction SilentlyContinue)) { $remaining++ } }
    if ($remaining -eq 0 -and $errors.Count -eq 0 -and (Test-Path -LiteralPath $runRoot)) { try { Remove-Item -LiteralPath $runRoot -Recurse -Force -ErrorAction Stop } catch { $errors += ("Work files: " + $_.Exception.Message) } }
    $ledger.cleanupErrors = @($errors); $ledger.cleanup = $(if ($errors.Count -eq 0 -and $remaining -eq 0) { "complete" } else { "incomplete" }); $ledger.failure = $script:failure; $ledger.finishedAt = (Get-Date).ToString("o"); Save-Ledger
    return ,$errors
}
try {
    foreach ($leaf in @("VirtualMachines", "VirtualHardDisks", "Exported", "Cloned", "Imported")) { New-Item -ItemType Directory -Path (Join-Path $runRoot $leaf) -Force | Out-Null }
    Save-Ledger
    $psi = New-Object Diagnostics.ProcessStartInfo
    $psi.FileName = (Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe")
    $psi.Arguments = "-NoLogo -NoProfile -NonInteractive -ExecutionPolicy Bypass -File `"$hostScript`""
    $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.RedirectStandardInput = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true
    $psi.StandardOutputEncoding = New-Object Text.UTF8Encoding($false); $psi.StandardErrorEncoding = New-Object Text.UTF8Encoding($false)
    $proc = [Diagnostics.Process]::Start($psi); $ledger.hostPid = $proc.Id; Save-Ledger
    $script:stdin = $proc.StandardInput; $script:stdin.AutoFlush = $true; $script:stdout = $proc.StandardOutput
    $ready = $script:stdout.ReadLine() | ConvertFrom-Json; Assert-True ($ready.ready -eq $true) "PowerShell host did not become ready"
    Check-Step "read real host and VM list"; $before = Invoke-Host "ListVms" @{}; $info = Invoke-Host "GetHostInfo" @{}; Assert-True (-not [string]::IsNullOrWhiteSpace([string]$info.hostName)) "Host name is empty"; Assert-True (@($before.vms | Where-Object { ([string]$_.name).StartsWith($prefix) }).Count -eq 0) "Prefix unexpectedly already exists"; Pass-Step
    $swName = $prefix + "private"
    Check-Step "create a prefix-accounted private switch and edit notes"; $ledger.switches = @($ledger.switches) + @([ordered]@{ name = $swName; type = "Private" }); Save-Ledger; Invoke-Host "CreateSwitch" @{ name = $swName; switchType = "Private"; allowManagementOS = $false; notes = "HyperShellGui disposable real-host test" } | Out-Null; Invoke-Host "UpdateSwitch" @{ switchName = $swName; notes = "HyperShellGui isolated test switch" } | Out-Null; $sw = Get-VMSwitch -Name $swName -ErrorAction Stop; Assert-True ($sw.SwitchType -eq "Private" -and $sw.Notes -eq "HyperShellGui isolated test switch") "Private switch metadata mismatch"; Pass-Step
    $sourceName = $prefix + "source"; $renamedName = $prefix + "renamed"; $vmDir = Join-Path $runRoot "VirtualMachines"; $diskDir = Join-Path $runRoot "VirtualHardDisks"; $disk = Join-Path $diskDir "source.vhdx"
    Check-Step "create a blank generation-2 VM with a new dynamic disk on the private switch"; Add-PlannedVm "source" $sourceName; $created = Invoke-Host "CreateVm" @{ name = $sourceName; path = $vmDir; generation = 2; cpu = 1; memoryMB = 128; diskMode = "newDynamic"; diskPath = $disk; diskSizeGB = 1; switchName = $swName; isoPath = ""; startAfterCreate = $false }; $sourceId = [guid]$created.vmId; Set-RecordedVmId $sourceName $sourceId; Assert-True ($sourceId -ne [guid]::Empty) "CreateVm returned an empty ID"; Assert-True (Test-Path -LiteralPath $disk -PathType Leaf) "New dynamic VHDX was not created"; $detail = Invoke-Host "GetVmDetail" @{} $sourceId.ToString(); Assert-True ($detail.name -ceq $sourceName -and $detail.generation -eq 2 -and $detail.state -eq "Off") "New VM detail mismatch"; Assert-True ($detail.processorCount -eq 1 -and $detail.memory.dynamicEnabled -eq $false -and $detail.memory.startupBytes -eq 134217728) "Initial CPU or memory mismatch"; Assert-True (@($detail.adapters | Where-Object { $_.switchName -eq $swName }).Count -eq 1) "New VM is not connected to the private switch"; Pass-Step
    Check-Step "notes, rename, processor and dynamic/static memory"; Invoke-Host "SetVmNotes" @{ notes = "HSG-Test real-host isolated note O'Brien" } $sourceId.ToString() | Out-Null; Invoke-Host "SetVmCpu" @{ count = 2 } $sourceId.ToString() | Out-Null; Invoke-Host "SetVmMemory" @{ dynamic = $true; startupMB = 128; minimumMB = 64; maximumMB = 256; buffer = 15 } $sourceId.ToString() | Out-Null; $detail = Invoke-Host "GetVmDetail" @{} $sourceId.ToString(); Assert-True ($detail.notes -eq "HSG-Test real-host isolated note O'Brien" -and $detail.processorCount -eq 2) "Notes or CPU update not read back"; Assert-True ($detail.memory.dynamicEnabled -eq $true -and $detail.memory.minimumBytes -eq 67108864 -and $detail.memory.maximumBytes -eq 268435456) "Dynamic memory update not read back"; Invoke-Host "SetVmMemory" @{ dynamic = $false; startupMB = 128; minimumMB = 64; maximumMB = 256; buffer = 15 } $sourceId.ToString() | Out-Null; $detail = Invoke-Host "GetVmDetail" @{} $sourceId.ToString(); Assert-True ($detail.memory.dynamicEnabled -eq $false -and $detail.memory.startupBytes -eq 134217728) "Static memory update not read back"; Invoke-Host "RenameVm" @{ name = $renamedName } $sourceId.ToString() | Out-Null; $detail = Invoke-Host "GetVmDetail" @{} $sourceId.ToString(); Assert-True ($detail.name -ceq $renamedName) "Rename not read back"; Set-RecordedVmId $sourceName $sourceId $renamedName; Pass-Step
    Check-Step "add, connect, disconnect and remove a synthetic network adapter"; Invoke-Host "AddVmNic" @{ switchName = "" } $sourceId.ToString() | Out-Null; $detail = Invoke-Host "GetVmDetail" @{} $sourceId.ToString(); $nic = @($detail.adapters | Where-Object { -not $_.switchName }) | Select-Object -First 1; Assert-True ($null -ne $nic) "Added adapter is missing"; $nicName = [string]$nic.name; Invoke-Host "ConnectVmNic" @{ adapterName = $nicName; switchName = $swName } $sourceId.ToString() | Out-Null; $after = @((Invoke-Host "GetVmDetail" @{} $sourceId.ToString()).adapters | Where-Object { $_.name -eq $nicName }); Assert-True ($after.Count -eq 1 -and $after[0].switchName -eq $swName) "Adapter did not connect"; Invoke-Host "DisconnectVmNic" @{ adapterName = $nicName } $sourceId.ToString() | Out-Null; $after = @((Invoke-Host "GetVmDetail" @{} $sourceId.ToString()).adapters | Where-Object { $_.name -eq $nicName }); Assert-True ($after.Count -eq 1 -and -not $after[0].switchName) "Adapter did not disconnect"; Invoke-Host "RemoveVmNic" @{ adapterName = $nicName } $sourceId.ToString() | Out-Null; $after = @((Invoke-Host "GetVmDetail" @{} $sourceId.ToString()).adapters | Where-Object { $_.name -eq $nicName }); Assert-True ($after.Count -eq 0) "Adapter was not removed"; Pass-Step
    $cpName = $prefix + "checkpoint"
    Check-Step "checkpoint create, list, restore and delete"; Invoke-Host "CreateCheckpoint" @{ name = $cpName } $sourceId.ToString() | Out-Null; $snaps = @((Invoke-Host "ListSnapshots" @{} $sourceId.ToString()).snapshots); $snap = @($snaps | Where-Object { $_.name -eq $cpName }) | Select-Object -First 1; Assert-True ($null -ne $snap) "Created checkpoint is missing"; $snapId = [guid]$snap.id; $ledger | Add-Member -NotePropertyName snapshots -NotePropertyValue @([ordered]@{ id = $snapId.ToString(); vmId = $sourceId.ToString(); name = $cpName }) -Force; Save-Ledger; Invoke-Host "RestoreCheckpoint" @{ snapshotId = $snapId.ToString() } $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Off"); Invoke-Host "DeleteCheckpoint" @{ snapshotId = $snapId.ToString(); includeChildren = $false } $sourceId.ToString() | Out-Null; for ($i = 0; $i -lt 40; $i++) { $left = @((Invoke-Host "ListSnapshots" @{} $sourceId.ToString()).snapshots); if ($left.Count -eq 0) { break }; Start-Sleep -Milliseconds 400 }; Assert-True ($left.Count -eq 0) "Checkpoint still present after delete"; Pass-Step
    Check-Step "start, suspend, resume, save, start from saved, discard, start and turn off"; Invoke-Host "StartVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Running"); Invoke-Host "SuspendVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Paused", "PausedCritical"); Invoke-Host "ResumeVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Running"); $metricData = Invoke-Host "GetMetrics" @{}; Assert-True ($null -ne $metricData.samples) "Metrics response missing samples"; $metric = @($metricData.samples | Where-Object { [string]$_.vmId -eq $sourceId.ToString() -or [string]$_.vmId -eq $sourceId.ToString("N") }); Assert-True ($metric.Count -eq 1) "Running test VM missing from metric sample"; Invoke-Host "SaveVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Saved", "SavedCritical"); Invoke-Host "StartVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Running"); Invoke-Host "SaveVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Saved", "SavedCritical"); Invoke-Host "DiscardSavedState" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Off"); Invoke-Host "StartVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Running"); Invoke-Host "TurnOffVm" @{} $sourceId.ToString() | Out-Null; $null = Wait-VmState $sourceId @("Off"); Pass-Step
    Check-Step "export an offline checkpoint-free VM"; $exportRoot = Join-Path $runRoot "Exported"; $exported = Invoke-Host "ExportVm" @{ destinationRoot = $exportRoot } $sourceId.ToString(); $exportFolder = [string]$exported.exportFolder; Assert-True (Test-Path -LiteralPath $exportFolder -PathType Container) "Export folder missing"; $cfg = @(Get-ChildItem -LiteralPath $exportFolder -Recurse -File -Filter "*.vmcx" -ErrorAction SilentlyContinue); Assert-True ($cfg.Count -ge 1) "Export contains no .vmcx config"; Pass-Step
    $cloneName = $prefix + "clone"; $cloneRoot = Join-Path $runRoot "Cloned"
    Check-Step "independent full clone gets a new ID and separate disk files"; Add-PlannedVm "clone" $cloneName; $cloned = Invoke-Host "CloneVm" @{ newName = $cloneName; destinationRoot = $cloneRoot } $sourceId.ToString(); $cloneId = [guid]$cloned.newVmId; Set-RecordedVmId $cloneName $cloneId; Assert-True ($cloneId -ne [guid]::Empty -and $cloneId -ne $sourceId) "Clone ID is not new"; $cloneDetail = Invoke-Host "GetVmDetail" @{} $cloneId.ToString(); Assert-True ($cloneDetail.state -eq "Off" -and $cloneDetail.name -ceq $cloneName) "Clone detail mismatch"; $cd = @($cloneDetail.disks); Assert-True ($cd.Count -ge 1) "Clone has no disk"; $cloneDisk = [string]$cd[0].path; Assert-True ($cloneDisk -and $cloneDisk -ine $disk -and (Test-Path -LiteralPath $cloneDisk -PathType Leaf)) "Clone does not own a separate disk file"; Assert-True (Test-Path -LiteralPath $disk -PathType Leaf) "Cloning changed or removed source disk"; Pass-Step
    $importName = $prefix + "import"; $importRoot = Join-Path $runRoot "Imported"
    Check-Step "import an export as a new VM"; Add-PlannedVm "import" $importName; $imported = Invoke-Host "ImportVm" @{ sourceFolder = $exportFolder; newName = $importName; destinationRoot = $importRoot }; $importId = [guid]$imported.newVmId; Set-RecordedVmId $importName $importId; Assert-True ($importId -ne [guid]::Empty -and $importId -ne $sourceId -and $importId -ne $cloneId) "Import ID is not new"; $importDetail = Invoke-Host "GetVmDetail" @{} $importId.ToString(); Assert-True ($importDetail.name -ceq $importName -and $importDetail.state -eq "Off") "Imported VM detail mismatch"; $idiscs = @($importDetail.disks); Assert-True ($idiscs.Count -ge 1) "Import has no disk"; $importDisk = [string]$idiscs[0].path; Assert-True ($importDisk -and $importDisk -ine $disk -and (Test-Path -LiteralPath $importDisk -PathType Leaf)) "Imported VM does not have its own disk file"; Pass-Step
    Check-Step "delete source with typed name and remove only its exclusive disk"; $deleted = Invoke-Host "DeleteVm" @{ deleteOwnedDisks = $true; confirmationName = $renamedName } $sourceId.ToString(); Assert-True (-not (Get-VM -Id $sourceId -ErrorAction SilentlyContinue)) "Source registration still exists"; Assert-True (-not (Test-Path -LiteralPath $disk)) "Exclusive source disk was not removed"; Assert-True (@($deleted.deletedDisks | Where-Object { $_ -ieq $disk }).Count -eq 1) "Deleted disk list does not contain source disk"; Assert-True ((Get-VM -Id $cloneId -ErrorAction SilentlyContinue) -and (Get-VM -Id $importId -ErrorAction SilentlyContinue)) "Delete source affected independent copies"; Assert-True (Test-Path -LiteralPath $cloneDisk -PathType Leaf) "Clone disk disappeared with source"; Pass-Step
} catch { $script:failure = ("[" + $script:step + "] " + $_.Exception.Message); Write-Host ("FAIL " + $script:failure) -ForegroundColor Red }
finally {
    $cleanupErrors = Invoke-Cleanup
    foreach ($e in @($cleanupErrors)) { Write-Host ("CLEANUP ERROR: " + $e) -ForegroundColor Red }
    Write-Host ("Ledger: " + $ledgerPath)
    Write-Host ("Passed: " + @($script:passed).Count + "; cleanup: " + $ledger.cleanup)
}
if ($script:failure -or $ledger.cleanup -ne "complete") { exit 1 }
Write-Host "All opt-in real-host automated checks passed and accounted resources were cleaned."
exit 0
