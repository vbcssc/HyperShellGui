[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$hostPath = Join-Path $root "src\HyperShell.PowerShellHost\HyperShell.Host.ps1"
$tokens = $null; $parseErrors = $null
$ast = [System.Management.Automation.Language.Parser]::ParseFile($hostPath, [ref]$tokens, [ref]$parseErrors)
if ($parseErrors.Count -gt 0) { throw "Host parse failed" }
foreach ($fnName in @("FailOp","GetArg","State-String","Get-TargetVm","Assert-Off","Get-BootLabel","Get-MoveProtectedDiskPaths","Assert-MoveVhdChain","Invoke-MoveVmStorage","Assert-CompactDiskUnreferenced","Invoke-ReclaimVmDiskSpace","Get-ConversionJournalPath","Read-ConversionJournal","Write-ConversionJournal","Remove-ConversionJournal","Complete-ConversionJournal","Get-VmBootSignatures","Restore-VmBootOrder","Add-ConversionDiskAttachment","Restore-ConversionSourceDisk","Invoke-PendingConversionRecovery","Invoke-ConvertVmDisk","Invoke-WriteOperation")) {
    $definition = $ast.Find({ param($node) $node -is [System.Management.Automation.Language.FunctionDefinitionAst] -and $node.Name -eq $fnName }, $true)
    if ($null -eq $definition) { throw ("Missing function " + $fnName) }; Invoke-Expression $definition.Extent.Text
}
$ConfirmPreference = "None"
$script:allVms = @(); $script:drives = @{}; $script:snapshots = @{}; $script:vhdMap = @{}; $script:existing = New-Object "System.Collections.Generic.HashSet[string]" ([StringComparer]::OrdinalIgnoreCase); $script:reparse = New-Object "System.Collections.Generic.HashSet[string]" ([StringComparer]::OrdinalIgnoreCase)
$script:removedVms = @(); $script:removedFiles = @(); $script:memoryCalls = @(); $script:firmwareCalls = @(); $script:vhdReads = @()
$script:vhdTypes = @{}; $script:vhdFormats = @{}; $script:fileLengths = @{}; $script:compactMounted = @(); $script:compactOptimized = @(); $script:compactDismounted = @(); $script:compactMountMode = "success"; $script:compactOptimizeMode = "success"; $script:compactDismountMode = "success"; $script:compactAfterLength = [long]0; $script:compactActive = New-Object "System.Collections.Generic.HashSet[string]" ([StringComparer]::OrdinalIgnoreCase)
function Reset-Lab { $script:allVms = @(); $script:drives = @{}; $script:snapshots = @{}; $script:vhdMap = @{}; $script:vhdTypes = @{}; $script:vhdFormats = @{}; $script:fileLengths = @{}; $script:existing.Clear(); $script:reparse.Clear(); $script:removedVms = @(); $script:removedFiles = @(); $script:memoryCalls = @(); $script:firmwareCalls = @(); $script:vhdReads = @(); $script:compactMounted = @(); $script:compactOptimized = @(); $script:compactDismounted = @(); $script:compactMountMode = "success"; $script:compactOptimizeMode = "success"; $script:compactDismountMode = "success"; $script:compactAfterLength = [long]0; $script:compactActive.Clear() }
function Assert-True([bool]$Condition, [string]$Message) { if (-not $Condition) { throw ("ASSERTION FAILED: " + $Message) } }
function Get-VM { [CmdletBinding()] param([guid]$Id, [string]$Name) if ($PSBoundParameters.ContainsKey("Id")) { return @($script:allVms | Where-Object { [guid]$_.Id -eq $Id }) }; return @($script:allVms) }
function Get-VMHardDiskDrive { [CmdletBinding()] param([object]$VM) $key = [string]$VM.Id; if ($script:drives.ContainsKey($key + "!")) { throw $script:drives[$key + "!"] }; if ($script:drives.ContainsKey($key)) { return @($script:drives[$key]) }; return @() }
function Get-VMSnapshot { [CmdletBinding()] param([object]$VM) $key = [string]$VM.Id; if ($script:snapshots.ContainsKey($key)) { return @($script:snapshots[$key]) }; return @() }
function Get-VHD { [CmdletBinding()] param([string]$Path) $script:vhdReads += $Path; if (-not $script:vhdMap.ContainsKey($Path)) { throw ("No VHD fixture for " + $Path) }; $vt = if ($script:vhdTypes.ContainsKey($Path)) { [string]$script:vhdTypes[$Path] } else { "Dynamic" }; $vf = if ($script:vhdFormats.ContainsKey($Path)) { [string]$script:vhdFormats[$Path] } else { "VHDX" }; $vs = if ($null -ne $script:vhdSizes -and $script:vhdSizes.ContainsKey($Path)) { [long]$script:vhdSizes[$Path] } else { 1073741824L }; return [pscustomobject]@{ Path = $Path; ParentPath = $script:vhdMap[$Path]; VhdType = $vt; VhdFormat = $vf; Size = $vs } }
function Test-Path { [CmdletBinding()] param([string]$LiteralPath, [string]$PathType) return $script:existing.Contains([string]$LiteralPath) }
function Get-Item { [CmdletBinding()] param([string]$LiteralPath, [switch]$Force) if (-not $script:existing.Contains([string]$LiteralPath)) { throw "Missing file" }; $attr = if ($script:reparse.Contains([string]$LiteralPath)) { [IO.FileAttributes]::ReparsePoint } else { [IO.FileAttributes]::Normal }; $len = if ($script:fileLengths.ContainsKey([string]$LiteralPath)) { [long]$script:fileLengths[[string]$LiteralPath] } else { 0L }; return [pscustomobject]@{ FullName = [string]$LiteralPath; Attributes = $attr; PSIsContainer = $true; Length = $len } }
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

# 6. Offline space reclaim: dynamic VHDX only, read-only mount/full compact/unmount, fail closed on dependencies and errors.
function Mount-VHD {
    [CmdletBinding()] param([string]$Path, [switch]$ReadOnly)
    if ($script:compactMountMode -eq "throw") { throw "simulated mount failure" }
    $script:compactMounted += [pscustomobject]@{ Path = $Path; ReadOnly = [bool]$ReadOnly }
    [void]$script:compactActive.Add($Path)
}
function Optimize-VHD {
    [CmdletBinding()] param([string]$Path, [string]$Mode)
    if (-not $script:compactActive.Contains($Path)) { throw "Optimize-VHD called without mount" }
    $wasReadOnly = (@($script:compactMounted | Where-Object { $_.Path -eq $Path -and $_.ReadOnly }).Count -gt 0)
    $script:compactOptimized += [pscustomobject]@{ Path = $Path; Mode = $Mode; MountedReadOnly = $wasReadOnly }
    if ($script:compactOptimizeMode -eq "throw") { throw "simulated optimize failure" }
    if ($script:compactAfterLength -gt 0) { $script:fileLengths[$Path] = [long]$script:compactAfterLength }
}
function Dismount-VHD {
    [CmdletBinding()] param([string]$Path)
    if (-not $script:compactActive.Contains($Path)) { throw "Dismount-VHD called without mount" }
    $script:compactDismounted += $Path; [void]$script:compactActive.Remove($Path)
    if ($script:compactDismountMode -eq "throw") { throw "simulated dismount failure" }
}
function New-CompactFixture([string]$State = "Off", [string]$Path = "C:\Lab\HSG-Test-Compact.vhdx") {
    Reset-Lab
    $script:targetId = [guid]::NewGuid(); $script:otherId = [guid]::NewGuid(); $script:compactPath = $Path
    $script:allVms = @([pscustomobject]@{ Id = $script:targetId; Name = "HSG-Test-Compact"; State = $State; Generation = 2 }, [pscustomobject]@{ Id = $script:otherId; Name = "HSG-Test-Other"; State = "Off"; Generation = 2 })
    $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path = $Path }); $script:drives[$script:otherId.ToString()] = @()
    $script:vhdMap[$Path] = $null; $script:vhdTypes[$Path] = "Dynamic"; $script:vhdFormats[$Path] = "VHDX"; $script:fileLengths[$Path] = [long]805306368
    [void]$script:existing.Add($Path)
    return [pscustomobject]@{ path = $Path }
}
function Assert-CompactRejected($fixture, [string]$code, [string]$why) {
    $caught = "none"
    try { $null = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $fixture } catch { $caught = [string]$_ }
    Assert-True ($caught.StartsWith($code + "|") -and $script:compactMounted.Count -eq 0 -and $script:compactOptimized.Count -eq 0 -and $script:compactDismounted.Count -eq 0 -and $script:removedFiles.Count -eq 0) ($why + " [caught=" + $caught + "; mount=" + $script:compactMounted.Count + "; optimize=" + $script:compactOptimized.Count + "]")
}
$f = New-CompactFixture; $script:compactAfterLength = [long]134217728
$result = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $f
Assert-True ($result.vmId -eq $script:targetId -and $result.diskPath -eq $script:compactPath -and $result.beforeBytes -eq 805306368L -and $result.afterBytes -eq 134217728L -and $result.freedBytes -eq 671088640L) "Reclaim result accounting differs from the actual host-file length change"
Assert-True ($script:compactMounted.Count -eq 1 -and $script:compactMounted[0].Path -eq $script:compactPath -and $script:compactMounted[0].ReadOnly -eq $true -and $script:compactOptimized.Count -eq 1 -and $script:compactOptimized[0].Mode -eq "Full" -and $script:compactOptimized[0].MountedReadOnly -eq $true -and $script:compactDismounted.Count -eq 1 -and $script:compactDismounted[0] -eq $script:compactPath -and $script:compactActive.Count -eq 0) "Reclaim must mount the selected VHDX read-only, optimize Full while mounted, then dismount"
Assert-True ($script:fileLengths[$script:compactPath] -eq 134217728L -and $script:existing.Contains($script:compactPath) -and $script:removedFiles.Count -eq 0 -and $script:removedVms.Count -eq 0 -and [string]$result.message -like "*最大容量未改变*") "Successful reclaim must only shrink the host file and preserve VM/disk registration"
Write-Output "PASS mocked reclaim: Off dynamic VHDX is read-only mounted, Full compacted, dismounted, size delta reported, nothing deleted"
$f = New-CompactFixture; $script:compactAfterLength = [long]805306368
$result = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $f
Assert-True ($result.freedBytes -eq 0L -and $result.beforeBytes -eq $result.afterBytes -and [string]$result.message -like "*没有减少*" -and $script:compactMounted.Count -eq 1 -and $script:compactOptimized.Count -eq 1 -and $script:compactDismounted.Count -eq 1 -and $script:removedFiles.Count -eq 0) "No-op compaction must report zero freed bytes honestly and still dismount"
Write-Output "PASS mocked reclaim: successful no-op reports zero reduction without claiming savings"
$f = New-CompactFixture "Running"; Assert-CompactRejected $f "INVALID_STATE" "Running VM reached compaction"
$f = New-CompactFixture; $script:snapshots[$script:targetId.ToString()] = @([pscustomobject]@{ Name = "Checkpoint" }); Assert-CompactRejected $f "INVALID_STATE" "VM with checkpoints reached compaction"
$f = New-CompactFixture; $foreign = "C:\Lab\HSG-Test-Foreign.vhdx"; [void]$script:existing.Add($foreign); $script:vhdMap[$foreign] = $null; $script:vhdTypes[$foreign] = "Dynamic"; $script:vhdFormats[$foreign] = "VHDX"; $script:fileLengths[$foreign] = 100000L; $f.path = $foreign; Assert-CompactRejected $f "VM_NOT_FOUND" "Disk not attached to the selected VM was accepted"
$f = New-CompactFixture; $f.path = "C:\Lab\HSG-Test-Legacy.vhd"; $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path = $f.path }); Assert-CompactRejected $f "VALIDATION_FAILED" "Legacy .vhd extension was accepted"
$f = New-CompactFixture; $script:vhdTypes[$script:compactPath] = "Fixed"; Assert-CompactRejected $f "VALIDATION_FAILED" "Fixed VHDX was accepted for reclaim"
$f = New-CompactFixture; $script:vhdTypes[$script:compactPath] = "Differencing"; Assert-CompactRejected $f "VALIDATION_FAILED" "Differencing VHDX was accepted for reclaim"
$f = New-CompactFixture; $script:vhdFormats[$script:compactPath] = "VHD"; Assert-CompactRejected $f "VALIDATION_FAILED" "Legacy VHD format was accepted for reclaim"
$f = New-CompactFixture; $script:vhdMap[$script:compactPath] = "C:\Lab\HSG-Test-Base.vhdx"; Assert-CompactRejected $f "VALIDATION_FAILED" "Dynamic VHDX with a parent path was accepted for reclaim"
$f = New-CompactFixture; [void]$script:existing.Remove($script:compactPath); Assert-CompactRejected $f "PATH_INVALID" "Missing VHDX file was accepted"
$f = New-CompactFixture; [void]$script:reparse.Add($script:compactPath); Assert-CompactRejected $f "VALIDATION_FAILED" "Reparse-point VHDX was accepted for reclaim"
$f = New-CompactFixture; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path = $script:compactPath }); Assert-CompactRejected $f "RESOURCE_BUSY" "Disk shared directly with another VM was compacted"
$f = New-CompactFixture; $child = "C:\Lab\HSG-Test-Other.avhdx"; [void]$script:existing.Add($child); $script:vhdMap[$child] = $script:compactPath; $script:vhdTypes[$child] = "Differencing"; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path = $child }); Assert-CompactRejected $f "RESOURCE_BUSY" "Disk used as the parent of another VM's differencing disk was compacted"
$f = New-CompactFixture; $child = "C:\Lab\HSG-Test-Other.avhdx"; [void]$script:existing.Add($child); $script:vhdMap[$child] = $script:compactPath; $script:vhdTypes[$child] = "Differencing"; $script:snapshots[$script:otherId.ToString()] = @([pscustomobject]@{ HardDrives = @([pscustomobject]@{ Path = $child }) }); $script:vhdReads = @(); Assert-CompactRejected $f "RESOURCE_BUSY" "Disk used as the parent of another VM's checkpoint disk was compacted"
$f = New-CompactFixture; $script:drives[$script:otherId.ToString() + "!"] = "simulated enumeration failure"; Assert-CompactRejected $f "RESOURCE_BUSY" "Dependency enumeration failure did not fail closed before compaction"
$f = New-CompactFixture; $broken = "C:\Lab\HSG-Test-Other.vhdx"; [void]$script:existing.Add($broken); $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path = $broken }); Assert-CompactRejected $f "RESOURCE_BUSY" "Unreadable dependency chain did not fail closed before compaction"
Write-Output "PASS mocked reclaim: rejects Running/checkpoints/unattached/VHD/fixed/differencing/missing/reparse/shared/parent-dependent disks and fails closed on reference-scan errors"
$f = New-CompactFixture; $script:compactAfterLength = [long]268435456
$unrelated = "C:\Lab\HSG-Test-Other.vhdx"; $base = "C:\Lab\HSG-Test-Base.vhdx"; foreach ($p in @($unrelated, $base)) { [void]$script:existing.Add($p); $script:vhdTypes[$p] = "Dynamic"; $script:vhdFormats[$p] = "VHDX" }; $script:vhdMap[$unrelated] = $base; $script:vhdMap[$base] = $null; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path = $unrelated })
$result = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $f
Assert-True ($result.freedBytes -eq 536870912L -and $script:compactOptimized.Count -eq 1 -and $script:compactDismounted.Count -eq 1) "Unrelated valid VM disk chain blocked reclaim"
Write-Output "PASS mocked reclaim: unrelated valid VHD chains do not block the selected disk"
$f = New-CompactFixture; $script:compactMountMode = "throw"; $caught = "none"; try { $null = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $f } catch { $caught = [string]$_ }
Assert-True ($caught.StartsWith("COMPACT_MOUNT_FAILED|") -and $script:compactMounted.Count -eq 0 -and $script:compactOptimized.Count -eq 0 -and $script:compactDismounted.Count -eq 0 -and $script:fileLengths[$script:compactPath] -eq 805306368L -and $script:existing.Contains($script:compactPath) -and $script:removedFiles.Count -eq 0) ("Mount failure was not reported without compaction/dismount [caught=" + $caught + "]")
$f = New-CompactFixture; $script:compactOptimizeMode = "throw"; $caught = "none"; try { $null = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $f } catch { $caught = [string]$_ }
Assert-True ($caught.StartsWith("COMPACT_FAILED|") -and $script:compactMounted.Count -eq 1 -and $script:compactOptimized.Count -eq 1 -and $script:compactDismounted.Count -eq 1 -and $script:compactActive.Count -eq 0 -and $script:fileLengths[$script:compactPath] -eq 805306368L -and $script:existing.Contains($script:compactPath) -and $script:removedFiles.Count -eq 0) ("Compact failure must still dismount and preserve the VHDX [caught=" + $caught + "]")
$f = New-CompactFixture; $script:compactAfterLength = [long]134217728; $script:compactDismountMode = "throw"; $caught = "none"; try { $null = Invoke-WriteOperation "ReclaimVmDiskSpace" $script:targetId.ToString() $f } catch { $caught = [string]$_ }
Assert-True ($caught.StartsWith("COMPACT_UNMOUNT_FAILED|") -and $caught.Contains("无法确认最终状态") -and $script:compactOptimized.Count -eq 1 -and $script:compactDismounted.Count -eq 1 -and $script:existing.Contains($script:compactPath) -and $script:removedFiles.Count -eq 0) ("Unmount failure after Optimize returned was falsely reported as success [caught=" + $caught + "]")
Write-Output "PASS mocked reclaim: mount failure, optimize failure with dismount, and unmount-after-optimize failure report distinct non-success outcomes and never delete"

