[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$hostPath = Join-Path $root "src\HyperShell.PowerShellHost\HyperShell.Host.ps1"
$tokens = $null; $parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($hostPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -gt 0) { throw "Host parse failed" }
foreach ($fnName in @("FailOp","GetArg","State-String","Get-TargetVm","Assert-Off","Get-BootLabel","Get-MoveProtectedDiskPaths","Assert-MoveVhdChain","Invoke-MoveVmStorage","Invoke-WriteOperation")) {
    $definition = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $fnName }, $true)
    if ($null -eq $definition) { throw ("Missing function " + $fnName) }; Invoke-Expression $definition.Extent.Text
}
$ConfirmPreference = "None"
$script:allVms = @(); $script:drives = @{}; $script:snapshots = @{}; $script:vhdMap = @{}; $script:existing = New-Object "System.Collections.Generic.HashSet[string]" ([StringComparer]::OrdinalIgnoreCase); $script:reparse = New-Object "System.Collections.Generic.HashSet[string]" ([StringComparer]::OrdinalIgnoreCase)
$script:removedVms = @(); $script:removedFiles = @(); $script:memoryCalls = @(); $script:firmwareCalls = @(); $script:vhdReads = @()
function Reset-Lab { $script:allVms = @(); $script:drives = @{}; $script:snapshots = @{}; $script:vhdMap = @{}; $script:existing.Clear(); $script:reparse.Clear(); $script:removedVms = @(); $script:removedFiles = @(); $script:memoryCalls = @(); $script:firmwareCalls = @(); $script:vhdReads = @() }
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw ("ASSERTION FAILED: " + $Message) } }
function Get-VM { [CmdletBinding()] param([guid]$Id, [string]$Name) if ($PSBoundParameters.ContainsKey("Id")) { return @($script:allVms | Where-Object { [guid]$_.Id -eq $Id }) }; return @($script:allVms) }
function Get-VMHardDiskDrive { [CmdletBinding()] param([object]$VM) $key = [string]$VM.Id; if ($script:drives.ContainsKey($key + "!")) { throw $script:drives[$key + "!"] }; if ($script:drives.ContainsKey($key)) { return @($script:drives[$key]) }; return @() }
function Get-VMSnapshot { [CmdletBinding()] param([object]$VM) $key = [string]$VM.Id; if ($script:snapshots.ContainsKey($key)) { return @($script:snapshots[$key]) }; return @() }
function Get-VHD { [CmdletBinding()] param([string]$Path) $script:vhdReads += $Path; if (-not $script:vhdMap.ContainsKey($Path)) { throw ("No VHD fixture for " + $Path) }; return [pscustomobject]@{ Path = $Path; ParentPath = $script:vhdMap[$Path] } }
function Test-Path { [CmdletBinding()] param([string]$LiteralPath, [string]$PathType) return $script:existing.Contains([string]$LiteralPath) }
function Get-Item { [CmdletBinding()] param([string]$LiteralPath, [switch]$Force) if (-not $script:existing.Contains([string]$LiteralPath)) { throw "Missing file" }; $attr = if ($script:reparse.Contains([string]$LiteralPath)) { [IO.FileAttributes]::ReparsePoint } else { [IO.FileAttributes]::Normal }; return [pscustomobject]@{ FullName = [string]$LiteralPath; Attributes = $attr; PSIsContainer = $true } }
function Get-ChildItem { [CmdletBinding()] param([string]$LiteralPath,[switch]$Force) $prefix=[string]$LiteralPath.TrimEnd('\')+'\'; return @($script:existing | Where-Object { $value=[string]$_; $value -ne [string]$LiteralPath -and $value.StartsWith($prefix,[StringComparison]::OrdinalIgnoreCase) -and -not $value.Substring($prefix.Length).Contains('\') }) }
function Remove-VM { [CmdletBinding(SupportsShouldProcess=$true)] param([object]$VM,[switch]$Force) $script:removedVms += [string]$VM.Id; $script:allVms = @($script:allVms | Where-Object { [guid]$_.Id -ne [guid]$VM.Id }) }
function Remove-Item { [CmdletBinding()] param([string]$LiteralPath,[switch]$Force) $script:removedFiles += $LiteralPath; [void]$script:existing.Remove($LiteralPath); [void]$script:vhdMap.Remove($LiteralPath) }
function Set-VMMemory { [CmdletBinding()] param([object]$VM,[bool]$DynamicMemoryEnabled,[long]$StartupBytes,[long]$MinimumBytes,[long]$MaximumBytes,[int]$Buffer) $script:memoryCalls += [pscustomobject]@{ VM=[string]$VM.Id; Dynamic=$DynamicMemoryEnabled; Startup=$StartupBytes; Minimum=$MinimumBytes; Maximum=$MaximumBytes; Buffer=$Buffer } }
function Set-VMFirmware { [CmdletBinding()] param([object]$VM,[object]$VMFirmware,[object[]]$BootOrder) $script:firmwareCalls += ,@($BootOrder) }
function New-TestVm([string]$Id,[string]$State="Off",[int]$Generation=2) { return [pscustomobject]@{ Id = [guid]$Id; Name = $Id; State = $State; Generation = $Generation } }
# 1. Memory command projection
Reset-Lab; $script:sourceId = [guid]::NewGuid(); $script:allVms = @(New-TestVm $script:sourceId.ToString()); $script:sourceIdString = $script:sourceId.ToString()
$null = Invoke-WriteOperation "SetVmMemory" $script:sourceIdString ([pscustomobject]@{ dynamic=$true; startupMB=128; minimumMB=64; maximumMB=256; buffer=15 })
Assert-True ($script:memoryCalls.Count -eq 1 -and $script:memoryCalls[0].Dynamic -eq $true -and $script:memoryCalls[0].Startup -eq 134217728L -and $script:memoryCalls[0].Minimum -eq 67108864L -and $script:memoryCalls[0].Maximum -eq 268435456L -and $script:memoryCalls[0].Buffer -eq 15) "Dynamic memory arguments differ"
$null = Invoke-WriteOperation "SetVmMemory" $script:sourceIdString ([pscustomobject]@{ dynamic=$false; startupMB=256; minimumMB=64; maximumMB=512; buffer=15 })
Assert-True ($script:memoryCalls.Count -eq 2 -and $script:memoryCalls[1].Dynamic -eq $false -and $script:memoryCalls[1].Startup -eq 268435456L -and $script:memoryCalls[1].Maximum -eq 0) "Static memory must only submit startup bytes"
$script:allVms = @(New-TestVm $script:sourceIdString "Running"); $refused = $false; try { $null = Invoke-WriteOperation "SetVmMemory" $script:sourceIdString ([pscustomobject]@{ dynamic=$true; startupMB=128; minimumMB=64; maximumMB=256; buffer=15 }) } catch { $refused = ([string]$_).StartsWith("INVALID_STATE|") }; Assert-True ($refused -and $script:memoryCalls.Count -eq 2) "Running VM must reject hardware edit"
Write-Output "PASS mocked write dispatch: memory projection and Off-state guard"
# 2. Firmware boot labels map to actual objects and reject bad permutations
Reset-Lab; $script:sourceId = [guid]::NewGuid(); $script:allVms = @(New-TestVm $script:sourceId.ToString()); $script:sourceIdString = $script:sourceId.ToString(); $entries = @([pscustomobject]@{ Description="EFI Hard Drive"; BootType="Drive"; FirmwarePath=$null; Device=[pscustomobject]@{Name="SCSI 0:0"} }, [pscustomobject]@{ Description="EFI Network"; BootType="Network"; FirmwarePath=$null; Device=[pscustomobject]@{Name="NIC-1"} }, [pscustomobject]@{ Description=""; BootType="File"; FirmwarePath="\EFI\Microsoft\Boot\bootmgfw.efi"; Device=$null }); $labels = @(); for ($i=0; $i -lt $entries.Count; $i++) { $labels += Get-BootLabel $entries[$i] $i }; function Get-VMFirmware { [CmdletBinding()] param([object]$VM) return [pscustomobject]@{ BootOrder = $entries } }
$reversed = @($labels[2],$labels[0],$labels[1]); $null = Invoke-WriteOperation "SetBootOrder" $script:sourceIdString ([pscustomobject]@{ devices=$reversed })
Assert-True ($script:firmwareCalls.Count -eq 1 -and $script:firmwareCalls[0].Count -eq 3) "Firmware call count mismatch"; $sent=$script:firmwareCalls[0]; Assert-True ($sent[0].BootType -eq "File" -and $sent[1].Description -eq "EFI Hard Drive" -and $sent[2].Description -eq "EFI Network") "Firmware objects were mapped to the wrong order"
foreach ($bad in @(@($labels[0],$labels[0],$labels[1]), @($labels[0],$labels[1]), @("fabricated label"))) { $rejected=$false; try { $null = Invoke-WriteOperation "SetBootOrder" $script:sourceIdString ([pscustomobject]@{ devices=[string[]]$bad }) } catch { $rejected=([string]$_).StartsWith("VALIDATION_FAILED|") }; Assert-True $rejected "Invalid firmware permutation was accepted" }; Assert-True ($script:firmwareCalls.Count -eq 1) "Invalid permutation reached Set-VMFirmware"
Write-Output "PASS mocked write dispatch: UEFI labels reorder real objects; duplicates, omissions, and unknown labels rejected"
# 3. Exclusive-disk reference scan is fail-closed and follows complete chains
function Setup-DeleteCase([string]$candidate="C:\Lab\candidate.vhdx") { $script:targetId=[guid]::NewGuid(); $script:otherId=[guid]::NewGuid(); $script:target=New-TestVm $script:targetId.ToString(); $script:other=New-TestVm $script:otherId.ToString(); $script:allVms=@($script:target,$script:other); $script:drives=@{}; $script:snapshots=@{}; $script:vhdMap=@{}; $script:existing.Clear(); $script:reparse.Clear(); $script:removedVms=@(); $script:removedFiles=@(); $script:vhdReads=@(); $script:candidate=$candidate; $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path=$candidate }); $script:existing.Add($candidate); return $candidate }
$null=Setup-DeleteCase; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path=$script:candidate }); $script:vhdMap[$script:candidate]=$null; $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }); Assert-True ($script:removedFiles.Count -eq 0 -and $script:existing.Contains($script:candidate) -and $res.skippedSharedDisks -contains $script:candidate -and $res.deletedDisks.Count -eq 0) "Disk attached to another VM was deleted"
$null=Setup-DeleteCase; $script:leaf="C:\Lab\mid.vhdx"; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path=$script:leaf }); $script:vhdMap[$script:leaf]=$script:candidate; $script:vhdMap[$script:candidate]=$null; $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }); Assert-True ($script:removedFiles.Count -eq 0 -and $res.skippedSharedDisks -contains $script:candidate) "Base disk referenced as another VM parent was deleted"
$null=Setup-DeleteCase; $snapLeaf="C:\Lab\snap.avhdx"; $script:drives[$script:otherId.ToString()] = @(); $script:snapshots[$script:otherId.ToString()] = @([pscustomobject]@{ HardDrives=@([pscustomobject]@{ Path=$snapLeaf }) }); $script:vhdMap[$snapLeaf]=$script:candidate; $script:vhdMap[$script:candidate]=$null; $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }); Assert-True ($script:removedFiles.Count -eq 0 -and $res.skippedSharedDisks -contains $script:candidate) "Base disk referenced by another VM checkpoint was deleted"
$null=Setup-DeleteCase; $script:drives[$script:otherId.ToString() + "!"]="simulated enumeration failure"; $aborted=$false; try { $null=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }) } catch { $aborted=([string]$_).StartsWith("RESOURCE_BUSY|") }; Assert-True ($aborted -and $script:removedVms.Count -eq 0 -and $script:removedFiles.Count -eq 0 -and $script:existing.Contains($script:candidate)) "Reference-scan failure must abort before Remove-VM or Remove-Item"
$null=Setup-DeleteCase; $script:drives[$script:otherId.ToString()]=@([pscustomobject]@{ Path=$null }); $script:vhdMap[$script:otherId.ToString()]="should-not-read"; $aborted=$false; try { $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }) } catch { $aborted=$true }; Assert-True (-not $aborted) "Pass-through null path on another VM should be ignored safely"
Write-Output "PASS mocked write dispatch: DeleteVm protects attached, parent-chain, and checkpoint references; scan errors abort before deletion"
# 4. Ownership, confirmation, reparse-point skip and normal exclusive cleanup
$null=Setup-DeleteCase; $script:drives[$script:targetId.ToString()] += [pscustomobject]@{ Path=$null }; $script:drives[$script:otherId.ToString()]=@([pscustomobject]@{ Path=$null }); $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }); Assert-True ($script:removedFiles.Count -eq 1 -and $res.deletedDisks -contains $script:candidate -and -not $script:existing.Contains($script:candidate) -and $script:removedVms -contains $script:targetId.ToString()) "Exclusive disk was not deleted after registration removal"
$null=Setup-DeleteCase; $null=$script:existing.Add("C:\Lab\reparse.vhdx"); [void]$script:reparse.Add("C:\Lab\reparse.vhdx"); $script:vhdMap["C:\Lab\reparse.vhdx"]=$null; $script:drives[$script:targetId.ToString()] += [pscustomobject]@{ Path="C:\Lab\reparse.vhdx" }; $script:drives[$script:otherId.ToString()]=@(); $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName=$script:targetId.ToString() }); Assert-True ($script:removedFiles.Count -eq 1 -and $res.skippedSharedDisks -contains "C:\Lab\reparse.vhdx" -and $script:existing.Contains("C:\Lab\reparse.vhdx")) "Reparse point must never be deleted"
$null=Setup-DeleteCase; $script:drives[$script:otherId.ToString()]=@(); $refused=$false; try { $null=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$true; confirmationName="wrong name" }) } catch { $refused=([string]$_).StartsWith("VALIDATION_FAILED|") }; Assert-True ($refused -and $script:removedVms.Count -eq 0 -and $script:removedFiles.Count -eq 0) "Wrong confirmation name must not delete anything"
$null=Setup-DeleteCase; $script:drives[$script:otherId.ToString()]=@([pscustomobject]@{ Path=$null }); $res=Invoke-WriteOperation "DeleteVm" $script:targetId.ToString() ([pscustomobject]@{ deleteOwnedDisks=$false; confirmationName=$script:targetId.ToString() }); Assert-True ($script:removedVms.Count -eq 1 -and $script:removedFiles.Count -eq 0 -and $script:vhdReads.Count -eq 0 -and $script:existing.Contains($script:candidate)) "Default delete must preserve disks and skip ownership scan"
Write-Output "PASS mocked write dispatch: protected reparse points/pass-through disks, exact confirmation, and default disk preservation"

# 5. Offline relocation: one complete target directory; gates, sharing, existing-empty semantics, verified success, and fail-closed reporting.
$script:moveCalls = @()
$script:moveMode = "success"
function Move-VMStorage {
    [CmdletBinding()] param([object]$VM, [string]$DestinationStoragePath)
    $script:moveCalls += [pscustomobject]@{ VM=[string]$VM.Id; Destination=$DestinationStoragePath }
    if ($script:moveMode -eq "throw") { throw "simulated Move-VMStorage failure" }
    $key = [string]$VM.Id
    $newRoot = if ($script:moveMode -eq "unexpected") { "C:\Lab\Unexpected" } else { $DestinationStoragePath }
    $newDrives = @()
    foreach ($d in @($script:drives[$key])) {
        if ($null -ne $d.Path) {
            $newPath = Join-Path (Join-Path $newRoot "Virtual Hard Disks") (Split-Path -Leaf ([string]$d.Path))
            [void]$script:existing.Remove([string]$d.Path)
            [void]$script:vhdMap.Remove([string]$d.Path)
            [void]$script:existing.Add($newPath)
            $script:vhdMap[$newPath] = $null
            if ($script:moveMode -ne "unexpected") { $newDrives += [pscustomobject]@{ Path=$newPath } }
        }
    }
    if ($script:moveMode -ne "unexpected") { $script:drives[$key] = $newDrives }
    $script:allVms = @($script:allVms | ForEach-Object {
        if ([guid]$_.Id -eq [guid]$VM.Id) { [pscustomobject]@{ Id=$_.Id; Name=$_.Name; State=$_.State; Generation=$_.Generation; Path=$newRoot } } else { $_ }
    })
}
function New-MoveFixture([string]$State="Off") {
    Reset-Lab
    $script:moveCalls = @(); $script:moveMode = "success"
    $script:targetId = [guid]::NewGuid(); $script:otherId = [guid]::NewGuid()
    $script:allVms = @(
        [pscustomobject]@{ Id=$script:targetId; Name="HSG-Test-Move"; State=$State; Generation=2; Path="C:\Lab\Old\LabVM" }
        [pscustomobject]@{ Id=$script:otherId; Name="Other"; State="Off"; Generation=2; Path="C:\Lab\OtherVM" }
    )
    $script:leaf = "C:\Lab\Old\system.vhdx"
    $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path=$script:leaf })
    $script:drives[$script:otherId.ToString()] = @()
    $script:vhdMap[$script:leaf] = $null
    [void]$script:existing.Add($script:leaf); [void]$script:existing.Add("C:\"); [void]$script:existing.Add("C:\Lab"); [void]$script:existing.Add("C:\Lab\NewRoot"); [void]$script:existing.Add("C:\Lab\Old\LabVM")
    return [pscustomobject]@{ destinationPath="C:\Lab\NewRoot\Lab VM" }
}
function Assert-MoveRejected($fixture, [string]$code, [string]$message) {
    $rejected = $false; $caught = "none"
    try { $null = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $fixture } catch { $caught = [string]$_; $rejected = $caught.StartsWith($code + "|") }
    Assert-True ($rejected -and $script:moveCalls.Count -eq 0 -and $script:existing.Contains($script:leaf) -and $script:removedFiles.Count -eq 0) ($message + " [caught=" + $caught + "; calls=" + $script:moveCalls.Count + "; leaf=" + $script:existing.Contains($script:leaf) + "; deleted=" + $script:removedFiles.Count + "]")
}
$f = New-MoveFixture "Running"; Assert-MoveRejected $f "INVALID_STATE" "Running VM reached Move-VMStorage"
$f = New-MoveFixture; $script:snapshots[$script:targetId.ToString()] = @([pscustomobject]@{ Name="Checkpoint"; HardDrives=@() }); Assert-MoveRejected $f "INVALID_STATE" "VM with checkpoints reached Move-VMStorage"
$f = New-MoveFixture; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path=$script:leaf }); Assert-MoveRejected $f "RESOURCE_BUSY" "Disk shared with another VM was moved or deleted"
$f = New-MoveFixture; $parent = "C:\Lab\shared-base.vhdx"; [void]$script:existing.Add($parent); $script:vhdMap[$script:leaf] = $parent; $script:vhdMap[$parent] = $null
$script:snapshots[$script:otherId.ToString()] = @([pscustomobject]@{ HardDrives=@([pscustomobject]@{ Path=$parent }) }); Assert-MoveRejected $f "RESOURCE_BUSY" "VHD parent referenced by other VM checkpoint was moved"
$f = New-MoveFixture; $occupiedTarget = "C:\Lab\NewRoot\Lab VM"; [void]$script:existing.Add($occupiedTarget); [void]$script:existing.Add((Join-Path $occupiedTarget "occupied.txt")); Assert-MoveRejected $f "RESOURCE_BUSY" "Existing non-empty destination was accepted for overwrite or merge"
$f = New-MoveFixture; $script:leaf = "C:\Lab\Old\reparse.vhdx"; $script:vhdMap[$script:leaf] = $null; [void]$script:existing.Add($script:leaf); [void]$script:reparse.Add($script:leaf); $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path=$script:leaf })
$blocked = $false; try { $null = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $f } catch { $blocked = ([string]$_).StartsWith("VALIDATION_FAILED|") }
Assert-True ($blocked -and $script:moveCalls.Count -eq 0 -and $script:removedFiles.Count -eq 0) "Reparse-point disk was accepted"
$f = New-MoveFixture; $f.destinationPath = "C:\Lab\Old\LabVM\NewChild\Child"; [void]$script:existing.Add("C:\Lab\Old\LabVM\NewChild"); Assert-MoveRejected $f "PATH_INVALID" "Deep descendant inside current VM root was accepted"
$f = New-MoveFixture; $f.destinationPath = "C:\Lab\MissingParent\Child"; Assert-MoveRejected $f "PATH_INVALID" "Target with missing parent was accepted"
$f = New-MoveFixture; $f.destinationPath = "C:\Lab"; Assert-MoveRejected $f "RESOURCE_BUSY" "Existing parent-ancestor directory was accepted as a target"
$f = New-MoveFixture; $result = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $f; $expected = "C:\Lab\NewRoot\Lab VM"; $expectedDisk = Join-Path $expected "Virtual Hard Disks\system.vhdx"
Assert-True ($script:moveCalls.Count -eq 1 -and $script:moveCalls[0].Destination -eq $expected -and $result.movedTo -eq $expected -and $result.movedDisks.Count -eq 1 -and $result.movedDisks[0] -eq $expectedDisk -and -not $script:existing.Contains($script:leaf) -and $script:existing.Contains($expectedDisk) -and $script:removedFiles.Count -eq 0) "Successful relocation to a new directory did not report or verify destination paths"
$f = New-MoveFixture; $emptyTarget = "C:\Lab\NewRoot\ExistingEmpty"; [void]$script:existing.Add($emptyTarget); $f.destinationPath = $emptyTarget; $result = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $f
Assert-True ($script:moveCalls.Count -eq 1 -and $script:moveCalls[0].Destination -eq $emptyTarget -and $result.movedTo -eq $emptyTarget -and $script:existing.Contains((Join-Path $emptyTarget "Virtual Hard Disks\system.vhdx")) -and $script:removedFiles.Count -eq 0) "Existing empty target directory was not accepted and verified"
$f = New-MoveFixture; $nestedTarget = "C:\Lab\Old\LabVM\Lab-Debian"; $f.destinationPath = $nestedTarget; $result = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $f
Assert-True ($script:moveCalls.Count -eq 1 -and $script:moveCalls[0].Destination -eq $nestedTarget -and $result.movedTo -eq $nestedTarget -and $script:existing.Contains((Join-Path $nestedTarget "Virtual Hard Disks\system.vhdx")) -and -not $script:existing.Contains($script:leaf) -and $script:removedFiles.Count -eq 0) "New direct child target under original storage root was not accepted and verified"
$f = New-MoveFixture; $script:moveMode = "throw"; $incomplete = $false; try { $null = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $f } catch { $msg = [string]$_ -replace "\r|\n",""; $incomplete = $msg.StartsWith("MOVE_INCOMPLETE|") -and $msg.Contains("C:\Lab\Old\LabVM") }
Assert-True ($incomplete -and $script:moveCalls.Count -eq 1 -and $script:removedFiles.Count -eq 0 -and $script:existing.Contains($script:leaf)) ("Failed move must report incomplete/current location and never delete or retry [caught=" + $msg + "; calls=" + $script:moveCalls.Count + "; leaf=" + $script:existing.Contains($script:leaf) + "; deleted=" + $script:removedFiles.Count + "]")
$f = New-MoveFixture; $script:moveMode = "unexpected"; $unconfirmed = $false; try { $null = Invoke-WriteOperation "MoveVm" $script:targetId.ToString() $f } catch { $unconfirmed = (([string]$_ -replace "\r|\n","").StartsWith("MOVE_UNCONFIRMED|")) }
Assert-True ($unconfirmed -and $script:moveCalls.Count -eq 1 -and $script:removedFiles.Count -eq 0) "Post-move path verification failure was reported as success"
Write-Output "PASS mocked write dispatch: offline move takes one destination path, rejects Running/checkpoints/conflicts/deep descendants/shared VHD chains/reparse points; accepts new child and existing empty; verified success; failures never delete"