# 7. Offline disk format conversion: preflight, journal, detach, Convert-VHD, verify, attach or restore, startup recovery.
$script:convertCalls = @(); $script:removeDriveCalls = @(); $script:addDriveCalls = @(); $script:convertMode = 'success'; $script:convertActualFormat = $null; $script:convertActualType = $null; $script:convertActualParent = $null; $script:convertActualSize = $null; $script:convertOutputLength = 0L; $script:attachFailPath = $null; $script:addFailPath = $null; $script:removeMode = 'success'; $script:bootBadPath = $null
function Remove-VMHardDiskDrive {
    [CmdletBinding(SupportsShouldProcess=$true)] param([object]$VMHardDiskDrive)
    $script:removeDriveCalls += [pscustomobject]@{ Path = [string]$VMHardDiskDrive.Path; ControllerType = [string]$VMHardDiskDrive.ControllerType; ControllerNumber = [int]$VMHardDiskDrive.ControllerNumber; ControllerLocation = [int]$VMHardDiskDrive.ControllerLocation }
    if ($script:removeMode -eq 'throw') { throw 'simulated detach failure' }
    foreach ($key in @($script:drives.Keys)) { $script:drives[$key] = @($script:drives[$key] | Where-Object { -not [object]::ReferenceEquals($_, $VMHardDiskDrive) }) }
}
function Add-VMHardDiskDrive {
    [CmdletBinding()] param([object]$VM, [string]$Path, [string]$ControllerType, [int]$ControllerNumber, [int]$ControllerLocation)
    $script:addDriveCalls += [pscustomobject]@{ VmId = [guid]$VM.Id; Path = $Path; ControllerType = $ControllerType; ControllerNumber = $ControllerNumber; ControllerLocation = $ControllerLocation }
    if ($Path -eq $script:addFailPath) { throw 'simulated add failure' }; if ($Path -eq $script:attachFailPath) { throw 'simulated attach failure' }
    $drive = [pscustomobject]@{ Path = $Path; ControllerType = $ControllerType; ControllerNumber = $ControllerNumber; ControllerLocation = $ControllerLocation }
    $key = [string]$VM.Id; $script:drives[$key] = @($script:drives[$key]) + $drive
}
function Get-VMFirmware {
    [CmdletBinding()] param([object]$VM)
    $entries = @(); foreach ($d in @($script:drives[[string]$VM.Id])) { if ([string]::IsNullOrWhiteSpace([string]$d.Path)) { continue }; $desc = if ([string]$d.Path -eq $script:bootBadPath) { 'Unexpected Firmware Entry' } else { 'EFI Hard Drive' }; $entries += [pscustomobject]@{ BootType = 'Drive'; Description = $desc; FirmwarePath = $null; Device = [pscustomobject]@{ Name = ([string]$d.ControllerType + ' ' + [string]$d.ControllerNumber + ':' + [string]$d.ControllerLocation) } } }; return [pscustomobject]@{ BootOrder = @($entries) }
}
function Set-VMFirmware { [CmdletBinding()] param([object]$VM, [object]$VMFirmware, [object[]]$BootOrder) $script:firmwareCalls += ,@($BootOrder) }
function Get-VMBios { [CmdletBinding()] param([object]$VM) return [pscustomobject]@{ StartupOrder = @('CD','IDE','LegacyNetworkAdapter') } }
function Set-VMBios { [CmdletBinding()] param([object]$VM, [object[]]$StartupOrder) $script:firmwareCalls += ,@($StartupOrder) }
function Convert-VHD {
    [CmdletBinding()] param([string]$Path, [string]$DestinationPath, [string]$VHDType)
    $owner = @(); foreach ($v in @($script:allVms)) { $owned = @($script:drives[[string]$v.Id] | Where-Object { [string]$_.Path -eq $Path }); if ($owned.Count -gt 0) { $owner += [string]$v.Id } }
    $script:convertCalls += [pscustomobject]@{ Path = $Path; DestinationPath = $DestinationPath; VHDType = $VHDType; SourceDetached = ($owner.Count -eq 0) }
    if ($owner.Count -gt 0) { throw 'Convert-VHD requires the source disk to be detached' }
    $fmt = if ($script:convertActualFormat) { $script:convertActualFormat } else { [IO.Path]::GetExtension($DestinationPath).TrimStart('.').ToUpperInvariant() }; $tp = if ($script:convertActualType) { $script:convertActualType } else { $VHDType }; $sz = if ($null -ne $script:convertActualSize) { [long]$script:convertActualSize } else { [long]$script:vhdSizes[$Path] }; $len = if ($script:convertOutputLength -gt 0) { [long]$script:convertOutputLength } elseif ($tp -eq 'Fixed') { $sz } else { 104857600L }
    [void]$script:existing.Add($DestinationPath); $script:vhdMap[$DestinationPath] = $script:convertActualParent; $script:vhdFormats[$DestinationPath] = $fmt; $script:vhdTypes[$DestinationPath] = $tp; $script:vhdSizes[$DestinationPath] = $sz; $script:fileLengths[$DestinationPath] = $len
    if ($script:convertMode -eq 'throw') { throw 'simulated conversion interruption' }
}
function Reset-ConvertState {
    $script:convertCalls = @(); $script:removeDriveCalls = @(); $script:addDriveCalls = @(); $script:convertMode = 'success'; $script:convertActualFormat = $null; $script:convertActualType = $null; $script:convertActualParent = $null; $script:convertActualSize = $null; $script:convertOutputLength = 0L; $script:attachFailPath = $null; $script:addFailPath = $null; $script:removeMode = 'success'; $script:bootBadPath = $null; $script:ConversionRecoveryStatus = $null
    if ([IO.File]::Exists($script:ConversionJournalOverride)) { [IO.File]::Delete($script:ConversionJournalOverride) }
}
$journalRoot = Join-Path ([IO.Path]::GetTempPath()) ('hsg-convert-rules-' + [guid]::NewGuid().ToString('N')); [void][IO.Directory]::CreateDirectory($journalRoot); $script:ConversionJournalOverride = Join-Path $journalRoot 'pending-disk-conversion.json'
function New-ConvertFixture([string]$State = 'Off', [string]$Source = 'C:\Lab\HSG-Test-Legacy.vhd', [string]$SourceFormat = 'VHD', [string]$SourceType = 'Fixed', [string]$Destination = 'C:\Lab\Converted\HSG-Test-Converted.vhdx', [string]$TargetType = 'Dynamic', [bool]$Switch = $true) {
    Reset-Lab; Reset-ConvertState; $script:vhdSizes = @{}
    $script:targetId = [guid]::NewGuid(); $script:otherId = [guid]::NewGuid(); $script:convertSource = $Source
    $script:allVms = @([pscustomobject]@{ Id = $script:targetId; Name = 'HSG-Test-Convert'; State = $State; Generation = 2 }, [pscustomobject]@{ Id = $script:otherId; Name = 'HSG-Test-Other'; State = 'Off'; Generation = 2 })
    $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path = $Source; ControllerType = 'SCSI'; ControllerNumber = 0; ControllerLocation = 0 }); $script:drives[$script:otherId.ToString()] = @()
    $script:vhdMap[$Source] = $null; $script:vhdTypes[$Source] = $SourceType; $script:vhdFormats[$Source] = $SourceFormat; $script:vhdSizes[$Source] = 1073741824L; $script:fileLengths[$Source] = 134217728L; [void]$script:existing.Add($Source)
    [void]$script:existing.Add('C:\Lab\Converted')
    return [pscustomobject]@{ path = $Source; destinationPath = $Destination; vhdType = $TargetType; switchToConverted = $Switch }
}
function Invoke-Convert($fixture) { return Invoke-WriteOperation 'ConvertVmDisk' $script:targetId.ToString() $fixture }
function Assert-ConvertRejected($fixture, [string]$code, [string]$why, [bool]$ExpectAttached = $true) {
    $caught = 'none'; try { $null = Invoke-Convert $fixture } catch { $caught = [string]$_ }
    $intact = @($script:drives[$script:targetId.ToString()] | Where-Object { [string]$_.Path -eq $script:convertSource }).Count -eq 1
    Assert-True ($caught.StartsWith($code + '|') -and $script:convertCalls.Count -eq 0 -and $script:removeDriveCalls.Count -eq 0 -and $script:addDriveCalls.Count -eq 0 -and ($intact -eq $ExpectAttached) -and -not [IO.File]::Exists($script:ConversionJournalOverride)) ($why + ' [caught=' + $caught + '; convert=' + $script:convertCalls.Count + '; remove=' + $script:removeDriveCalls.Count + '; add=' + $script:addDriveCalls.Count + ']')
}
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; $result = Invoke-Convert $f
Assert-True ($result.sourceDiskPath -eq $src -and $result.newDiskPath -eq $dst -and $result.targetVhdType -eq 'Dynamic' -and $result.targetVhdFormat -eq 'VHDX' -and $result.sourceFileBytes -eq 134217728L -and $result.destinationFileBytes -eq 104857600L -and $result.virtualSizeBytes -eq 1073741824L -and $result.switchedToConverted -eq $true -and $result.originalRetained -eq $true) 'Conversion result accounting or retained-original flags are wrong'
Assert-True ($script:convertCalls.Count -eq 1 -and $script:convertCalls[0].SourceDetached -and $script:convertCalls[0].Path -eq $src -and $script:convertCalls[0].DestinationPath -eq $dst -and $script:convertCalls[0].VHDType -eq 'Dynamic') 'Convert-VHD was not called once on detached source with the typed target'
Assert-True ($script:removeDriveCalls.Count -eq 1 -and $script:removeDriveCalls[0].Path -eq $src -and $script:addDriveCalls.Count -eq 1 -and $script:addDriveCalls[0].Path -eq $dst -and $script:addDriveCalls[0].ControllerType -eq 'SCSI' -and $script:addDriveCalls[0].ControllerNumber -eq 0 -and $script:addDriveCalls[0].ControllerLocation -eq 0) 'Conversion did not detach source and reattach new disk at the recorded controller slot'
$active = @($script:drives[$script:targetId.ToString()]); Assert-True ($active.Count -eq 1 -and $active[0].Path -eq $dst -and $script:existing.Contains($src) -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride) -and $script:firmwareCalls.Count -eq 0) 'Successful switch must retain source and new file, leave only new disk attached, and clear the journal'
Assert-True ([string]$result.message -like '*原磁盘完整保留*' -and [string]$result.message -like '*先启动验证*') 'Success message must disclose retained original and recommend boot verification'
Write-Output 'PASS mocked conversion: Off standalone VHD fixed -> new VHDX dynamic; journal precedes detach; Convert-VHD runs only detached; new disk verified and reattached at original slot; source and new files retained'
$f = New-ConvertFixture -Source 'C:\Lab\HSG-Test-Modern.vhdx' -SourceFormat 'VHDX' -SourceType 'Dynamic' -Destination 'C:\Lab\Converted\HSG-Test-Legacy.vhd' -TargetType 'Fixed'; $src = $script:convertSource; $dst = $f.destinationPath; $result = Invoke-Convert $f
Assert-True ($result.targetVhdType -eq 'Fixed' -and $result.targetVhdFormat -eq 'VHD' -and $result.destinationFileBytes -eq 1073741824L -and $result.virtualSizeBytes -eq 1073741824L -and $script:convertCalls[0].VHDType -eq 'Fixed' -and $result.switchedToConverted -eq $true -and $script:existing.Contains($src) -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0) 'VHDX dynamic -> legacy VHD fixed conversion accounting or files are wrong'
Write-Output 'PASS mocked conversion: VHDX dynamic -> new legacy fixed VHD is validated with matching capacity and actual target size'
$f = New-ConvertFixture -Switch $false; $src = $script:convertSource; $dst = $f.destinationPath; $result = Invoke-Convert $f
$active = @($script:drives[$script:targetId.ToString()]); Assert-True ($result.switchedToConverted -eq $false -and $result.originalRetained -eq $true -and $active.Count -eq 1 -and $active[0].Path -eq $src -and $script:existing.Contains($dst) -and $script:existing.Contains($src) -and $script:convertCalls.Count -eq 1 -and @($script:addDriveCalls | Where-Object { $_.Path -eq $src }).Count -eq 1 -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride)) 'Convert-only mode must restore original attachment and keep validated copy as an independent file'
Assert-True ([string]$result.message -like '*仍由虚拟机使用*') 'Convert-only result must state the VM stays on the original disk'
Write-Output 'PASS mocked conversion: convert-only restores the original disk at its slot and reports the new file as an independent validated copy'
$f = New-ConvertFixture -State 'Running'; Assert-ConvertRejected $f 'INVALID_STATE' 'Running VM reached conversion'
$f = New-ConvertFixture; $script:snapshots[$script:targetId.ToString()] = @([pscustomobject]@{ Name = 'Checkpoint' }); Assert-ConvertRejected $f 'INVALID_STATE' 'VM with checkpoints reached conversion'
$f = New-ConvertFixture; $script:drives[$script:targetId.ToString()] = @(); Assert-ConvertRejected $f 'VM_NOT_FOUND' 'Disk not attached to selected VM was converted' $false
$f = New-ConvertFixture; $f.destinationPath = $script:convertSource; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Same source and destination path was accepted'
$f = New-ConvertFixture; [void]$script:existing.Add($f.destinationPath); Assert-ConvertRejected $f 'RESOURCE_BUSY' 'Existing destination was accepted'
$f = New-ConvertFixture -Source 'C:\Lab\HSG-Test-Modern.vhdx' -SourceFormat 'VHDX' -SourceType 'Dynamic' -Destination 'C:\Lab\Converted\same.vhdx' -TargetType 'Dynamic'; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Identical format and type were accepted'
$f = New-ConvertFixture; $script:vhdTypes[$script:convertSource] = 'Differencing'; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Differencing source was accepted'
$f = New-ConvertFixture; $script:vhdMap[$script:convertSource] = 'C:\Lab\HSG-Test-Base.vhd'; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Source with parent path was accepted'
$f = New-ConvertFixture; $script:vhdFormats[$script:convertSource] = 'VHDX'; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Extension and Get-VHD format mismatch was accepted'
$f = New-ConvertFixture; [void]$script:existing.Remove($script:convertSource); Assert-ConvertRejected $f 'PATH_INVALID' 'Missing source was accepted'
$f = New-ConvertFixture; [void]$script:reparse.Add($script:convertSource); Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Reparse-point source was accepted'
$f = New-ConvertFixture; [void]$script:existing.Remove('C:\Lab\Converted'); Assert-ConvertRejected $f 'PATH_INVALID' 'Missing destination parent was accepted'
$f = New-ConvertFixture; $script:drives[$script:otherId.ToString()] = @([pscustomobject]@{ Path = $script:convertSource; ControllerType = 'SCSI'; ControllerNumber = 0; ControllerLocation = 1 }); Assert-ConvertRejected $f 'RESOURCE_BUSY' 'Disk shared with another VM was converted'
$f = New-ConvertFixture; $f.vhdType = 'Differencing'; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Arbitrary target type was accepted by host'
$f = New-ConvertFixture -Source 'C:\Lab\HSG-Test-Modern.vhdx' -SourceFormat 'VHDX' -SourceType 'Dynamic' -Destination 'C:\Lab\Converted\too-large.vhd' -TargetType 'Fixed'; $script:vhdSizes[$script:convertSource] = [long]2041 * 1073741824L; Assert-ConvertRejected $f 'VALIDATION_FAILED' 'Legacy VHD target above 2040 GB was accepted'
$f = New-ConvertFixture; [IO.File]::WriteAllText($script:ConversionJournalOverride, 'pending marker'); $caught = 'none'; try { $null = Invoke-Convert $f } catch { $caught = [string]$_ }; Assert-True ($caught.StartsWith('RESOURCE_BUSY|') -and $script:convertCalls.Count -eq 0 -and $script:removeDriveCalls.Count -eq 0 -and [IO.File]::Exists($script:ConversionJournalOverride)) 'Existing recovery marker did not block a second conversion'; [IO.File]::Delete($script:ConversionJournalOverride)
Write-Output 'PASS mocked conversion preflight: rejects Running/checkpoints/unattached/same-path/existing-target/no-op/differencing/parent/mismatch/missing/reparse/no-parent/shared/invalid-type/legacy-over-capacity/pending-journal before any detach or Convert-VHD'
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; $script:convertMode = 'throw'; $caught = 'none'; try { $null = Invoke-Convert $f } catch { $caught = [string]$_ }
$active = @($script:drives[$script:targetId.ToString()]); Assert-True ($caught.StartsWith('CONVERSION_FAILED|') -and $caught.Contains('已重新挂回原磁盘') -and $caught.Contains($dst) -and $caught.Contains('未删除') -and $active.Count -eq 1 -and $active[0].Path -eq $src -and $script:existing.Contains($src) -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride)) ('Convert-VHD failure must restore source, preserve possible partial target, never delete, and clear journal [caught=' + $caught + ']')
Write-Output 'PASS mocked conversion failure: Convert-VHD exception rolls back original at same slot, leaves partial target untouched, reports both honestly, and clears journal'
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; $script:convertActualType = 'Fixed'; $caught = 'none'; try { $null = Invoke-Convert $f } catch { $caught = [string]$_ }; $active = @($script:drives[$script:targetId.ToString()])
Assert-True ($caught.StartsWith('CONVERSION_VERIFY_FAILED|') -and $caught.Contains('请勿直接使用')) ('Verification failure code or warning wrong [caught=' + $caught + ']'); Assert-True ($active.Count -eq 1 -and $active[0].Path -eq $src -and $script:existing.Contains($dst) -and $script:existing.Contains($src) -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride)) 'Verification failure did not roll back original or deleted the produced file'
Write-Output 'PASS mocked conversion failure: wrong resulting type is detected after Convert-VHD, new file is not attached or deleted, original is restored'
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; $script:attachFailPath = $dst; $caught = 'none'; try { $null = Invoke-Convert $f } catch { $caught = [string]$_ }; $active = @($script:drives[$script:targetId.ToString()])
Assert-True ($caught.StartsWith('CONVERSION_ATTACH_FAILED|') -and $caught.Contains('已恢复虚拟机使用原磁盘') -and $active.Count -eq 1 -and $active[0].Path -eq $src -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride)) ('Attach failure did not restore original or preserve new file [caught=' + $caught + ']')
Write-Output 'PASS mocked conversion failure: failure to attach converted disk restores original and keeps the converted file for inspection'
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; $script:bootBadPath = $dst; $caught = 'none'; try { $null = Invoke-Convert $f } catch { $caught = [string]$_ }; $active = @($script:drives[$script:targetId.ToString()])
Assert-True ($caught.StartsWith('CONVERSION_ATTACH_FAILED|') -and $caught.Contains('启动顺序') -and $active.Count -eq 1 -and $active[0].Path -eq $src -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride)) ('Boot-order verification failure did not roll back to original [caught=' + $caught + ']')
Write-Output 'PASS mocked conversion failure: unexpected firmware signature after attaching new disk triggers rollback to original and its verified boot order'
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; $script:attachFailPath = $dst; $script:addFailPath = $src; $caught = 'none'; try { $null = Invoke-Convert $f } catch { $caught = [string]$_ }; $active = @($script:drives[$script:targetId.ToString()])
Assert-True ($caught.StartsWith('CONVERSION_RECOVERY_REQUIRED|') -and $caught.Contains($src) -and $caught.Contains($dst) -and $caught.Contains('恢复记录已保留') -and $active.Count -eq 0 -and [IO.File]::Exists($script:ConversionJournalOverride) -and $script:existing.Contains($src) -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0) ('Double failure must leave durable journal, attached config empty, both files intact [caught=' + $caught + ']')
$script:attachFailPath = $null; $script:addFailPath = $null; Invoke-PendingConversionRecovery; $notice = $script:ConversionRecoveryStatus; $recovered = @($script:drives[$script:targetId.ToString()])
Assert-True ($notice.status -eq 'recovered' -and $notice.vmId -eq $script:targetId -and $notice.sourcePath -eq $src -and $notice.destinationPath -eq $dst -and $notice.destinationExists -eq $true -and $recovered.Count -eq 1 -and $recovered[0].Path -eq $src -and -not [IO.File]::Exists($script:ConversionJournalOverride) -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0) ('Startup recovery did not restore original and clear journal [status=' + [string]$notice.status + '; drives=' + $recovered.Count + '; message=' + [string]$notice.message + ']')
Assert-True ([string]$notice.message -like '*原磁盘重新挂回*' -and [string]$notice.message -like '*仍保留*') 'Recovered notice must state original restored and target preserved'
Write-Output 'PASS mocked conversion recovery: after both attach and rollback fail, durable journal remains; simulated restart reattaches original at recorded slot, preserves destination file, clears marker, and reports recovered'
$f = New-ConvertFixture; $src = $script:convertSource; $dst = $f.destinationPath; [void]$script:existing.Add($dst); $script:vhdMap[$dst] = $null; $script:vhdFormats[$dst] = 'VHDX'; $script:vhdTypes[$dst] = 'Dynamic'; $script:vhdSizes[$dst] = 1073741824L; $script:fileLengths[$dst] = 104857600L
$script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path = $dst; ControllerType = 'SCSI'; ControllerNumber = 0; ControllerLocation = 0 }); $sig = @(Get-VmBootSignatures ([pscustomobject]@{ Id = $script:targetId; Name = 'HSG-Test-Convert'; State = 'Off'; Generation = 2 }))
$j = [pscustomobject]@{ version = 1; vmId = [string]$script:targetId; vmName = 'HSG-Test-Convert'; sourcePath = $src; destinationPath = $dst; targetVhdType = 'Dynamic'; targetVhdFormat = 'VHDX'; switchToConverted = $true; controllerType = 'SCSI'; controllerNumber = 0; controllerLocation = 0; bootSignatures = @($sig); startedAt = [DateTimeOffset]::UtcNow.ToString('o'); stage = 'converted' }; Write-ConversionJournal $script:ConversionJournalOverride $j; Invoke-PendingConversionRecovery; $notice = $script:ConversionRecoveryStatus; $restored = @($script:drives[$script:targetId.ToString()])
Assert-True ($notice.status -eq 'recovered' -and $restored.Count -eq 1 -and $restored[0].Path -eq $src -and $script:existing.Contains($dst) -and $script:removedFiles.Count -eq 0 -and -not [IO.File]::Exists($script:ConversionJournalOverride)) ('Recovery from interrupted post-attach stage did not detach new disk and restore original without deleting target [status=' + [string]$notice.status + '; drives=' + @($restored).Count + ']')
Write-Output 'PASS mocked conversion recovery: interrupted after new disk attach removes only the new attachment, restores original, keeps new file and clears marker'
$f = New-ConvertFixture; $dst = $f.destinationPath; [void]$script:existing.Add($dst); $script:drives[$script:targetId.ToString()] = @([pscustomobject]@{ Path = $dst; ControllerType = 'SCSI'; ControllerNumber = 0; ControllerLocation = 0 }); $j = [pscustomobject]@{ version = 1; vmId = [string]$script:targetId; vmName = 'HSG-Test-Convert'; sourcePath = $script:convertSource; destinationPath = $dst; targetVhdType = 'Dynamic'; targetVhdFormat = 'VHDX'; switchToConverted = $true; controllerType = 'SCSI'; controllerNumber = 0; controllerLocation = 0; bootSignatures = @('Drive|EFI Hard Drive|SCSI 0:0'); startedAt = [DateTimeOffset]::UtcNow.ToString('o'); stage = 'completed' }; Write-ConversionJournal $script:ConversionJournalOverride $j; Invoke-PendingConversionRecovery; $notice = $script:ConversionRecoveryStatus; $kept = @($script:drives[$script:targetId.ToString()])
Assert-True ($notice.status -eq 'cleared' -and $kept.Count -eq 1 -and $kept[0].Path -eq $dst -and -not [IO.File]::Exists($script:ConversionJournalOverride) -and $script:removeDriveCalls.Count -eq 0 -and $script:accessErrors -eq $null) 'Completed journal cleanup must not roll back a completed switch'
Write-Output 'PASS mocked conversion recovery: completed-stage marker is cleared without changing the successfully switched disk'
$f = New-ConvertFixture; $script:allVms[0].State = 'Running'; $script:drives[$script:targetId.ToString()] = @(); $j = [pscustomobject]@{ version = 1; vmId = [string]$script:targetId; vmName = 'HSG-Test-Convert'; sourcePath = $script:convertSource; destinationPath = $f.destinationPath; targetVhdType = 'Dynamic'; targetVhdFormat = 'VHDX'; switchToConverted = $true; controllerType = 'SCSI'; controllerNumber = 0; controllerLocation = 0; bootSignatures = @('Drive|EFI Hard Drive|SCSI 0:0'); startedAt = [DateTimeOffset]::UtcNow.ToString('o'); stage = 'sourceDetached' }; Write-ConversionJournal $script:ConversionJournalOverride $j; Invoke-PendingConversionRecovery; $notice = $script:ConversionRecoveryStatus
Assert-True ($notice.status -eq 'pending' -and $notice.message -like '*要求关机*' -and [IO.File]::Exists($script:ConversionJournalOverride) -and $script:addDriveCalls.Count -eq 0 -and @($script:drives[$script:targetId.ToString()]).Count -eq 0) 'Recovery must not modify a running VM or discard its journal'
$script:allVms[0].State = 'Off'; Invoke-PendingConversionRecovery; $notice = $script:ConversionRecoveryStatus; Assert-True ($notice.status -eq 'recovered' -and @($script:drives[$script:targetId.ToString()])[0].Path -eq $script:convertSource -and -not [IO.File]::Exists($script:ConversionJournalOverride)) 'Pending recovery did not succeed once VM was Off'
Write-Output 'PASS mocked conversion recovery: non-Off VM is left untouched with pending status and journal intact; recovery succeeds after it is Off'
$f = New-ConvertFixture; [IO.File]::WriteAllText($script:ConversionJournalOverride, '{not-json'); Invoke-PendingConversionRecovery; $notice = $script:ConversionRecoveryStatus; Assert-True ($notice.status -eq 'error' -and $notice.message -like '*不可读*' -and [IO.File]::Exists($script:ConversionJournalOverride) -and $script:addDriveCalls.Count -eq 0 -and $script:removeDriveCalls.Count -eq 0 -and @($script:drives[$script:targetId.ToString()])[0].Path -eq $script:convertSource) 'Corrupt journal must fail closed without modifying VM or deleting evidence'
Write-Output 'PASS mocked conversion recovery: corrupt journal reports error and leaves VM configuration and marker untouched'
if ([IO.Directory]::Exists($journalRoot)) { [IO.Directory]::Delete($journalRoot, $true) }
