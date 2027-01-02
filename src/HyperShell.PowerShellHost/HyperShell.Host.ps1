#requires -Version 5.1
param()
$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
$WarningPreference = 'SilentlyContinue'
$VerbosePreference = 'SilentlyContinue'
$ConfirmPreference = 'None'
$utf8 = New-Object System.Text.UTF8Encoding($false)
[Console]::InputEncoding = $utf8
[Console]::OutputEncoding = $utf8

function Write-Frame($value) {
    $json = $value | ConvertTo-Json -Depth 14 -Compress
    [Console]::Out.WriteLine($json)
    [Console]::Out.Flush()
}
function FailOp([string]$code, [string]$message) { throw ($code + '|' + $message) }
function GetArg($argsObj, [string]$name, $default = $null) {
    if ($null -eq $argsObj) { return $default }
    $p = $argsObj.PSObject.Properties[$name]
    if ($null -eq $p) { return $default }
    return $p.Value
}
function State-String($vm) {
    $s = [string]$vm.State
    switch ($s) {
        'Off' { return 'Off' } 'Running' { return 'Running' } 'Paused' { return 'Paused' } 'Saved' { return 'Saved' }
        'Starting' { return 'Starting' } 'Stopping' { return 'Stopping' } 'Saving' { return 'Saving' }
        'SavedCritical' { return 'SavedCritical' } 'PausedCritical' { return 'PausedCritical' }
        default { return 'Other' }
    }
}
function Get-TargetVm([string]$vmId) {
    $guid = [guid]::Empty
    if (-not [guid]::TryParse($vmId, [ref]$guid)) { FailOp 'VALIDATION_FAILED' '虚拟机 ID 无效' }
    try { $vm = Get-VM -Id $guid -ErrorAction Stop } catch { throw }
    if ($null -eq $vm) { FailOp 'VM_NOT_FOUND' '找不到该虚拟机，可能已被删除或尚未刷新' }
    return $vm
}
function Assert-Off($vm) { if ((State-String $vm) -ne 'Off') { FailOp 'INVALID_STATE' ('请先将虚拟机置于已关机状态；当前状态：' + [string]$vm.State) } }
function Test-HeartbeatService($svc) { return ($null -ne $svc) -and (([string]$svc.Id -ieq '84eaae65-2f2e-45f5-9bb5-0e857dc8eb47') -or ([string]$svc.Name -ieq 'Heartbeat')) }
function Get-HeartbeatService($vm) {
    $services = @(); try { $services = @(Get-VMIntegrationService -VM $vm -ErrorAction Stop) } catch { return $null }
    $svc = @($services | Where-Object { Test-HeartbeatService $_ } | Select-Object -First 1)
    if ($svc.Count -eq 0) { return $null }; return $svc[0]
}
function Get-IntegrationStatusText($svc) {
    if ($null -eq $svc) { return $null }; $status = [string]$svc.PrimaryStatusDescription
    if ([string]::IsNullOrWhiteSpace($status)) { $status = [string]$svc.PrimaryOperationalStatus }
    if ([string]::IsNullOrWhiteSpace($status)) { return $null }; return $status.Trim()
}
function Get-BootLabel($entry, [int]$index) {
    $desc = ([string]$entry.Description).Trim(); if ([string]::IsNullOrWhiteSpace($desc)) { $desc = [string]$entry.BootType }
    $detail = ''
    if (-not [string]::IsNullOrWhiteSpace([string]$entry.FirmwarePath)) { $detail = ([string]$entry.FirmwarePath).Trim() }
    elseif ($null -ne $entry.Device) { $dn = ([string]$entry.Device.Name).Trim(); if (-not [string]::IsNullOrWhiteSpace($dn) -and $dn -ne $desc) { $detail = $dn } }
    $label = $desc; if (-not [string]::IsNullOrWhiteSpace($detail)) { $label = $label + ' · ' + $detail }
    if ($label.Length -gt 190) { $label = $label.Substring(0, 190) }
    return ($label + ' 〔' + [string]($index + 1) + '〕')
}
function Add-OwnerKey($owners, [string]$key, [string]$vmKey) {
    if ([string]::IsNullOrWhiteSpace($key)) { return }; $g = [guid]::Empty; if ([guid]::TryParse($key, [ref]$g)) { $owners[$g.ToString('N')] = $vmKey }
}
function Find-MetricVm([string]$instance, [string]$kind, $owners, $running) {
    $m = [regex]::Match($instance, '[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}')
    if ($m.Success) { $g = ([guid]::Parse($m.Value)).ToString('N'); if ($owners.ContainsKey($g)) { return $owners[$g] } }
    $best = $null
    foreach ($vm in $running) {
        $vmName = [string]$vm.Name; $matched = $false
        if ($kind -eq 'cpu') { $prefix = ($instance -split ':')[0]; $matched = ($vmName -ieq $prefix) } else { $matched = $instance.StartsWith($vmName + '_', [StringComparison]::OrdinalIgnoreCase) }
        if ($matched -and ($null -eq $best -or $vmName.Length -gt ([string]$best.Name).Length)) { $best = $vm }
    }
    if ($null -ne $best) { return ([guid]$best.Id).ToString('N') }; return $null
}
function Convert-VmSummary($vm) {
    $assigned = 0L; if ($null -ne $vm.MemoryAssigned) { $assigned = [long]$vm.MemoryAssigned }
    $demand = 0L; if ($null -ne $vm.MemoryDemand) { $demand = [long]$vm.MemoryDemand }
    $uptime = ''; if ($null -ne $vm.Uptime) { $uptime = ([timespan]$vm.Uptime).ToString() }
    $heartbeat = $null
    if ((State-String $vm) -eq 'Running') {
        $hb = Get-HeartbeatService $vm; if ($null -ne $hb) { $heartbeat = Get-IntegrationStatusText $hb }
    }
    return @{
        id = [guid]$vm.Id; name = [string]$vm.Name; state = (State-String $vm); rawState = [string]$vm.State; generation = [int]$vm.Generation;
        memoryAssignedBytes = $assigned; memoryDemandBytes = $demand; processorCount = [int]$vm.ProcessorCount; uptime = $uptime;
        notes = [string]$vm.Notes; status = [string]$vm.Status; heartbeat = $heartbeat
    }
}
function Convert-Snapshot($snap, [guid]$vmId) {
    $created = ''; if ($null -ne $snap.CreationTime) { $created = ([datetime]$snap.CreationTime).ToString('o') }
    $parent = $null; try { if ($null -ne $snap.ParentSnapshotId -and [guid]$snap.ParentSnapshotId -ne [guid]::Empty) { $parent = [string]$snap.ParentSnapshotId } } catch { }
    return @{ id = [guid]$snap.Id; vmId = $vmId; name = [string]$snap.Name; snapshotType = [string]$snap.SnapshotType; createdAt = $created; parentId = $parent; notes = [string]$snap.Notes }
}
function Get-ExportConfig([string]$folder) {
    if (-not (Test-Path -LiteralPath $folder -PathType Container)) { FailOp 'PATH_INVALID' '导出目录不存在' }
    $cfg = Get-ChildItem -LiteralPath $folder -Recurse -File -Filter '*.vmcx' -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($null -eq $cfg) { FailOp 'PATH_INVALID' '目录下找不到 Hyper-V 导出配置（.vmcx）' }
    return $cfg.FullName
}

function Invoke-ReadOperation([string]$op, [string]$vmId, $a) {
    switch ($op) {
        'ListVms' { $vms = @(Get-VM -ErrorAction Stop | Sort-Object Name | ForEach-Object { Convert-VmSummary $_ }); return @{ vms = $vms } }
        'GetVmDetail' {
            $vm = Get-TargetVm $vmId; $sum = Convert-VmSummary $vm
            $mem = Get-VMMemory -VM $vm -ErrorAction Stop
            $adapters = @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop | ForEach-Object { @{ id = [string]$_.Name; name = [string]$_.Name; switchName = [string]$_.SwitchName; macAddress = [string]$_.MacAddress; connected = (-not [string]::IsNullOrEmpty([string]$_.SwitchName)); isLegacy = [bool]$_.IsLegacy } })
            $disks = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop | ForEach-Object {
                $diskPath = [string]$_.Path; $vhdFormat = ''; $vhdType = ''; $virtualSize = $null; $fileSize = $null
                if (-not [string]::IsNullOrWhiteSpace($diskPath)) {
                    try { $diskInfo = Get-VHD -Path $diskPath -ErrorAction Stop; if ($null -ne $diskInfo) { $vhdFormat = [string]$diskInfo.VhdFormat; $vhdType = [string]$diskInfo.VhdType; if ($null -ne $diskInfo.Size) { $virtualSize = [long]$diskInfo.Size } } } catch { }
                    try { if (Test-Path -LiteralPath $diskPath -PathType Leaf) { $fileSize = [long](Get-Item -LiteralPath $diskPath -Force -ErrorAction Stop).Length } } catch { }
                }
                @{ path = $diskPath; controllerType = [string]$_.ControllerType; controllerNumber = [int]$_.ControllerNumber; controllerLocation = [int]$_.ControllerLocation; vhdFormat = $vhdFormat; vhdType = $vhdType; virtualSizeBytes = $virtualSize; fileSizeBytes = $fileSize }
            })
            $dvds = @(Get-VMDvdDrive -VM $vm -ErrorAction Stop | ForEach-Object { @{ controllerType = [string]$_.ControllerType; controllerNumber = [int]$_.ControllerNumber; controllerLocation = [int]$_.ControllerLocation; path = $(if ([string]::IsNullOrEmpty([string]$_.Path)) { $null } else { [string]$_.Path }) } })
            $ints = @(Get-VMIntegrationService -VM $vm -ErrorAction Stop | ForEach-Object { $svcStatus = [string]$_.PrimaryOperationalStatus; $hbSvc = Test-HeartbeatService $_; @{ name = $(if ($hbSvc) { 'Heartbeat' } else { [string]$_.Name }); enabled = [bool]$_.Enabled; running = (([bool]$_.Enabled) -and (-not [string]::IsNullOrWhiteSpace($svcStatus)) -and ($svcStatus -notin @('Disabled','NoContact','LostCommunication','CommunicationTimedOut','CommunicationFailed'))); healthy = ($svcStatus -eq 'Ok') } })
            $boot = @(); try { if ([int]$vm.Generation -eq 2) { $fw = Get-VMFirmware -VM $vm -ErrorAction Stop; $bootEntries = @($fw.BootOrder); for ($bi = 0; $bi -lt $bootEntries.Count; $bi++) { $boot += (Get-BootLabel $bootEntries[$bi] $bi) } } else { $bios = Get-VMBios -VM $vm -ErrorAction Stop; $boot = @($bios.StartupOrder | ForEach-Object { [string]$_ }) } } catch { $boot = @() }
            return @{ id = $sum.id; name = $sum.name; state = $sum.state; rawState = $sum.rawState; generation = $sum.generation; memoryAssignedBytes = $sum.memoryAssignedBytes; memoryDemandBytes = $sum.memoryDemandBytes; processorCount = $sum.processorCount; uptime = $sum.uptime; notes = $sum.notes; status = $sum.status; heartbeat = $sum.heartbeat; hostName = [Environment]::MachineName; version = [string]$vm.Version; processorDescription = ('Hyper-V 虚拟处理器 · ' + [string]$vm.ProcessorCount + ' vCPU'); memory = @{ dynamicEnabled = [bool]$mem.DynamicMemoryEnabled; startupBytes = [long]$mem.Startup; minimumBytes = [long]$mem.Minimum; maximumBytes = [long]$mem.Maximum; assignedBytes = [long]$sum.memoryAssignedBytes; demandBytes = [long]$sum.memoryDemandBytes; bufferPercent = [int]$mem.Buffer }; adapters = $adapters; disks = $disks; dvds = $dvds; integrationServices = $ints; bootOrder = $boot }
        }
        'GetHostInfo' {
            $h = Get-VMHost -ErrorAction Stop; $vms = @(Get-VM -ErrorAction Stop); $os = Get-CimInstance -ClassName Win32_OperatingSystem -ErrorAction SilentlyContinue
            $total = 0L; $avail = 0L; if ($null -ne $os) { $total = [long]$os.TotalVisibleMemorySize * 1024L; $avail = [long]$os.FreePhysicalMemory * 1024L }
            $ver = $null; try { if ($null -ne $h.ProductVersion) { $ver = [string]$h.ProductVersion } } catch { }; if ([string]::IsNullOrEmpty($ver)) { try { $ver = [string]$h.Version } catch { } }
            $hc = [int]$h.LogicalProcessorCount; if ($hc -le 0) { $hc = [Environment]::ProcessorCount }
            return @{ hostName = [string]$h.ComputerName; hyperVVersion = $ver; logicalProcessorCount = $hc; totalMemoryBytes = $total; availableMemoryBytes = $avail; totalVms = $vms.Count; runningVms = @($vms | Where-Object { (State-String $_) -eq 'Running' }).Count; pausedVms = @($vms | Where-Object { (State-String $_) -in @('Paused','PausedCritical') }).Count; savedVms = @($vms | Where-Object { (State-String $_) -in @('Saved','SavedCritical') }).Count; offVms = @($vms | Where-Object { (State-String $_) -eq 'Off' }).Count; virtualMachinePath = [string]$h.VirtualMachinePath; virtualHardDiskPath = [string]$h.VirtualHardDiskPath; enhancedSessionModeEnabled = [bool]$h.EnableEnhancedSessionMode }
        }
        'ListSnapshots' { $vm = Get-TargetVm $vmId; $snaps = @(Get-VMSnapshot -VM $vm -ErrorAction Stop | ForEach-Object { Convert-Snapshot $_ ([guid]$vm.Id) }); return @{ snapshots = $snaps } }
        'ListSwitches' {
            $allAdapters = @(); try { $allAdapters = @(Get-VMNetworkAdapter -All -ErrorAction Stop) } catch { }
            $list = @(Get-VMSwitch -ErrorAction Stop | Sort-Object Name | ForEach-Object { $swName = [string]$_.Name; $count = @($allAdapters | Where-Object { [string]$_.SwitchName -eq $swName -and (-not [bool]$_.IsManagementOs) }).Count; @{ id = [guid]$_.Id; name = $swName; switchType = [string]$_.SwitchType; notes = [string]$_.Notes; netAdapterInterfaceDescription = $(if ([string]::IsNullOrEmpty([string]$_.NetAdapterInterfaceDescription)) { $null } else { [string]$_.NetAdapterInterfaceDescription }); allowManagementOS = [bool]$_.AllowManagementOS; connectedVmCount = $count } }); return @{ switches = $list }
        }
        'GetMetrics' { return Invoke-Metrics }
        'GetVmUsbForwarding' { $vm = Get-TargetVm $vmId; return Get-UsbForwardingStatus $vm }
        'GetVmFileLocations' { $vm = Get-TargetVm $vmId; return Get-VmFileLocations $vm }
        'GetDiskConversionRecovery' { if ($null -eq $script:ConversionRecoveryStatus) { return @{ status = 'none'; message = '' } }; return $script:ConversionRecoveryStatus }
        default { FailOp 'VALIDATION_FAILED' ('未知只读操作：' + $op) }
    }
}
function Invoke-Metrics {
    $all = @(Get-VM -ErrorAction Stop)
    $running = @($all | Where-Object { (State-String $_) -eq 'Running' })
    $nowText = [DateTimeOffset]::Now.ToString('o', [Globalization.CultureInfo]::InvariantCulture)
    $acc = @{}; $owners = @{}
    foreach ($vm in $running) {
        $id = ([guid]$vm.Id).ToString('N'); $acc[$id] = @{ cpu = $null; read = $null; write = $null; net = $null }; $owners[$id] = $id
        try { foreach ($na in @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop)) { Add-OwnerKey $owners ([string]$na.Id) $id; Add-OwnerKey $owners ([string]$na.AdapterId) $id } } catch { }
        try { foreach ($hd in @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop)) { Add-OwnerKey $owners ([string]$hd.Id) $id } } catch { }
    }
    $counterPaths = @('\Hyper-V Hypervisor Virtual Processor(*)\% Guest Run Time','\Hyper-V Virtual Storage Device(*)\Read Bytes/sec','\Hyper-V Virtual Storage Device(*)\Write Bytes/sec','\Hyper-V Virtual Network Adapter(*)\Bytes/sec')
    $samples = @()
    try { $counterErrors = $null; $ctr = Get-Counter -Counter $counterPaths -SampleInterval 1 -MaxSamples 1 -ErrorAction SilentlyContinue -ErrorVariable counterErrors; $samples = @($ctr | Where-Object { $null -ne $_ } | ForEach-Object { $_.CounterSamples }) } catch { $samples = @() }
    foreach ($s in $samples) {
        try {
            if ($null -eq $s -or [int]$s.Status -ne 0) { continue }
            $inst = [string]$s.InstanceName; if ([string]::IsNullOrEmpty($inst)) { continue }
            $pathText = ([string]$s.Path).ToLowerInvariant(); $value = [double]$s.CookedValue; if ([double]::IsNaN($value) -or [double]::IsInfinity($value)) { continue }
            $kind = ''
            if ($pathText -match 'hypervisor virtual processor') { $kind = 'cpu' }
            elseif ($pathText -notmatch 'virtual storage device' -and $pathText -notmatch 'virtual network adapter') { continue }
            $target = Find-MetricVm $inst $kind $owners $running; if ($null -eq $target -or -not $acc.ContainsKey($target)) { continue }
            if ($kind -eq 'cpu') { if ($null -eq $acc[$target].cpu) { $acc[$target].cpu = 0.0 }; $acc[$target].cpu += $value }
            elseif ($pathText -match 'virtual storage device') { if ($pathText -match 'read bytes/sec') { if ($null -eq $acc[$target].read) { $acc[$target].read = 0.0 }; $acc[$target].read += $value } elseif ($pathText -match 'write bytes/sec') { if ($null -eq $acc[$target].write) { $acc[$target].write = 0.0 }; $acc[$target].write += $value } }
            elseif ($pathText -match 'virtual network adapter') { if ($null -eq $acc[$target].net) { $acc[$target].net = 0.0 }; $acc[$target].net += $value }
        } catch { }
    }
    $result = @()
    foreach ($vm in $running) {
        $id = ([guid]$vm.Id).ToString('N'); $x = $acc[$id]; $hb = $null
        $svc = Get-HeartbeatService $vm; if ($null -ne $svc) { $hb = Get-IntegrationStatusText $svc }
        $cpu = $null; if ($null -ne $x.cpu) { $denom = [Math]::Max(1, [int]$vm.ProcessorCount); $cpu = [Math]::Round(($x.cpu / $denom), 1); if ($cpu -lt 0) { $cpu = 0.0 } }
        $assigned = 0L; if ($null -ne $vm.MemoryAssigned) { $assigned = [long]$vm.MemoryAssigned }; $demand = 0L; if ($null -ne $vm.MemoryDemand) { $demand = [long]$vm.MemoryDemand }
        $result += @{ vmId = [guid]$vm.Id; sample = @{ timestamp = $nowText; cpuPercent = $cpu; assignedMemoryBytes = $assigned; demandMemoryBytes = $demand; diskReadBytesPerSec = $x.read; diskWriteBytesPerSec = $x.write; networkBytesPerSec = $x.net; heartbeat = $hb } }
    }
    return @{ samples = $result }
}
function Get-VmFileLocations($vm) {
    $wmi = @(Get-CimInstance -Namespace 'root/virtualization/v2' -ClassName Msvm_VirtualSystemSettingData -ErrorAction Stop | Where-Object { [string]$_.VirtualSystemType -eq 'Microsoft:Hyper-V:System:Realized' -and [string]$_.ConfigurationID -ieq ([guid]$vm.Id).ToString('D') })
    if ($wmi.Count -ne 1) { FailOp 'FILE_LOCATION_UNAVAILABLE' 'Hyper-V WMI 没有返回唯一的虚拟机配置记录，无法确定文件位置。' }
    $dataRoot = [string]$wmi[0].ConfigurationDataRoot; $configFile = [string]$wmi[0].ConfigurationFile
    if ([string]::IsNullOrWhiteSpace($dataRoot) -or [string]::IsNullOrWhiteSpace($configFile)) { FailOp 'FILE_LOCATION_UNAVAILABLE' 'Hyper-V 没有返回完整的配置文件路径。' }
    try { $rootFull = [IO.Path]::GetFullPath($dataRoot); if ([IO.Path]::IsPathRooted($configFile)) { $configFull = [IO.Path]::GetFullPath($configFile) } else { $configFull = [IO.Path]::GetFullPath((Join-Path $rootFull $configFile)) } } catch { FailOp 'FILE_LOCATION_UNAVAILABLE' ('无法解析虚拟机配置文件路径：' + $_.Exception.Message) }
    if (-not (Test-Path -LiteralPath $configFull -PathType Leaf)) { FailOp 'FILE_LOCATION_UNAVAILABLE' ('配置文件不存在或当前无法读取：' + $configFull) }
    $diskPaths = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop | Where-Object { $null -ne $_.Path -and -not [string]::IsNullOrWhiteSpace([string]$_.Path) } | ForEach-Object { [string]$_.Path })
    $snapshotCount = @(Get-VMSnapshot -VM $vm -ErrorAction Stop).Count
    return @{ vmId = [guid]$vm.Id; name = [string]$vm.Name; storageRoot = $rootFull; configurationPath = $configFull; configurationDirectory = [IO.Path]::GetDirectoryName($configFull); diskPaths = [string[]]$diskPaths; snapshotCount = $snapshotCount }
}
function Get-MoveProtectedDiskPaths($movingId) {
    $protected = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
    try {
        $others = @(Get-VM -ErrorAction Stop | Where-Object { [guid]$_.Id -ne [guid]$movingId })
        foreach ($other in $others) {
            foreach ($d in @(Get-VMHardDiskDrive -VM $other -ErrorAction Stop)) { if ($null -ne $d.Path -and -not [string]::IsNullOrWhiteSpace([string]$d.Path)) { [void]$protected.Add([IO.Path]::GetFullPath([string]$d.Path)) } }
            foreach ($snap in @(Get-VMSnapshot -VM $other -ErrorAction Stop)) { foreach ($sd in @($snap.HardDrives)) { if ($null -ne $sd -and $null -ne $sd.Path -and -not [string]::IsNullOrWhiteSpace([string]$sd.Path)) { [void]$protected.Add([IO.Path]::GetFullPath([string]$sd.Path)) } } }
        }
    } catch { FailOp 'RESOURCE_BUSY' ('无法可靠检查其他虚拟机及其检查点的磁盘引用，为避免破坏共享磁盘未执行移动：' + $_.Exception.Message) }
    return ,$protected
}
function Assert-MoveVhdChain([string]$leaf, $protected) {
    $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase); $current = $leaf; $depth = 0
    while (-not [string]::IsNullOrWhiteSpace($current)) {
        $full = [IO.Path]::GetFullPath($current)
        if (-not $seen.Add($full)) { FailOp 'VALIDATION_FAILED' ('虚拟硬盘父链存在循环：' + $full) }
        if ($protected.Contains($full)) { FailOp 'RESOURCE_BUSY' ('磁盘或其父盘同时被其他虚拟机引用，拒绝移动共享文件：' + $full) }
        if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { FailOp 'PATH_INVALID' ('虚拟硬盘或其父盘不存在：' + $full) }
        $item = Get-Item -LiteralPath $full -Force -ErrorAction Stop; if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { FailOp 'VALIDATION_FAILED' ('不支持移动重解析点/符号链接硬盘：' + $full) }
        try { $info = Get-VHD -Path $full -ErrorAction Stop } catch { FailOp 'PATH_INVALID' ('无法读取虚拟硬盘链信息：' + $full + '；' + $_.Exception.Message) }
        if ($null -eq $info -or [string]::IsNullOrWhiteSpace([string]$info.ParentPath)) { break }
        $depth++; if ($depth -gt 64) { FailOp 'VALIDATION_FAILED' '虚拟硬盘父链超过 64 层，拒绝移动。' }; $current = [string]$info.ParentPath
    }
}
function Invoke-MoveVmStorage($vm, $a) {
    Assert-Off $vm
    if (@(Get-VMSnapshot -VM $vm -ErrorAction Stop).Count -gt 0) { FailOp 'INVALID_STATE' '移动虚拟机文件要求它没有检查点。请先在主界面处理检查点，或使用导出/克隆。' }
    $destInput = [string](GetArg $a 'destinationPath')
    if ([string]::IsNullOrWhiteSpace($destInput) -or $destInput -ne $destInput.Trim() -or $destInput -notmatch '^[A-Za-z]:[\\/]' -or $destInput -match '[\x00-\x1f"<>|?*]') { FailOp 'VALIDATION_FAILED' '目标目录必须是完整的本机绝对路径，不含通配符、非法字符或首尾空白。' }
    if (@($destInput.Split([char[]]@('\','/')) | Where-Object { $_ -eq '..' -or $_ -eq '.' }).Count -gt 0) { FailOp 'VALIDATION_FAILED' '目标目录不能包含 . 或 .. 路径段。' }
    try { $final = [IO.Path]::GetFullPath($destInput); if ($final.Length -gt 3) { $final = $final.TrimEnd('\','/') } } catch { FailOp 'PATH_INVALID' ('目标路径无法解析：' + $_.Exception.Message) }
    $finalRoot = [IO.Path]::GetPathRoot($final); if ([string]::IsNullOrWhiteSpace($finalRoot) -or $final -ieq $finalRoot.TrimEnd('\','/')) { FailOp 'VALIDATION_FAILED' '目标不能是盘符根目录，请选择一个专用的虚拟机文件夹。' }
    $invalidChars = [IO.Path]::GetInvalidFileNameChars()
    foreach ($segment in @($final.Substring($finalRoot.Length).Split('\'))) {
        if ([string]::IsNullOrWhiteSpace($segment) -or $segment -ne $segment.Trim() -or $segment.EndsWith('.') -or $segment.Length -gt 100 -or $segment.IndexOfAny($invalidChars) -ge 0 -or $segment -match '(?i)^(CON|PRN|AUX|NUL|COM[1-9]|LPT[1-9])(\.|$)') { FailOp 'VALIDATION_FAILED' ('目标路径包含无效、过长或保留的目录名：' + $segment) }
    }
    $targetParent = [IO.Path]::GetDirectoryName($final)
    if ([string]::IsNullOrWhiteSpace($targetParent) -or -not (Test-Path -LiteralPath $targetParent -PathType Container)) { FailOp 'PATH_INVALID' ('目标所在的父目录不存在，请先创建上级目录或选择已有文件夹：' + $targetParent) }
    if (Test-Path -LiteralPath $final) {
        if (-not (Test-Path -LiteralPath $final -PathType Container)) { FailOp 'RESOURCE_BUSY' ('目标路径已存在且不是文件夹，拒绝覆盖：' + $final) }
        try { $targetItem = Get-Item -LiteralPath $final -Force -ErrorAction Stop } catch { FailOp 'PATH_INVALID' ('无法读取目标文件夹：' + $final + '；' + $_.Exception.Message) }
        if ($null -eq $targetItem -or -not $targetItem.PSIsContainer) { FailOp 'RESOURCE_BUSY' ('目标路径已存在且不是文件夹，拒绝覆盖：' + $final) }
        if (($targetItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { FailOp 'VALIDATION_FAILED' ('目标文件夹是重解析点或符号链接，不支持迁移到该位置：' + $final) }
        $existingEntries = @(); try { $existingEntries = @(Get-ChildItem -LiteralPath $final -Force -ErrorAction Stop) } catch { FailOp 'PATH_INVALID' ('无法确认目标文件夹是否为空：' + $final + '；' + $_.Exception.Message) }
        if ($existingEntries.Count -gt 0) { FailOp 'RESOURCE_BUSY' ('目标文件夹已存在且不为空，拒绝合并或覆盖：' + $final) }
    }
    $oldRoot = [IO.Path]::GetFullPath([string]$vm.Path); if ($oldRoot.Length -gt 3) { $oldRoot = $oldRoot.TrimEnd('\','/') }
    if ($final -ieq $oldRoot) { FailOp 'VALIDATION_FAILED' '目标目录与当前虚拟机位置相同，无需移动。' }
    $oldPrefix = $oldRoot.TrimEnd('\','/') + '\'
    if ($final.StartsWith($oldPrefix, [StringComparison]::OrdinalIgnoreCase)) {
        if (-not [string]::Equals($targetParent, $oldRoot, [StringComparison]::OrdinalIgnoreCase)) { FailOp 'PATH_INVALID' ('目标位于当前虚拟机存储根目录内部时，只能是该根目录的直接子文件夹；此目标层级过深：' + $final) }
    }
    $drives = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop | Where-Object { $null -ne $_.Path -and -not [string]::IsNullOrWhiteSpace([string]$_.Path) })
    $protected = Get-MoveProtectedDiskPaths $vm.Id
    foreach ($d in $drives) { $raw = [string]$d.Path; if ($raw -notmatch '^[A-Za-z]:[\\/]' -or $raw.StartsWith('\\')) { FailOp 'VALIDATION_FAILED' ('含不支持移动的直通盘或非本地盘路径：' + $raw) }; $leaf = [IO.Path]::GetFullPath($raw); if ([IO.Path]::GetExtension($leaf).ToLowerInvariant() -notin @('.vhd','.vhdx')) { FailOp 'VALIDATION_FAILED' ('只支持移动本地 .vhd/.vhdx 虚拟硬盘：' + $leaf) }; Assert-MoveVhdChain $leaf $protected }
    $beforeDrives = @($drives | ForEach-Object { [string]$_.Path })
    try { Move-VMStorage -VM $vm -DestinationStoragePath $final -ErrorAction Stop | Out-Null } catch {
        $reason = $_.Exception.Message; $current = $null; try { $current = Get-VM -Id $vm.Id -ErrorAction Stop | Select-Object -First 1 } catch { }
        if ($null -ne $current) { FailOp 'MOVE_INCOMPLETE' ('Hyper-V 未确认移动成功，可能仍在原位置或已部分变更。当前注册位置：' + [string]$current.Path + '；原因：' + $reason + '。应用不会自动删除、回滚或重试覆盖，请先检查新旧目录再决定如何恢复。') }
        FailOp 'MOVE_INCOMPLETE' ('Hyper-V 返回错误，且无法重新读取虚拟机当前注册位置，请勿直接重试或删除文件，先用 Hyper-V 管理器核对。原因：' + $reason)
    }
    $after = @(Get-VM -Id $vm.Id -ErrorAction Stop); if ($after.Count -ne 1) { FailOp 'MOVE_UNCONFIRMED' ('Move-VMStorage 已返回，但无法唯一确认虚拟机注册；原磁盘：' + ($beforeDrives -join '；') + '。请核对目标目录。') }
    $afterVm = $after[0]; $afterRoot = [IO.Path]::GetFullPath([string]$afterVm.Path); if ($afterRoot.Length -gt 3) { $afterRoot = $afterRoot.TrimEnd('\','/') }
    if ($afterRoot -ine $final) { FailOp 'MOVE_UNCONFIRMED' ('Move-VMStorage 已返回，但注册位置不是预期目标。当前注册位置：' + $afterRoot + '；预期：' + $final + '。请用资源管理器核对，不要直接重试。') }
    $afterDisks = @(); foreach ($ad in @(Get-VMHardDiskDrive -VM $afterVm -ErrorAction Stop)) { $diskPath = [IO.Path]::GetFullPath([string]$ad.Path); if (-not $diskPath.StartsWith($final + '\', [StringComparison]::OrdinalIgnoreCase) -or -not (Test-Path -LiteralPath $diskPath -PathType Leaf)) { FailOp 'MOVE_UNCONFIRMED' ('Move-VMStorage 已返回，但硬盘未全部位于新位置或文件缺失：' + $diskPath + '。请核对新旧目录。') }; $afterDisks += $diskPath }
    return @{ message = ('虚拟机文件已由 Hyper-V 移动到 ' + $final + '。配置和虚拟硬盘已使用新路径，原位置不再由该虚拟机使用；未移动 ISO/检查点，也未手动删除任何源文件。'); vmId = [guid]$vm.Id; movedTo = $final; movedDisks = [string[]]$afterDisks }
}
function Assert-CompactDiskUnreferenced([string]$targetPath, [guid]$ownerId, [string]$purpose = '回收') {
    $targetFull = [IO.Path]::GetFullPath($targetPath)
    try {
        $others = @(Get-VM -ErrorAction Stop | Where-Object { [guid]$_.Id -ne $ownerId })
        foreach ($other in $others) {
            $paths = New-Object 'System.Collections.Generic.List[string]'
            foreach ($d in @(Get-VMHardDiskDrive -VM $other -ErrorAction Stop)) { if ($null -ne $d.Path -and -not [string]::IsNullOrWhiteSpace([string]$d.Path)) { $paths.Add([string]$d.Path) } }
            foreach ($snap in @(Get-VMSnapshot -VM $other -ErrorAction Stop)) { foreach ($sd in @($snap.HardDrives)) { if ($null -ne $sd -and $null -ne $sd.Path -and -not [string]::IsNullOrWhiteSpace([string]$sd.Path)) { $paths.Add([string]$sd.Path) } } }
            foreach ($raw in $paths) {
                $current = [IO.Path]::GetFullPath($raw); $depth = 0; $seen = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
                while (-not [string]::IsNullOrWhiteSpace($current)) {
                    if (-not $seen.Add($current)) { FailOp 'RESOURCE_BUSY' ('其他虚拟机的虚拟硬盘父链存在循环，无法确认目标盘未被依赖：' + $current) }
                    if ([string]::Equals($current, $targetFull, [StringComparison]::OrdinalIgnoreCase)) { FailOp 'RESOURCE_BUSY' ('磁盘仍被其他虚拟机或其检查点直接或作为父盘引用，拒绝' + $purpose + '：' + $targetFull + '；引用方：' + [string]$other.Name) }
                    if (-not (Test-Path -LiteralPath $current -PathType Leaf)) { FailOp 'RESOURCE_BUSY' ('其他虚拟机的虚拟硬盘或其父盘不存在，无法确认目标盘未被依赖：' + $current) }
                    $info = Get-VHD -Path $current -ErrorAction Stop; if ($null -eq $info) { FailOp 'RESOURCE_BUSY' ('Hyper-V 没有返回其他虚拟机的虚拟硬盘信息，无法确认目标盘未被依赖：' + $current) }
                    $depth++; if ($depth -gt 64) { FailOp 'RESOURCE_BUSY' ('其他虚拟机的虚拟硬盘父链超过 64 层，无法确认目标盘未被依赖：' + $raw) }
                    $parent = [string]$info.ParentPath; if ([string]::IsNullOrWhiteSpace($parent)) { break }; $current = [IO.Path]::GetFullPath($parent)
                }
            }
        }
    } catch {
        $reason = [string]$_.Exception.Message; if ($reason.StartsWith('RESOURCE_BUSY|')) { throw }; FailOp 'RESOURCE_BUSY' ('无法可靠检查其他虚拟机及其检查点的磁盘依赖，未执行' + $purpose + '：' + $reason)
    }
}
function Invoke-ReclaimVmDiskSpace($vm, $a) {
    Assert-Off $vm
    $requested = [string](GetArg $a 'path'); if ([string]::IsNullOrWhiteSpace($requested)) { FailOp 'VALIDATION_FAILED' '缺少要回收空间的动态 VHDX 路径。' }
    try { $full = [IO.Path]::GetFullPath($requested) } catch { FailOp 'PATH_INVALID' ('无法解析虚拟磁盘路径：' + $_.Exception.Message) }
    if ([IO.Path]::GetExtension($full) -ine '.vhdx') { FailOp 'VALIDATION_FAILED' '回收空间仅支持动态扩展 VHDX（.vhdx）。' }
    $drives = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop); $attached = @($drives | Where-Object { $null -ne $_.Path -and -not [string]::IsNullOrWhiteSpace([string]$_.Path) -and [string]::Equals([IO.Path]::GetFullPath([string]$_.Path), $full, [StringComparison]::OrdinalIgnoreCase) })
    if ($attached.Count -eq 0) { FailOp 'VM_NOT_FOUND' '该路径不是当前虚拟机挂载的磁盘，未执行空间回收。请刷新设置页后重试。' }
    if ($attached.Count -gt 1) { FailOp 'RESOURCE_BUSY' '该磁盘在虚拟机中有多个挂载项，配置异常，未执行空间回收。' }
    if (@(Get-VMSnapshot -VM $vm -ErrorAction Stop).Count -gt 0) { FailOp 'INVALID_STATE' '回收空间要求虚拟机没有检查点。请先在主界面合并或删除检查点，再关机重试。' }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { FailOp 'PATH_INVALID' ('虚拟硬盘文件不存在或不可访问：' + $full) }
    $item = Get-Item -LiteralPath $full -Force -ErrorAction Stop; if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { FailOp 'VALIDATION_FAILED' ('不支持回收位于符号链接、联接点或其他重解析点的虚拟硬盘：' + $full) }
    try { $info = Get-VHD -Path $full -ErrorAction Stop } catch { FailOp 'PATH_INVALID' ('无法读取虚拟硬盘格式与类型，未执行空间回收：' + $_.Exception.Message) }
    if ($null -eq $info) { FailOp 'PATH_INVALID' 'Hyper-V 没有返回虚拟硬盘信息，未执行空间回收。' }
    $vhdFormat = [string]$info.VhdFormat; $vhdType = [string]$info.VhdType
    if ($vhdFormat -ine 'VHDX') { FailOp 'VALIDATION_FAILED' ('回收空间仅支持 VHDX 格式；当前格式：' + $vhdFormat) }
    if ($vhdType -ine 'Dynamic') {
        if ($vhdType -ieq 'Fixed') { FailOp 'VALIDATION_FAILED' '固定大小 VHDX 已占用完整容量，没有可按需回收的宿主文件空间。回收空间仅适用于动态扩展 VHDX。' }
        FailOp 'VALIDATION_FAILED' ('仅支持独立的动态扩展 VHDX；当前磁盘类型：' + $vhdType + '。差异盘或带父盘的磁盘请先处理检查点。')
    }
    if (-not [string]::IsNullOrWhiteSpace([string]$info.ParentPath)) { FailOp 'VALIDATION_FAILED' '该动态 VHDX 仍关联父盘，未执行空间回收。' }
    Assert-CompactDiskUnreferenced $full ([guid]$vm.Id)
    $before = [long]$item.Length; $mounted = $false; $failure = $null
    try {
        try { Mount-VHD -Path $full -ReadOnly -ErrorAction Stop | Out-Null; $mounted = $true } catch { $failure = @{ code = 'COMPACT_MOUNT_FAILED'; message = ('无法以只读方式挂载动态 VHDX，未执行压缩：' + $_.Exception.Message) } }
        if ($null -eq $failure) { try { Optimize-VHD -Path $full -Mode Full -ErrorAction Stop | Out-Null } catch { $failure = @{ code = 'COMPACT_FAILED'; message = ('Hyper-V 未能完成空间回收，虚拟磁盘仍保持原来的最大容量。没有删除或格式化任何磁盘：' + $_.Exception.Message) } } }
    } finally {
        if ($mounted) {
            try { Dismount-VHD -Path $full -ErrorAction Stop | Out-Null } catch { $reason = $_.Exception.Message; if ($null -eq $failure) { $failure = @{ code = 'COMPACT_UNMOUNT_FAILED'; message = ('Optimize-VHD 已返回，但只读挂载未能卸载，无法确认最终状态。请先在 Hyper-V 或磁盘管理中检查该 VHDX 是否仍处于挂载状态：' + $reason) } } else { $failure.message = $failure.message + '；另外，只读挂载卸载失败：' + $reason + '。请检查该 VHDX 是否仍挂载。' } }
        }
    }
    if ($null -ne $failure) { FailOp ([string]$failure.code) ([string]$failure.message) }
    try { $afterItem = Get-Item -LiteralPath $full -Force -ErrorAction Stop; $after = [long]$afterItem.Length } catch { FailOp 'COMPACT_UNCONFIRMED' ('Optimize-VHD 已返回并已请求卸载，但无法重新读取宿主文件大小，请刷新页面核对：' + $_.Exception.Message) }
    $freed = [long]($before - $after); if ($freed -lt 0) { $freed = 0L }
    if ($freed -gt 0) { $summary = ('宿主文件由 ' + [string]$before + ' 字节缩小到 ' + [string]$after + ' 字节，释放 ' + [string]$freed + ' 字节。') } else { $summary = ('Hyper-V 已完成压缩，但宿主文件大小没有减少（' + [string]$after + ' 字节）。空闲块可能尚未由来宾系统丢弃或清零，文件仍可正常使用。') }
    return @{ message = ('已对“' + [string]$vm.Name + '”完成动态 VHDX 的离线空间回收。' + $summary + '虚拟机保持关机，磁盘最大容量未改变。'); vmId = [guid]$vm.Id; diskPath = $full; beforeBytes = $before; afterBytes = $after; freedBytes = $freed }
}
function Get-ConversionJournalPath {
    if (-not [string]::IsNullOrWhiteSpace([string]$script:ConversionJournalOverride)) { return [string]$script:ConversionJournalOverride }
    if ([string]::IsNullOrWhiteSpace($env:ProgramData)) { FailOp 'PATH_INVALID' '无法确定 ProgramData，不能安全写入磁盘转换恢复记录。' }
    return (Join-Path $env:ProgramData 'HyperShellGui\pending-disk-conversion.json')
}
function Read-ConversionJournal([string]$path) {
    $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8); if ([string]::IsNullOrWhiteSpace($raw)) { throw '恢复记录为空' }
    $j = $raw | ConvertFrom-Json; if ($null -eq $j -or [int]$j.version -ne 1) { throw '恢复记录版本不支持' }
    $vid = [guid]::Empty; if (-not [guid]::TryParse([string]$j.vmId, [ref]$vid) -or $vid -eq [guid]::Empty) { throw '恢复记录缺少有效的虚拟机 GUID' }
    $src = [string]$j.sourcePath; $dst = [string]$j.destinationPath; if ([string]::IsNullOrWhiteSpace($src) -or [string]::IsNullOrWhiteSpace($dst)) { throw '恢复记录缺少源或目标路径' }
    $ct = [string]$j.controllerType; if ($ct -notin @('IDE','SCSI')) { throw '恢复记录缺少有效的控制器类型' }
    $null = [int]$j.controllerNumber; $null = [int]$j.controllerLocation
    return $j
}
function Write-ConversionJournal([string]$path, $journal) {
    $dir = [IO.Path]::GetDirectoryName($path); [void][IO.Directory]::CreateDirectory($dir)
    $temp = $path + '.tmp-' + [guid]::NewGuid().ToString('N'); $encoding = New-Object System.Text.UTF8Encoding($false)
    try {
        [IO.File]::WriteAllText($temp, ($journal | ConvertTo-Json -Depth 8), $encoding)
        if ([IO.File]::Exists($path)) { $backup = $path + '.bak-' + [guid]::NewGuid().ToString('N'); [IO.File]::Replace($temp, $path, $backup); if ([IO.File]::Exists($backup)) { [IO.File]::Delete($backup) } } else { [IO.File]::Move($temp, $path) }
    } catch { try { if ([IO.File]::Exists($temp)) { [IO.File]::Delete($temp) } } catch { }; throw }
}
function Remove-ConversionJournal([string]$path) { try { if ([IO.File]::Exists($path)) { [IO.File]::Delete($path) }; return (-not [IO.File]::Exists($path)) } catch { return $false } }
function Complete-ConversionJournal([string]$path, $journal) {
    $journal.stage = 'completed'
    try { Write-ConversionJournal $path $journal } catch { }
    return (Remove-ConversionJournal $path)
}
function Get-VmBootSignatures($vm) {
    $out = @()
    if ([int]$vm.Generation -eq 2) {
        $fw = Get-VMFirmware -VM $vm -ErrorAction Stop; if ($null -eq $fw) { throw 'Hyper-V 未返回固件信息' }
        foreach ($entry in @($fw.BootOrder)) { $detail = ([string]$entry.FirmwarePath).Trim(); if ([string]::IsNullOrWhiteSpace($detail) -and $null -ne $entry.Device) { $detail = ([string]$entry.Device.Name).Trim() }; $out += ([string]$entry.BootType + '|' + ([string]$entry.Description).Trim() + '|' + $detail) }
    } else {
        $bios = Get-VMBios -VM $vm -ErrorAction Stop; if ($null -eq $bios) { throw 'Hyper-V 未返回 BIOS 信息' }; $out = @($bios.StartupOrder | ForEach-Object { [string]$_ })
    }
    return @($out)
}
function Restore-VmBootOrder($vm, [string[]]$expected = @()) {
    $wanted = @($expected | Where-Object { -not [string]::IsNullOrWhiteSpace([string]$_) }); if ($wanted.Count -eq 0) { return $true }
    if ([int]$vm.Generation -eq 2) {
        $fw = Get-VMFirmware -VM $vm -ErrorAction Stop; $current = @($fw.BootOrder); if ($current.Count -ne $wanted.Count) { return $false }
        $ordered = New-Object 'System.Collections.Generic.List[object]'; $used = New-Object 'System.Collections.Generic.HashSet[int]'
        foreach ($want in $wanted) { $found = -1; for ($i = 0; $i -lt $current.Count; $i++) { if ($used.Contains($i)) { continue }; $e = $current[$i]; $detail = ([string]$e.FirmwarePath).Trim(); if ([string]::IsNullOrWhiteSpace($detail) -and $null -ne $e.Device) { $detail = ([string]$e.Device.Name).Trim() }; $sig = ([string]$e.BootType + '|' + ([string]$e.Description).Trim() + '|' + $detail); if ([string]::Equals($sig, $want, [StringComparison]::OrdinalIgnoreCase)) { $found = $i; break } }; if ($found -lt 0) { return $false }; [void]$used.Add($found); $ordered.Add($current[$found]) }
        $before = @(); foreach ($e in $current) { $detail = ([string]$e.FirmwarePath).Trim(); if ([string]::IsNullOrWhiteSpace($detail) -and $null -ne $e.Device) { $detail = ([string]$e.Device.Name).Trim() }; $before += ([string]$e.BootType + '|' + ([string]$e.Description).Trim() + '|' + $detail) }
        if (($before -join '||') -ne ($wanted -join '||')) { Set-VMFirmware -VMFirmware $fw -BootOrder $ordered.ToArray() -ErrorAction Stop }
        $actual = @(Get-VmBootSignatures $vm); return (($actual -join '||') -eq ($wanted -join '||'))
    }
    $bios = Get-VMBios -VM $vm -ErrorAction Stop; $actual = @($bios.StartupOrder | ForEach-Object { [string]$_ }); if (($actual -join '||') -eq ($wanted -join '||')) { return $true }
    $sameItems = ($actual.Count -eq $wanted.Count -and @($wanted | Where-Object { $_ -notin $actual }).Count -eq 0); if (-not $sameItems) { return $false }
    Set-VMBios -VM $vm -StartupOrder $wanted -ErrorAction Stop; $check = @((Get-VMBios -VM $vm -ErrorAction Stop).StartupOrder | ForEach-Object { [string]$_ }); return (($check -join '||') -eq ($wanted -join '||'))
}
function Add-ConversionDiskAttachment($vm, [string]$path, [string]$controllerType, [int]$controllerNumber, [int]$controllerLocation) {
    $full = [IO.Path]::GetFullPath($path); $drives = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop)
    $occupied = @($drives | Where-Object { [string]$_.ControllerType -ieq $controllerType -and [int]$_.ControllerNumber -eq $controllerNumber -and [int]$_.ControllerLocation -eq $controllerLocation }); if ($occupied.Count -gt 0) { throw ('控制器位置 ' + $controllerType + ' ' + [string]$controllerNumber + ':' + [string]$controllerLocation + ' 已被占用') }
    Add-VMHardDiskDrive -VM $vm -Path $full -ControllerType $controllerType -ControllerNumber $controllerNumber -ControllerLocation $controllerLocation -ErrorAction Stop | Out-Null
    $after = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop); $match = @($after | Where-Object { $null -ne $_.Path -and [string]::Equals([IO.Path]::GetFullPath([string]$_.Path), $full, [StringComparison]::OrdinalIgnoreCase) -and [string]$_.ControllerType -ieq $controllerType -and [int]$_.ControllerNumber -eq $controllerNumber -and [int]$_.ControllerLocation -eq $controllerLocation }); if ($match.Count -ne 1) { throw '挂载命令已返回，但未能确认磁盘位于原控制器位置' }
}
function Restore-ConversionSourceDisk($journal) {
    try {
        $vid = [guid]$journal.vmId; $vm = @(Get-VM -Id $vid -ErrorAction Stop) | Select-Object -First 1; if ($null -eq $vm) { return @{ ok = $false; reason = '找不到原虚拟机' } }
        if ((State-String $vm) -ne 'Off') { return @{ ok = $false; reason = ('虚拟机状态为 ' + [string]$vm.State + '，自动恢复要求关机') } }
        $source = [IO.Path]::GetFullPath([string]$journal.sourcePath); $dest = [IO.Path]::GetFullPath([string]$journal.destinationPath); $ct = [string]$journal.controllerType; $cn = [int]$journal.controllerNumber; $cl = [int]$journal.controllerLocation
        $drives = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop); $created = @($drives | Where-Object { $null -ne $_.Path -and [string]::Equals([IO.Path]::GetFullPath([string]$_.Path), $dest, [StringComparison]::OrdinalIgnoreCase) })
        foreach ($d in $created) { Remove-VMHardDiskDrive -VMHardDiskDrive $d -Confirm:$false -ErrorAction Stop }
        $drives = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop); $original = @($drives | Where-Object { $null -ne $_.Path -and [string]::Equals([IO.Path]::GetFullPath([string]$_.Path), $source, [StringComparison]::OrdinalIgnoreCase) })
        if ($original.Count -eq 0) { Add-ConversionDiskAttachment $vm $source $ct $cn $cl } elseif ($original.Count -gt 1) { return @{ ok = $false; reason = '原磁盘在虚拟机配置中出现多个挂载项' } }
        $vm = @(Get-VM -Id $vid -ErrorAction Stop) | Select-Object -First 1; if ($null -eq $vm) { return @{ ok = $false; reason = '恢复后找不到原虚拟机' } }
        if (-not (Restore-VmBootOrder $vm @($journal.bootSignatures))) { return @{ ok = $false; reason = '原磁盘已挂载，但启动顺序无法恢复为转换前的记录' } }
        return @{ ok = $true; reason = '' }
    } catch { return @{ ok = $false; reason = $_.Exception.Message } }
}
function Invoke-PendingConversionRecovery {
    $script:ConversionRecoveryStatus = @{ status = 'none'; message = '' }
    $path = ''; try { $path = Get-ConversionJournalPath } catch { $script:ConversionRecoveryStatus = @{ status = 'error'; message = $_.Exception.Message }; return }
    if (-not [IO.File]::Exists($path)) { return }
    $j = $null; try { $j = Read-ConversionJournal $path } catch { $script:ConversionRecoveryStatus = @{ status = 'error'; message = ('磁盘转换恢复记录不可读，未自动更改任何磁盘挂载：' + $_.Exception.Message); journalPath = $path }; return }
    $dest = [IO.Path]::GetFullPath([string]$j.destinationPath); $destExists = [bool](Test-Path -LiteralPath $dest -PathType Leaf); $base = @{ vmId = [guid]$j.vmId; vmName = [string]$j.vmName; sourcePath = [IO.Path]::GetFullPath([string]$j.sourcePath); destinationPath = $dest; destinationExists = $destExists }
    if ([string]$j.stage -eq 'completed') { if (Remove-ConversionJournal $path) { $base.status = 'cleared'; $base.message = '上一次磁盘转换在结束前已确认完成；已清理遗留的恢复记录，没有更改虚拟机挂载。' } else { $base.status = 'error'; $base.message = ('转换已完成，但遗留恢复记录无法删除：' + $path) }; $script:ConversionRecoveryStatus = $base; return }
    $result = Restore-ConversionSourceDisk $j
    if ([bool]$result.ok) {
        if (Remove-ConversionJournal $path) { $base.status = 'recovered'; $base.message = ('检测到上次磁盘转换未正常结束。已将原磁盘重新挂回记录中的控制器位置，并恢复了启动顺序；转换可能产生的目标文件' + $(if ($destExists) { '仍保留在 ' + $dest } else { '不存在' }) + '。请启动验证原虚拟机后再决定如何处理目标文件。') } else { $base.status = 'error'; $base.message = ('原磁盘已恢复挂载，但恢复记录无法删除，请保留该记录：' + $path) }
    } else { $base.status = $(if ([string]$result.reason -like '*要求关机*') { 'pending' } else { 'error' }); $base.message = ('检测到未完成或中断的磁盘转换，自动恢复原磁盘失败：' + [string]$result.reason + '。恢复记录和磁盘文件均未删除；请关机后核对虚拟机磁盘，或咨询恢复记录中的原路径与控制器位置。') }
    $script:ConversionRecoveryStatus = $base
}
function Invoke-ConvertVmDisk($vm, $a) {
    Assert-Off $vm
    $journalPath = Get-ConversionJournalPath
    if ([IO.File]::Exists($journalPath)) { FailOp 'RESOURCE_BUSY' '检测到尚未处理的磁盘转换恢复记录。请先重新启动应用以自动核对恢复，或检查故障磁盘后再操作；本次未更改任何内容。' }
    $requested = [string](GetArg $a 'path'); $requestedDest = [string](GetArg $a 'destinationPath'); $targetType = [string](GetArg $a 'vhdType'); $switch = [bool](GetArg $a 'switchToConverted')
    if ($targetType -notin @('Dynamic','Fixed')) { FailOp 'VALIDATION_FAILED' '目标类型必须是 Dynamic 或 Fixed。' }
    try { $full = [IO.Path]::GetFullPath($requested); $dest = [IO.Path]::GetFullPath($requestedDest) } catch { FailOp 'PATH_INVALID' ('无法解析源或目标磁盘路径：' + $_.Exception.Message) }
    $sourceExt = [IO.Path]::GetExtension($full).ToLowerInvariant(); $destExt = [IO.Path]::GetExtension($dest).ToLowerInvariant(); if ($sourceExt -notin @('.vhd','.vhdx') -or $destExt -notin @('.vhd','.vhdx')) { FailOp 'VALIDATION_FAILED' '源磁盘和目标磁盘必须是 .vhd 或 .vhdx 文件。' }
    if ([string]::Equals($full, $dest, [StringComparison]::OrdinalIgnoreCase)) { FailOp 'VALIDATION_FAILED' '目标磁盘不能与源磁盘是同一个文件。转换只会写入新的目标文件。' }
    $drives = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop); $attached = @($drives | Where-Object { $null -ne $_.Path -and -not [string]::IsNullOrWhiteSpace([string]$_.Path) -and [string]::Equals([IO.Path]::GetFullPath([string]$_.Path), $full, [StringComparison]::OrdinalIgnoreCase) })
    if ($attached.Count -eq 0) { FailOp 'VM_NOT_FOUND' '该路径不是当前虚拟机挂载的磁盘。请刷新设置页后重试。' }; if ($attached.Count -gt 1) { FailOp 'RESOURCE_BUSY' '该磁盘在虚拟机中有多个挂载项，配置异常，未执行转换。' }
    $drive = $attached[0]; $ct = [string]$drive.ControllerType; if ($ct -notin @('IDE','SCSI')) { FailOp 'VALIDATION_FAILED' ('无法识别磁盘的控制器类型：' + $ct) }; $cn = [int]$drive.ControllerNumber; $cl = [int]$drive.ControllerLocation
    if (@(Get-VMSnapshot -VM $vm -ErrorAction Stop).Count -gt 0) { FailOp 'INVALID_STATE' '转换磁盘要求虚拟机没有检查点。请先合并或删除检查点，再关机重试。' }
    if ([IO.Directory]::Exists($dest) -or (Test-Path -LiteralPath $dest)) { FailOp 'RESOURCE_BUSY' ('目标路径已存在，不会覆盖：' + $dest) }
    $parent = [IO.Path]::GetDirectoryName($dest); if (-not (Test-Path -LiteralPath $parent -PathType Container)) { FailOp 'PATH_INVALID' ('目标磁盘所在目录不存在：' + $parent) }
    if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { FailOp 'PATH_INVALID' ('虚拟硬盘文件不存在或不可访问：' + $full) }
    $item = Get-Item -LiteralPath $full -Force -ErrorAction Stop; if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { FailOp 'VALIDATION_FAILED' '不支持转换位于符号链接、联接点或其他重解析点的虚拟硬盘。' }
    try { $info = Get-VHD -Path $full -ErrorAction Stop } catch { FailOp 'PATH_INVALID' ('无法读取源虚拟硬盘的格式与类型：' + $_.Exception.Message) }; if ($null -eq $info) { FailOp 'PATH_INVALID' 'Hyper-V 没有返回源虚拟硬盘信息。' }
    $format = [string]$info.VhdFormat; $type = [string]$info.VhdType; $expectedSourceFormat = $(if ($sourceExt -eq '.vhdx') { 'VHDX' } else { 'VHD' }); $targetFormat = $(if ($destExt -eq '.vhdx') { 'VHDX' } else { 'VHD' })
    if ($format -notin @('VHD','VHDX') -or $format -ine $expectedSourceFormat) { FailOp 'VALIDATION_FAILED' ('源文件扩展名与实际格式不一致或格式无法识别：扩展名 ' + $sourceExt + '，Hyper-V 报告 ' + $format) }
    if ($type -notin @('Fixed','Dynamic')) { FailOp 'VALIDATION_FAILED' ('仅支持独立的固定大小或动态扩展虚拟硬盘；当前类型：' + $type + '。差异盘请先处理检查点或父盘依赖。') }; if (-not [string]::IsNullOrWhiteSpace([string]$info.ParentPath)) { FailOp 'VALIDATION_FAILED' '源磁盘仍关联父盘，不能作为独立磁盘转换。' }
    if ($targetFormat -ieq $format -and $targetType -ieq $type) { FailOp 'VALIDATION_FAILED' ('目标格式和类型与源磁盘相同（' + $type + ' ' + $format + '），无需转换。') }
    $sourceSize = [long]$info.Size; if ($sourceSize -le 0) { FailOp 'PATH_INVALID' 'Hyper-V 没有返回源磁盘的有效虚拟容量，未执行转换。' }; if ($targetFormat -eq 'VHD' -and $sourceSize -gt [long]2040GB) { FailOp 'VALIDATION_FAILED' '旧式 VHD 的容量上限为 2040 GB，源磁盘容量超出该限制；请改用 VHDX。' }
    Assert-CompactDiskUnreferenced $full ([guid]$vm.Id) '转换'
    $before = [long]$item.Length; $required = $(if ($targetType -eq 'Fixed') { $sourceSize } else { $before }) + 64MB
    try { $volume = New-Object IO.DriveInfo ([IO.Path]::GetPathRoot($dest)); $available = [long]$volume.AvailableFreeSpace } catch { FailOp 'PATH_INVALID' ('无法读取目标卷的可用空间，未执行转换：' + $_.Exception.Message) }
    if ($available -lt $required) { FailOp 'INSUFFICIENT_SPACE' ('目标卷可用空间不足。' + $(if ($targetType -eq 'Fixed') { '固定大小目标' } else { '动态扩展目标（按源盘当前宿主大小加 64 MiB 预留估算）' }) + '至少需要 ' + [string]$required + ' 字节，可用 ' + [string]$available + ' 字节；未执行转换。') }
    try { $bootSignatures = @(Get-VmBootSignatures $vm) } catch { FailOp 'BACKEND_ERROR' ('无法读取启动顺序以保存恢复信息，未执行转换：' + $_.Exception.Message) }
    $journal = [pscustomobject]@{ version = 1; vmId = [string]$vm.Id; vmName = [string]$vm.Name; sourcePath = $full; destinationPath = $dest; targetVhdType = $targetType; targetVhdFormat = $targetFormat; switchToConverted = $switch; controllerType = $ct; controllerNumber = $cn; controllerLocation = $cl; bootSignatures = @($bootSignatures); startedAt = [DateTimeOffset]::UtcNow.ToString('o'); stage = 'prepared' }
    try { Write-ConversionJournal $journalPath $journal } catch { FailOp 'CONVERSION_JOURNAL_FAILED' ('无法写入磁盘转换恢复记录，未更改虚拟机：' + $_.Exception.Message) }
    try { Remove-VMHardDiskDrive -VMHardDiskDrive $drive -Confirm:$false -ErrorAction Stop } catch { $detachReason = $_.Exception.Message; [void](Remove-ConversionJournal $journalPath); FailOp 'CONVERSION_DETACH_FAILED' ('无法从虚拟机解除源磁盘挂载，没有开始转换：' + $detachReason) }
    $remaining = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop | Where-Object { $null -ne $_.Path -and [string]::Equals([IO.Path]::GetFullPath([string]$_.Path), $full, [StringComparison]::OrdinalIgnoreCase) }); if ($remaining.Count -gt 0) { $back = Restore-ConversionSourceDisk $journal; [void](Remove-ConversionJournal $journalPath); FailOp 'CONVERSION_DETACH_UNCONFIRMED' ('解除挂载后仍检测到源磁盘，转换未开始。' + $(if ($back.ok) { '已核对原磁盘仍在位。' } else { '恢复核对失败：' + [string]$back.reason })) }
    try { $journal.stage = 'sourceDetached'; Write-ConversionJournal $journalPath $journal } catch { $markReason = $_.Exception.Message; $back = Restore-ConversionSourceDisk $journal; if ($back.ok) { [void](Remove-ConversionJournal $journalPath); FailOp 'CONVERSION_FAILED' ('在转换开始前更新恢复记录失败，已重新挂回原磁盘且未生成目标文件：' + $markReason) }; FailOp 'CONVERSION_RECOVERY_REQUIRED' ('已解除原磁盘挂载，但更新恢复记录失败且自动挂回失败；未开始转换。原盘：' + $full + '；控制器：' + $ct + ' ' + [string]$cn + ':' + [string]$cl + '；原因：' + $markReason + '；挂回失败：' + [string]$back.reason) }
    $convertFailure = $null
    try { Convert-VHD -Path $full -DestinationPath $dest -VHDType $targetType -ErrorAction Stop | Out-Null } catch { $convertFailure = $_.Exception.Message }
    if ($null -ne $convertFailure) {
        $back = Restore-ConversionSourceDisk $journal; $leftover = [bool](Test-Path -LiteralPath $dest -PathType Leaf)
        if ($back.ok) { [void](Remove-ConversionJournal $journalPath); FailOp 'CONVERSION_FAILED' ('Convert-VHD 未能完成转换，已重新挂回原磁盘，虚拟机配置已恢复。原因：' + $convertFailure + $(if ($leftover) { '；目标位置留有本次未完成的产物（未删除，不应直接挂载）：' + $dest } else { '；没有保留可用的新磁盘。' })) }
        FailOp 'CONVERSION_FAILED_RECOVERY_REQUIRED' ('Convert-VHD 未能完成转换，且自动挂回原磁盘失败。请勿删除原盘；原盘：' + $full + '；目标：' + $dest + '；控制器位置：' + $ct + ' ' + [string]$cn + ':' + [string]$cl + '；转换错误：' + $convertFailure + '；挂回失败：' + [string]$back.reason + '。恢复记录已保留。')
    }
    $after = 0L; $verifyFailure = $null
    try { if (-not (Test-Path -LiteralPath $dest -PathType Leaf)) { throw '目标文件不存在' }; $newItem = Get-Item -LiteralPath $dest -Force -ErrorAction Stop; if (($newItem.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { throw '目标被识别为重解析点' }; $after = [long]$newItem.Length; $newInfo = Get-VHD -Path $dest -ErrorAction Stop; if ($null -eq $newInfo) { throw 'Hyper-V 没有返回新磁盘信息' }; if ([string]$newInfo.VhdFormat -ine $targetFormat) { throw ('格式不符，期望 ' + $targetFormat + '，实际 ' + [string]$newInfo.VhdFormat) }; if ([string]$newInfo.VhdType -ine $targetType) { throw ('类型不符，期望 ' + $targetType + '，实际 ' + [string]$newInfo.VhdType) }; if (-not [string]::IsNullOrWhiteSpace([string]$newInfo.ParentPath)) { throw '新磁盘意外关联了父盘' }; if ([long]$newInfo.Size -ne $sourceSize) { throw ('虚拟容量不符，期望 ' + [string]$sourceSize + '，实际 ' + [string]$newInfo.Size) } } catch { $verifyFailure = $_.Exception.Message }
    if ($null -ne $verifyFailure) { $back = Restore-ConversionSourceDisk $journal; if ($back.ok) { [void](Remove-ConversionJournal $journalPath); FailOp 'CONVERSION_VERIFY_FAILED' ('转换命令已返回，但新磁盘校验失败，未切换到新盘；已恢复原磁盘挂载。新文件保留在 ' + $dest + '，请勿直接使用。原因：' + $verifyFailure) }; FailOp 'CONVERSION_RECOVERY_REQUIRED' ('新磁盘校验失败且自动恢复原磁盘失败。原盘：' + $full + '；新文件：' + $dest + '；控制器位置：' + $ct + ' ' + [string]$cn + ':' + [string]$cl + '；校验错误：' + $verifyFailure + '；挂回失败：' + [string]$back.reason + '。恢复记录已保留。') }
    try { $journal.stage = 'converted'; Write-ConversionJournal $journalPath $journal } catch { }
    $switched = $false
    if ($switch) {
        $attachFailure = $null; $bootFailure = $null
        try { Add-ConversionDiskAttachment $vm $dest $ct $cn $cl } catch { $attachFailure = $_.Exception.Message }
        if ($null -eq $attachFailure) { try { $vmAfter = @(Get-VM -Id ([guid]$vm.Id) -ErrorAction Stop) | Select-Object -First 1; if ($null -eq $vmAfter) { throw '挂载后找不到虚拟机' }; if (-not (Restore-VmBootOrder $vmAfter @($bootSignatures))) { throw '启动项或顺序与转换前不一致，无法恢复' } } catch { $bootFailure = $_.Exception.Message } }
        if ($null -ne $attachFailure -or $null -ne $bootFailure) {
            $why = $(if ($null -ne $attachFailure) { '新磁盘挂载失败：' + $attachFailure } else { '新磁盘已挂载，但启动顺序核对失败：' + $bootFailure }); $back = Restore-ConversionSourceDisk $journal
            if ($back.ok) { [void](Remove-ConversionJournal $journalPath); FailOp 'CONVERSION_ATTACH_FAILED' ($why + '。已恢复虚拟机使用原磁盘及其启动顺序；新磁盘文件保留在 ' + $dest + '，未删除，可检查后手动处理。') }
            FailOp 'CONVERSION_RECOVERY_REQUIRED' ($why + '；自动恢复原磁盘也失败：' + [string]$back.reason + '。原盘：' + $full + '；新文件：' + $dest + '；控制器位置：' + $ct + ' ' + [string]$cn + ':' + [string]$cl + '。恢复记录已保留。')
        }
        $switched = $true
    } else {
        $back = Restore-ConversionSourceDisk $journal
        if (-not $back.ok) { FailOp 'CONVERSION_RECOVERY_REQUIRED' ('新磁盘已转换成功并保留，但把原磁盘重新挂回虚拟机失败：' + [string]$back.reason + '。原盘：' + $full + '；新文件：' + $dest + '；控制器位置：' + $ct + ' ' + [string]$cn + ':' + [string]$cl + '。恢复记录已保留。') }
    }
    if (-not (Complete-ConversionJournal $journalPath $journal)) { FailOp 'CONVERSION_COMPLETED_MARKER_STUCK' ('磁盘转换与新磁盘校验已经完成，' + $(if ($switched) { '虚拟机当前已使用新磁盘' } else { '虚拟机已重新使用原磁盘' }) + '；但恢复记录无法最终清理：' + $journalPath + '。请勿重复转换，先检查该记录和 ' + $dest + '。') }
    if ($switched) { $summary = '已将“' + [string]$vm.Name + '”的磁盘切换为转换后的新文件，并核对原控制器位置与启动顺序。原磁盘完整保留；建议先启动验证，再决定是否另行备份或处理原盘。' } else { $summary = '已生成转换后的新磁盘并完成校验，原磁盘已重新挂回虚拟机并恢复启动顺序，仍由虚拟机使用。' }
    return @{ message = ($summary + '原文件：' + $full + '；新文件：' + $dest + '。'); vmId = [guid]$vm.Id; sourceDiskPath = $full; newDiskPath = $dest; targetVhdType = $targetType; targetVhdFormat = $targetFormat; sourceFileBytes = $before; destinationFileBytes = $after; virtualSizeBytes = $sourceSize; switchedToConverted = $switched; originalRetained = $true }
}
function Invoke-WriteOperation([string]$op, [string]$vmId, $a) {
    if ($op -eq 'CreateVm') { return Invoke-CreateVm $a }
    if ($op -eq 'ImportVm') { return Invoke-ImportVm $a }
    if ($op -eq 'CreateSwitch') { return Invoke-CreateSwitch $a }
    if ($op -eq 'UpdateSwitch') { return Invoke-UpdateSwitch $a }
    if ($op -eq 'DeleteSwitch') { return Invoke-DeleteSwitch $a }
    if ($op -eq 'SetHostPaths') {
        $vmPath = [string](GetArg $a 'vmPath'); $vhdPath = [string](GetArg $a 'vhdPath')
        if (-not (Test-Path -LiteralPath $vmPath -PathType Container)) { FailOp 'PATH_INVALID' '默认虚拟机路径必须是已存在的目录' }
        if (-not (Test-Path -LiteralPath $vhdPath -PathType Container)) { FailOp 'PATH_INVALID' '默认虚拟硬盘路径必须是已存在的目录' }
        Set-VMHost -VirtualMachinePath $vmPath -VirtualHardDiskPath $vhdPath -ErrorAction Stop; return @{ message = '默认路径已更新' }
    }
    if ($op -eq 'SetEnhancedSessionMode') { Set-VMHost -EnableEnhancedSessionMode ([bool](GetArg $a 'enabled')) -ErrorAction Stop; return @{ message = '增强会话模式设置已更新' } }
    if ($op -in @('EnableVmUsbForwarding','DisableVmUsbForwarding','AttachVmUsbDevice','ReleaseVmUsbDevice')) { return Invoke-UsbWriteOperation $op $vmId $a }
    $vm = Get-TargetVm $vmId; $state = State-String $vm
    switch ($op) {
        'StartVm' { Start-VM -VM $vm -ErrorAction Stop; return @{ message = '已发出启动请求'; vmId = [guid]$vm.Id } }
        'ShutdownVm' { if ($state -ne 'Running') { FailOp 'INVALID_STATE' '只有运行中的虚拟机可以正常关机' }; Stop-VM -VM $vm -ErrorAction Stop; return @{ message = '关机请求已结束' } }
        'TurnOffVm' { if ($state -notin @('Running','Paused','PausedCritical')) { FailOp 'INVALID_STATE' '当前状态不能强制断电' }; Stop-VM -VM $vm -TurnOff -Force -Confirm:$false -ErrorAction Stop; return @{ message = '已强制断电' } }
        'SuspendVm' { if ($state -ne 'Running') { FailOp 'INVALID_STATE' '只有运行中的虚拟机可以暂停' }; Suspend-VM -VM $vm -ErrorAction Stop; return @{ message = '已暂停' } }
        'ResumeVm' { if ($state -notin @('Paused','PausedCritical')) { FailOp 'INVALID_STATE' '只有已暂停的虚拟机可以继续' }; Resume-VM -VM $vm -ErrorAction Stop; return @{ message = '已继续运行' } }
        'ResetVm' { if ($state -ne 'Running') { FailOp 'INVALID_STATE' '只有运行中的虚拟机可以重启电源' }; Restart-VM -VM $vm -Force -Confirm:$false -ErrorAction Stop; return @{ message = '已执行重启电源' } }
        'SaveVm' { if ($state -notin @('Running','Paused')) { FailOp 'INVALID_STATE' '只有运行或暂停的虚拟机可以保存状态' }; Save-VM -VM $vm -ErrorAction Stop; return @{ message = '状态已保存' } }
        'DiscardSavedState' { if ($state -notin @('Saved','SavedCritical')) { FailOp 'INVALID_STATE' '只有已保存状态的虚拟机可以丢弃保存状态' }; Remove-VMSavedState -VM $vm -ErrorAction Stop; return @{ message = '已丢弃保存的会话状态' } }
        'SetVmNotes' { $notes = [string](GetArg $a 'notes'); Set-VM -VM $vm -Notes $notes -ErrorAction Stop; return @{ message = '备注已保存' } }
        'RenameVm' { Assert-Off $vm; $newName = [string](GetArg $a 'name'); if (@(Get-VM -ErrorAction Stop | Where-Object { $_.Name -ieq $newName -and $_.Id -ne $vm.Id }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '已有同名虚拟机' }; Rename-VM -VM $vm -NewName $newName -ErrorAction Stop; return @{ message = '虚拟机已重命名'; vmId = [guid]$vm.Id } }
        'SetVmCpu' { Assert-Off $vm; $count = [int](GetArg $a 'count'); $max = [Environment]::ProcessorCount * 4; if ($count -gt $max) { FailOp 'VALIDATION_FAILED' ('虚拟处理器数量超出本机合理范围（上限 ' + [string]$max + '）') }; Set-VMProcessor -VM $vm -Count $count -ErrorAction Stop; return @{ message = '处理器数量已更新' } }
        'SetVmMemory' {
            Assert-Off $vm; $dyn = [bool](GetArg $a 'dynamic'); $startup = [long](GetArg $a 'startupMB') * 1MB; $minimum = [long](GetArg $a 'minimumMB') * 1MB; $maximum = [long](GetArg $a 'maximumMB') * 1MB; $buffer = [int](GetArg $a 'buffer')
            if ($dyn) { Set-VMMemory -VM $vm -DynamicMemoryEnabled $true -StartupBytes $startup -MinimumBytes $minimum -MaximumBytes $maximum -Buffer $buffer -ErrorAction Stop } else { Set-VMMemory -VM $vm -DynamicMemoryEnabled $false -StartupBytes $startup -ErrorAction Stop }
            return @{ message = '内存配置已更新' }
        }
        'AddVmNic' {
            Assert-Off $vm; $sw = [string](GetArg $a 'switchName'); $existing = @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop); $n = $existing.Count + 1; $name = 'NIC-' + [string]$n; while (@($existing | Where-Object { $_.Name -eq $name }).Count -gt 0) { $n++; $name = 'NIC-' + [string]$n }; if ([string]::IsNullOrEmpty($sw)) { Add-VMNetworkAdapter -VM $vm -Name $name -ErrorAction Stop | Out-Null } else { Add-VMNetworkAdapter -VM $vm -Name $name -SwitchName $sw -ErrorAction Stop | Out-Null }; return @{ message = ('已添加网络适配器 ' + $name) }
        }
        'RemoveVmNic' { Assert-Off $vm; $nic = [string](GetArg $a 'adapterName'); $adapter = @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop | Where-Object { $_.Name -eq $nic }); if ($adapter.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到指定网络适配器' }; $adapter | Remove-VMNetworkAdapter -Confirm:$false -ErrorAction Stop; return @{ message = '网络适配器配置已移除' } }
        'ConnectVmNic' { Assert-Off $vm; $nic = [string](GetArg $a 'adapterName'); $sw = [string](GetArg $a 'switchName'); $adapter = @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop | Where-Object { $_.Name -eq $nic }); if ($adapter.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到指定网络适配器' }; $adapter | Connect-VMNetworkAdapter -SwitchName $sw -ErrorAction Stop; return @{ message = '已连接虚拟交换机' } }
        'DisconnectVmNic' { Assert-Off $vm; $nic = [string](GetArg $a 'adapterName'); $adapter = @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop | Where-Object { $_.Name -eq $nic }); if ($adapter.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到指定网络适配器' }; $adapter | Disconnect-VMNetworkAdapter -ErrorAction Stop; return @{ message = '已断开虚拟交换机' } }
        'AddVmDisk' {
            Assert-Off $vm; $p = [string](GetArg $a 'path'); if (-not (Test-Path -LiteralPath $p -PathType Leaf)) { FailOp 'PATH_INVALID' '要挂载的磁盘文件不存在' }; $full = [IO.Path]::GetFullPath($p); if (@(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop | Where-Object { [IO.Path]::GetFullPath([string]$_.Path) -ieq $full }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '该虚拟机已经挂载了这个磁盘' }; Add-VMHardDiskDrive -VM $vm -Path $p -ErrorAction Stop | Out-Null; return @{ message = '磁盘已挂载' }
        }
        'CreateAndAttachVmDisk' {
            Assert-Off $vm; $p = [string](GetArg $a 'path'); $gb = [double](GetArg $a 'sizeGB'); $dynamic = [bool](GetArg $a 'dynamic'); if (Test-Path -LiteralPath $p) { FailOp 'RESOURCE_BUSY' '目标磁盘文件已经存在，不会覆盖' }; $parent = Split-Path -Parent $p; if (-not (Test-Path -LiteralPath $parent -PathType Container)) { FailOp 'PATH_INVALID' '磁盘所在目录不存在' }; $bytes = [uint64][Math]::Round($gb * 1GB); $created = $true
            try { if ($dynamic) { New-VHD -Path $p -SizeBytes $bytes -Dynamic -ErrorAction Stop | Out-Null } else { New-VHD -Path $p -SizeBytes $bytes -Fixed -ErrorAction Stop | Out-Null }; Add-VMHardDiskDrive -VM $vm -Path $p -ErrorAction Stop | Out-Null; return @{ message = '新磁盘已创建并挂载' } } catch { if ($created -and (Test-Path -LiteralPath $p)) { try { Remove-Item -LiteralPath $p -Force -ErrorAction Stop } catch { FailOp 'PARTIAL_FAILURE' ('新磁盘创建或挂载失败，且清理未完成：' + $p) } }; throw }
        }
        'RemoveVmDisk' {
            Assert-Off $vm; $p = [IO.Path]::GetFullPath([string](GetArg $a 'path')); $drive = @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop | Where-Object { [IO.Path]::GetFullPath([string]$_.Path) -ieq $p }); if ($drive.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到该磁盘挂载' }; $drive | Remove-VMHardDiskDrive -Confirm:$false -ErrorAction Stop; return @{ message = '已移除挂载，磁盘文件仍保留在原位置' }
        }
        'ReclaimVmDiskSpace' { return Invoke-ReclaimVmDiskSpace $vm $a }
        'ConvertVmDisk' { return Invoke-ConvertVmDisk $vm $a }
        'SetVmDvd' {
            Assert-Off $vm; $p = [string](GetArg $a 'path'); if (-not [string]::IsNullOrEmpty($p) -and -not (Test-Path -LiteralPath $p -PathType Leaf)) { FailOp 'PATH_INVALID' 'ISO 文件不存在' }; $dvd = @(Get-VMDvdDrive -VM $vm -ErrorAction Stop | Select-Object -First 1); if ($dvd.Count -eq 0) { if ([string]::IsNullOrEmpty($p)) { Add-VMDvdDrive -VM $vm -ErrorAction Stop | Out-Null } else { Add-VMDvdDrive -VM $vm -Path $p -ErrorAction Stop | Out-Null }; return @{ message = '已添加虚拟光驱' } }; if ([string]::IsNullOrEmpty($p)) { Set-VMDvdDrive -VMDvdDrive $dvd[0] -Path $null -ErrorAction Stop } else { Set-VMDvdDrive -VMDvdDrive $dvd[0] -Path $p -ErrorAction Stop }; return @{ message = '光驱介质已更新' }
        }
        'AddVmDvd' {
            Assert-Off $vm; $p = [string](GetArg $a 'path'); if (-not [string]::IsNullOrEmpty($p) -and -not (Test-Path -LiteralPath $p -PathType Leaf)) { FailOp 'PATH_INVALID' 'ISO 文件不存在' }; if ([string]::IsNullOrEmpty($p)) { Add-VMDvdDrive -VM $vm -ErrorAction Stop | Out-Null } else { Add-VMDvdDrive -VM $vm -Path $p -ErrorAction Stop | Out-Null }; return @{ message = '已添加虚拟光驱' }
        }
        'RemoveVmDvd' {
            Assert-Off $vm; $cn = [int](GetArg $a 'controllerNumber'); $cl = [int](GetArg $a 'controllerLocation'); $dvd = @(Get-VMDvdDrive -VM $vm -ErrorAction Stop | Where-Object { [int]$_.ControllerNumber -eq $cn -and [int]$_.ControllerLocation -eq $cl }); if ($dvd.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到指定位置的虚拟光驱' }; $dvd | Remove-VMDvdDrive -Confirm:$false -ErrorAction Stop; return @{ message = '已移除虚拟光驱，ISO 文件未删除' }
        }
        'SetBootOrder' {
            Assert-Off $vm; $devices = @(GetArg $a 'devices'); if ([int]$vm.Generation -eq 2) {
                $fw = Get-VMFirmware -VM $vm -ErrorAction Stop; $current = @($fw.BootOrder); $labels = @{}; for ($bi = 0; $bi -lt $current.Count; $bi++) { $labels[(Get-BootLabel $current[$bi] $bi)] = $current[$bi] }; $ordered = @(); $seenLabels = @{}; foreach ($name in $devices) { $label = [string]$name; if ($seenLabels.ContainsKey($label)) { FailOp 'VALIDATION_FAILED' ('启动设备列表包含重复项：' + $label) }; if (-not $labels.ContainsKey($label)) { FailOp 'VALIDATION_FAILED' ('固件不识别启动设备，请刷新后重试：' + $label) }; $seenLabels[$label] = $true; $ordered += $labels[$label] }; if ($ordered.Count -ne $current.Count) { FailOp 'VALIDATION_FAILED' '启动设备列表必须覆盖当前全部启动设备' }; Set-VMFirmware -VMFirmware $fw -BootOrder $ordered -ErrorAction Stop; return @{ message = 'UEFI 启动顺序已更新' }
            } else {
                $bios = Get-VMBios -VM $vm -ErrorAction Stop; $current = @($bios.StartupOrder | ForEach-Object { [string]$_ }); if ($devices.Count -ne $current.Count -or @($devices | Where-Object { $_ -notin $current }).Count -gt 0) { FailOp 'VALIDATION_FAILED' '启动设备列表必须是当前 BIOS 启动设备的重新排列' }; Set-VMBios -VM $vm -StartupOrder $devices -ErrorAction Stop; return @{ message = 'BIOS 启动顺序已更新' }
            }
        }
        'CreateCheckpoint' {
            $name = [string](GetArg $a 'name'); if (@(Get-VMSnapshot -VM $vm -ErrorAction Stop | Where-Object { $_.Name -eq $name }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '已存在同名检查点，请换一个名称' }; Checkpoint-VM -VM $vm -SnapshotName $name -ErrorAction Stop; return @{ message = '检查点已创建' }
        }
        'RestoreCheckpoint' {
            $sid = [guid](GetArg $a 'snapshotId'); $snap = @(Get-VMSnapshot -VM $vm -ErrorAction Stop | Where-Object { [guid]$_.Id -eq $sid }); if ($snap.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到要恢复的检查点' }; Restore-VMSnapshot -VMSnapshot $snap[0] -Confirm:$false -ErrorAction Stop; return @{ message = '已发出检查点恢复请求' }
        }
        'DeleteCheckpoint' {
            $sid = [guid](GetArg $a 'snapshotId'); $include = [bool](GetArg $a 'includeChildren'); $snap = @(Get-VMSnapshot -VM $vm -ErrorAction Stop | Where-Object { [guid]$_.Id -eq $sid }); if ($snap.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到要删除的检查点' }; if ($include) { Remove-VMSnapshot -VMSnapshot $snap[0] -IncludeAllChildSnapshots -Confirm:$false -ErrorAction Stop } else { Remove-VMSnapshot -VMSnapshot $snap[0] -Confirm:$false -ErrorAction Stop }; return @{ message = '检查点删除/合并已由 Hyper-V 完成' }
        }
        'MoveVm' { return Invoke-MoveVmStorage $vm $a }
        'ExportVm' {
            Assert-Off $vm; if (@(Get-VMSnapshot -VM $vm -ErrorAction Stop).Count -gt 0) { FailOp 'INVALID_STATE' '首版导出要求虚拟机没有检查点，请先在检查点页处理' }; $dest = [string](GetArg $a 'destinationRoot'); if (-not (Test-Path -LiteralPath $dest -PathType Container)) { FailOp 'PATH_INVALID' '导出目标目录不存在' }; $expected = Join-Path $dest $vm.Name; if (Test-Path -LiteralPath $expected) { FailOp 'RESOURCE_BUSY' '目标目录下已存在同名导出文件夹，不会覆盖' }; Export-VM -VM $vm -Path $dest -ErrorAction Stop; return @{ message = ('已导出到 ' + $expected); exportFolder = $expected }
        }
        'CloneVm' {
            Assert-Off $vm; if (@(Get-VMSnapshot -VM $vm -ErrorAction Stop).Count -gt 0) { FailOp 'INVALID_STATE' '首版克隆要求源虚拟机没有检查点' }; $newName = [string](GetArg $a 'newName'); $dest = [string](GetArg $a 'destinationRoot'); if (-not (Test-Path -LiteralPath $dest -PathType Container)) { FailOp 'PATH_INVALID' '克隆目标根目录不存在' }; if (@(Get-VM -ErrorAction Stop | Where-Object { $_.Name -ieq $newName }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '已有同名虚拟机' }; $finalRoot = Join-Path $dest $newName; if (Test-Path -LiteralPath $finalRoot) { FailOp 'RESOURCE_BUSY' '目标虚拟机目录已存在，不会覆盖' }; $staging = Join-Path $dest ('.hsg-staging-' + [guid]::NewGuid().ToString('N')); $newVm = $null
            try {
                New-Item -ItemType Directory -Path $staging -ErrorAction Stop | Out-Null; Export-VM -VM $vm -Path $staging -ErrorAction Stop; $config = Get-ExportConfig $staging; $vmDest = Join-Path $finalRoot 'VirtualMachines'; $vhdDest = Join-Path $finalRoot 'VirtualHardDisks'; New-Item -ItemType Directory -Path $vmDest -Force -ErrorAction Stop | Out-Null; New-Item -ItemType Directory -Path $vhdDest -Force -ErrorAction Stop | Out-Null; $newVm = Import-VM -Path $config -Copy -GenerateNewId -VirtualMachinePath $vmDest -VhdDestinationPath $vhdDest -ErrorAction Stop; if ($null -eq $newVm) { FailOp 'PARTIAL_FAILURE' ('导入阶段未返回新虚拟机对象，请检查目标并人工核对；暂存保留在 ' + $staging) }; Rename-VM -VM $newVm -NewName $newName -ErrorAction Stop; $newVm = Get-VM -Id $newVm.Id -ErrorAction Stop; Remove-Item -LiteralPath $staging -Recurse -Force -ErrorAction Stop; return @{ message = '完整克隆完成，新虚拟机为独立副本'; newVmId = [guid]$newVm.Id }
            } catch { $cloneReason = $_.Exception.Message; if ($null -ne $newVm) { FailOp 'PARTIAL_FAILURE' ('新虚拟机已导入但后续重命名或暂存清理未完成；请检查新名称 ' + $newName + '、暂存目录 ' + $staging + '；原因：' + $cloneReason) }; FailOp 'PARTIAL_FAILURE' ('克隆未完整完成；可能残留暂存或部分产物，请检查目标目录。暂存：' + $staging + '；原因：' + $cloneReason) }
        }
        'DeleteVm' {
            Assert-Off $vm; $confirm = [string](GetArg $a 'confirmationName'); if ($confirm -cne [string]$vm.Name) { FailOp 'VALIDATION_FAILED' '确认名称与虚拟机名称不完全一致，未执行删除' }; $deleteDisks = [bool](GetArg $a 'deleteOwnedDisks'); $owned = @(); $skipped = @()
            if ($deleteDisks) {
                $referenced = New-Object 'System.Collections.Generic.HashSet[string]' ([StringComparer]::OrdinalIgnoreCase)
                try {
                    $others = @(Get-VM -ErrorAction Stop | Where-Object { $_.Id -ne $vm.Id })
                    foreach ($ovm in $others) {
                        $inspectPaths = New-Object 'System.Collections.Generic.List[string]'
                        foreach ($od in @(Get-VMHardDiskDrive -VM $ovm -ErrorAction Stop)) { if ($null -ne $od.Path -and -not [string]::IsNullOrWhiteSpace([string]$od.Path)) { $inspectPaths.Add([string]$od.Path) } }
                        foreach ($os in @(Get-VMSnapshot -VM $ovm -ErrorAction Stop)) { foreach ($shd in @($os.HardDrives)) { if ($null -ne $shd -and $null -ne $shd.Path -and -not [string]::IsNullOrWhiteSpace([string]$shd.Path)) { $inspectPaths.Add([string]$shd.Path) } } }
                        foreach ($rawPath in $inspectPaths) {
                            $currentPath = [IO.Path]::GetFullPath($rawPath); [void]$referenced.Add($currentPath); $info = Get-VHD -Path $currentPath -ErrorAction Stop; $depth = 0
                            while ($null -ne $info -and -not [string]::IsNullOrWhiteSpace([string]$info.ParentPath)) { $parentPath = [IO.Path]::GetFullPath([string]$info.ParentPath); [void]$referenced.Add($parentPath); $depth++; if ($depth -gt 64 -or -not (Test-Path -LiteralPath $parentPath -PathType Leaf)) { throw ('磁盘父链缺失或异常：' + $parentPath) }; $info = Get-VHD -Path $parentPath -ErrorAction Stop }
                        }
                    }
                } catch { FailOp 'RESOURCE_BUSY' ('无法可靠完成其他虚拟机及其检查点的磁盘引用检查，为避免误删未执行任何更改：' + $_.Exception.Message) }
                foreach ($d in @(Get-VMHardDiskDrive -VM $vm -ErrorAction Stop)) {
                    if ($null -eq $d.Path -or [string]::IsNullOrWhiteSpace([string]$d.Path)) { continue }; $full = [IO.Path]::GetFullPath([string]$d.Path); $ext = [IO.Path]::GetExtension($full).ToLowerInvariant(); if ($ext -notin @('.vhd','.vhdx')) { continue }
                    if ($referenced.Contains($full)) { $skipped += $full; continue }; if (-not (Test-Path -LiteralPath $full -PathType Leaf)) { continue }; $item = Get-Item -LiteralPath $full -Force -ErrorAction Stop; if (($item.Attributes -band [IO.FileAttributes]::ReparsePoint) -ne 0) { $skipped += $full; continue }; if ($owned -notcontains $full) { $owned += $full }
                }
            }
            Remove-VM -VM $vm -Force -Confirm:$false -ErrorAction Stop; $deleted = @(); $failed = @(); foreach ($p in $owned) { try { Remove-Item -LiteralPath $p -Force -ErrorAction Stop; $deleted += $p } catch { $failed += ($p + '：' + $_.Exception.Message) } }; if ($failed.Count -gt 0) { FailOp 'PARTIAL_FAILURE' ('虚拟机注册已移除，但以下独占磁盘未能删除：' + ($failed -join '；')) }; return @{ message = $(if ($deleteDisks) { '虚拟机已移除，已删除确认独占的磁盘' } else { '虚拟机注册已移除，磁盘文件全部保留' }); deletedDisks = $deleted; skippedSharedDisks = $skipped }
        }
# WRITE_CONTINUE

        default { FailOp 'VALIDATION_FAILED' ('未知写操作：' + $op) }
    }
}
function Invoke-CreateVm($a) {
    $name = [string](GetArg $a 'name'); if (@(Get-VM -ErrorAction Stop | Where-Object { $_.Name -ieq $name }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '已有同名虚拟机' }
    $path = [string](GetArg $a 'path'); $generation = [int](GetArg $a 'generation'); $cpu = [int](GetArg $a 'cpu'); $memory = [long](GetArg $a 'memoryMB') * 1MB; $diskMode = [string](GetArg $a 'diskMode'); $diskPath = [string](GetArg $a 'diskPath'); $sizeGB = [double](GetArg $a 'diskSizeGB'); $sw = [string](GetArg $a 'switchName'); $iso = [string](GetArg $a 'isoPath'); $startAfter = [bool](GetArg $a 'startAfterCreate')
    if (-not [string]::IsNullOrEmpty($path) -and -not (Test-Path -LiteralPath $path -PathType Container)) { FailOp 'PATH_INVALID' '虚拟机存放目录不存在' }; if (-not [string]::IsNullOrEmpty($iso) -and -not (Test-Path -LiteralPath $iso -PathType Leaf)) { FailOp 'PATH_INVALID' 'ISO 文件不存在' }
    if ($diskMode -in @('newDynamic','newFixed')) { if ([string]::IsNullOrEmpty($diskPath) -or (Test-Path -LiteralPath $diskPath)) { FailOp 'RESOURCE_BUSY' '新磁盘路径已存在或无效，不会覆盖' }; $parent = Split-Path -Parent $diskPath; if (-not (Test-Path -LiteralPath $parent -PathType Container)) { FailOp 'PATH_INVALID' '新磁盘所在目录不存在' } }; if ($diskMode -eq 'attach' -and -not (Test-Path -LiteralPath $diskPath -PathType Leaf)) { FailOp 'PATH_INVALID' '要挂载的已有磁盘不存在' }
    $vm = $null; $createdVhd = $null; $cleanupErrors = @()
    try {
        $params = @{ Name = $name; MemoryStartupBytes = $memory; Generation = [int16]$generation; NoVHD = $true }; if (-not [string]::IsNullOrEmpty($path)) { $params.Path = $path }; if (-not [string]::IsNullOrEmpty($sw)) { $params.SwitchName = $sw }; $vm = New-VM @params -ErrorAction Stop; Set-VMProcessor -VM $vm -Count $cpu -ErrorAction Stop
        if ($diskMode -in @('newDynamic','newFixed')) { $bytes = [uint64][Math]::Round($sizeGB * 1GB); $createdVhd = $diskPath; if ($diskMode -eq 'newDynamic') { New-VHD -Path $diskPath -SizeBytes $bytes -Dynamic -ErrorAction Stop | Out-Null } else { New-VHD -Path $diskPath -SizeBytes $bytes -Fixed -ErrorAction Stop | Out-Null }; Add-VMHardDiskDrive -VM $vm -Path $diskPath -ErrorAction Stop | Out-Null } elseif ($diskMode -eq 'attach') { Add-VMHardDiskDrive -VM $vm -Path $diskPath -ErrorAction Stop | Out-Null }
        if (-not [string]::IsNullOrEmpty($iso)) { Add-VMDvdDrive -VM $vm -Path $iso -ErrorAction Stop | Out-Null }; $vm = Get-VM -Id $vm.Id -ErrorAction Stop; if ($startAfter) { Start-VM -VM $vm -ErrorAction Stop }; return @{ message = '空白虚拟机已创建'; vmId = [guid]$vm.Id }
    } catch {
        $reason = $_.Exception.Message; if ($null -ne $vm) { try { $current = Get-VM -Id $vm.Id -ErrorAction SilentlyContinue; if ($null -ne $current) { if ((State-String $current) -ne 'Off') { Stop-VM -VM $current -TurnOff -Force -Confirm:$false -ErrorAction SilentlyContinue }; Remove-VM -VM $current -Force -Confirm:$false -ErrorAction Stop } } catch { $cleanupErrors += ('虚拟机注册清理失败：' + $_.Exception.Message) } }; if ($null -ne $createdVhd -and (Test-Path -LiteralPath $createdVhd)) { try { Remove-Item -LiteralPath $createdVhd -Force -ErrorAction Stop } catch { $cleanupErrors += ('新磁盘清理失败：' + $_.Exception.Message) } }; if ($cleanupErrors.Count -gt 0) { FailOp 'PARTIAL_FAILURE' ('新建失败且未能完全清理：' + ($cleanupErrors -join '；') + '；原始原因：' + $reason) }; FailOp 'BACKEND_ERROR' ('新建失败，已回滚本次创建的虚拟机配置和新磁盘：' + $reason)
    }
}

function Invoke-ImportVm($a) {
    $source = [string](GetArg $a 'sourceFolder'); $newName = [string](GetArg $a 'newName'); $dest = [string](GetArg $a 'destinationRoot'); if (-not (Test-Path -LiteralPath $dest -PathType Container)) { FailOp 'PATH_INVALID' '导入目标根目录不存在' }; if (@(Get-VM -ErrorAction Stop | Where-Object { $_.Name -ieq $newName }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '已有同名虚拟机' }; $finalRoot = Join-Path $dest $newName; if (Test-Path -LiteralPath $finalRoot) { FailOp 'RESOURCE_BUSY' '目标虚拟机目录已存在，不会覆盖' }; $config = Get-ExportConfig $source; $vmDest = Join-Path $finalRoot 'VirtualMachines'; $vhdDest = Join-Path $finalRoot 'VirtualHardDisks'; $newVm = $null
    try { New-Item -ItemType Directory -Path $vmDest -Force -ErrorAction Stop | Out-Null; New-Item -ItemType Directory -Path $vhdDest -Force -ErrorAction Stop | Out-Null; $newVm = Import-VM -Path $config -Copy -GenerateNewId -VirtualMachinePath $vmDest -VhdDestinationPath $vhdDest -ErrorAction Stop; if ($null -eq $newVm) { FailOp 'PARTIAL_FAILURE' '导入未返回新虚拟机对象，请检查目标目录与 Hyper-V 管理器' }; Rename-VM -VM $newVm -NewName $newName -ErrorAction Stop; $newVm = Get-VM -Id $newVm.Id -ErrorAction Stop; return @{ message = '已作为新虚拟机导入'; newVmId = [guid]$newVm.Id } } catch { FailOp 'PARTIAL_FAILURE' ('导入未完整完成，请检查目标目录与 Hyper-V 中是否存在部分注册；不会自动删除可能的部分产物。原因：' + $_.Exception.Message) }
}

function Invoke-CreateSwitch($a) {
    $name = [string](GetArg $a 'name'); $type = [string](GetArg $a 'switchType'); $notes = [string](GetArg $a 'notes'); if (@(Get-VMSwitch -ErrorAction Stop | Where-Object { $_.Name -ieq $name }).Count -gt 0) { FailOp 'RESOURCE_BUSY' '已有同名虚拟交换机' }; $params = @{ Name = $name }; if (-not [string]::IsNullOrEmpty($notes)) { $params.Notes = $notes }; if ($type -eq 'External') { $nic = [string](GetArg $a 'netAdapterName'); $adapter = Get-NetAdapter -Name $nic -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $nic } | Select-Object -First 1; if ($null -eq $adapter) { FailOp 'VALIDATION_FAILED' '找不到指定的本机物理网卡' }; $params.NetAdapterName = [string]$adapter.Name; $params.AllowManagementOS = [bool](GetArg $a 'allowManagementOS') } else { $params.SwitchType = $type }; New-VMSwitch @params -ErrorAction Stop | Out-Null; return @{ message = '虚拟交换机已创建' }
}
function Invoke-UpdateSwitch($a) {
    $name = [string](GetArg $a 'switchName'); $sw = @(Get-VMSwitch -ErrorAction Stop | Where-Object { $_.Name -eq $name }); if ($sw.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到虚拟交换机' }; $target = $sw[0]; $notes = GetArg $a 'notes' $null; $allow = GetArg $a 'allowManagementOS' $null; $uplink = [string](GetArg $a 'netAdapterName' $null)
    if ($null -ne $notes) { Set-VMSwitch -VMSwitch $target -Notes ([string]$notes) -ErrorAction Stop }
    if ($null -ne $allow -and [string]$target.SwitchType -eq 'External') { Set-VMSwitch -VMSwitch $target -AllowManagementOS ([bool]$allow) -ErrorAction Stop }
    if (-not [string]::IsNullOrEmpty($uplink) -and [string]$target.SwitchType -eq 'External') { $adapter = Get-NetAdapter -Name $uplink -ErrorAction SilentlyContinue | Where-Object { $_.Name -eq $uplink } | Select-Object -First 1; if ($null -eq $adapter) { FailOp 'VALIDATION_FAILED' '找不到指定的本机物理网卡' }; $currentNic = [string]$target.NetAdapterInterfaceDescription; if ([string]$adapter.InterfaceDescription -ne $currentNic) { Set-VMSwitch -VMSwitch $target -NetAdapterName ([string]$adapter.Name) -ErrorAction Stop } }; return @{ message = '虚拟交换机设置已更新' }
}
function Invoke-DeleteSwitch($a) {
    $name = [string](GetArg $a 'switchName'); $sw = @(Get-VMSwitch -ErrorAction Stop | Where-Object { $_.Name -eq $name }); if ($sw.Count -eq 0) { FailOp 'VM_NOT_FOUND' '找不到虚拟交换机' }; $connected = @(); try { $connected = @(Get-VMNetworkAdapter -All -ErrorAction Stop | Where-Object { [string]$_.SwitchName -eq $name -and (-not [bool]$_.IsManagementOs) }) } catch { }; if ($connected.Count -gt 0) { FailOp 'RESOURCE_BUSY' ('仍有 ' + [string]$connected.Count + ' 个虚拟机适配器连接到此交换机，请先在硬件设置中断开') }; Remove-VMSwitch -VMSwitch $sw[0] -Force -Confirm:$false -ErrorAction Stop; return @{ message = '虚拟交换机已删除' }
}

function Get-UsbStorePath { return (Join-Path $env:ProgramData 'HyperShellGui\usb-forwarding.json') }
function Read-UsbStore {
    $store = @{ version = 1; profiles = @{} }
    $path = Get-UsbStorePath; if (-not (Test-Path -LiteralPath $path -PathType Leaf)) { return $store }
    try {
        $raw = [IO.File]::ReadAllText($path, [Text.Encoding]::UTF8); if ([string]::IsNullOrWhiteSpace($raw)) { return $store }
        $parsed = $raw | ConvertFrom-Json
        if ($null -eq $parsed -or $null -eq $parsed.profiles) { return $store }
        foreach ($prop in $parsed.profiles.PSObject.Properties) {
            $key = ([string]$prop.Name).ToLowerInvariant(); $g = [guid]::Empty; if (-not [guid]::TryParse($key, [ref]$g)) { continue }
            $p = $prop.Value; if ($null -eq $p) { continue }; $items = @()
            foreach ($entry in @($p.assignments)) {
                if ($null -eq $entry) { continue }
                $items += @{ persistedGuid = [string]$entry.persistedGuid; busId = [string]$entry.busId; instanceId = [string]$entry.instanceId; description = [string]$entry.description; guestPort = [string]$entry.guestPort }
            }
            $store.profiles[$g.ToString('D')] = @{ enabled = [bool]$p.enabled; sshHost = [string]$p.sshHost; sshPort = [int]$p.sshPort; sshUser = [string]$p.sshUser; keyPath = [string]$p.keyPath; assignments = [object[]]$items }
        }
    } catch { FailOp 'USB_STATE_CORRUPT' ('USB 转发配置无法读取，未做任何更改：' + $_.Exception.Message) }
    return $store
}
function Save-UsbStore($store) {
    $path = Get-UsbStorePath; $dir = Split-Path -Parent $path; if (-not (Test-Path -LiteralPath $dir -PathType Container)) { New-Item -ItemType Directory -Path $dir -Force -ErrorAction Stop | Out-Null }
    $temp = $path + '.' + [guid]::NewGuid().ToString('N') + '.tmp'; [IO.File]::WriteAllText($temp, ($store | ConvertTo-Json -Depth 12), (New-Object Text.UTF8Encoding($false))); Move-Item -LiteralPath $temp -Destination $path -Force -ErrorAction Stop
}
function Get-UsbipdExe {
    foreach ($base in @($env:ProgramW6432, $env:ProgramFiles)) { if ([string]::IsNullOrWhiteSpace($base)) { continue }; $candidate = Join-Path $base 'usbipd-win\usbipd.exe'; if (Test-Path -LiteralPath $candidate -PathType Leaf) { return $candidate } }; return $null
}
function Invoke-NativeCapture([string]$file, [string]$argLine, [int]$timeoutMs = 20000) {
    $psi = New-Object Diagnostics.ProcessStartInfo; $psi.FileName = $file; $psi.Arguments = $argLine; $psi.UseShellExecute = $false; $psi.CreateNoWindow = $true; $psi.RedirectStandardOutput = $true; $psi.RedirectStandardError = $true; $psi.StandardOutputEncoding = New-Object Text.UTF8Encoding($false); $psi.StandardErrorEncoding = New-Object Text.UTF8Encoding($false)
    $proc = $null
    try {
        $proc = [Diagnostics.Process]::Start($psi); if ($null -eq $proc) { return @{ exitCode = -1; stdout = ''; stderr = '进程未启动'; timedOut = $false } }
        $outTask = $proc.StandardOutput.ReadToEndAsync(); $errTask = $proc.StandardError.ReadToEndAsync()
        if (-not $proc.WaitForExit($timeoutMs)) { try { $proc.Kill() } catch { }; return @{ exitCode = -1; stdout = ''; stderr = 'timeout'; timedOut = $true } }
        $proc.WaitForExit(); return @{ exitCode = [int]$proc.ExitCode; stdout = [string]$outTask.Result; stderr = [string]$errTask.Result; timedOut = $false }
    } catch { return @{ exitCode = -1; stdout = ''; stderr = $_.Exception.Message; timedOut = $false } }
    finally { if ($null -ne $proc) { try { $proc.Dispose() } catch { } } }
}
function Get-UsbHostSnapshot {
    $exe = Get-UsbipdExe; if ($null -eq $exe) { return @{ installed = $false; path = $null; version = $null; devices = @(); error = '未安装 usbipd-win。请先在本机以管理员安装官方版本，再刷新 USB 转发。' } }
    $state = Invoke-NativeCapture $exe 'state' 10000
    if ($state.timedOut) { return @{ installed = $true; path = $exe; version = $null; devices = @(); error = '读取 usbipd-win 状态超时，请确认 usbipd 服务正在运行。' } }
    if ($state.exitCode -ne 0) { $detail = (([string]$state.stderr + ' ' + [string]$state.stdout).Trim() -replace '\s+', ' '); if ($detail.Length -gt 300) { $detail = $detail.Substring(0, 300) }; return @{ installed = $true; path = $exe; version = $null; devices = @(); error = ('usbipd-win 服务不可用：' + $detail) } }
    $devices = @(); $parsed = $null
    try { $parsed = [string]$state.stdout | ConvertFrom-Json } catch { return @{ installed = $true; path = $exe; version = $null; devices = @(); error = '无法解析 usbipd-win 状态输出，未执行设备操作。' } }
    foreach ($d in @($parsed.Devices)) {
        $instance = [string]$d.InstanceId; $vp = ''; $m = [regex]::Match($instance, 'VID_([0-9A-Fa-f]{4})&PID_([0-9A-Fa-f]{4})'); if ($m.Success) { $vp = ($m.Groups[1].Value + ':' + $m.Groups[2].Value).ToLowerInvariant() }
        $client = $null; if (-not [string]::IsNullOrWhiteSpace([string]$d.ClientIPAddress)) { $client = [string]$d.ClientIPAddress }
        $pg = $null; if (-not [string]::IsNullOrWhiteSpace([string]$d.PersistedGuid)) { $pg = [string]$d.PersistedGuid }
        $attached = ($null -ne $client); $shared = $attached -or ($null -ne $pg) -or (-not [string]::IsNullOrWhiteSpace([string]$d.StubInstanceId))
        $devices += @{ busId = [string]$d.BusId; instanceId = $instance; description = [string]$d.Description; vidPid = $vp; persistedGuid = $pg; clientIPAddress = $client; attached = $attached; shared = $shared }
    }
    $version = $exe; try { $v = Invoke-NativeCapture $exe '--version' 5000; if ($v.exitCode -eq 0) { $first = @(([string]$v.stdout -split '\r?\n') | Where-Object { $_ })[0]; if ($first -match '^(\d+\.\d+\.\d+)') { $version = $Matches[1] } } } catch { }
    return @{ installed = $true; path = $exe; version = $version; devices = $devices; error = $null }
}
function Test-UsbSavedProfile($p) {
    if ($null -eq $p) { return $false }; if (-not [bool]$p.enabled) { return $false }
    if ([string]$p.sshHost -cnotmatch '^(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(\.(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])){3}$') { return $false }
    if ([int]$p.sshPort -lt 1 -or [int]$p.sshPort -gt 65535) { return $false }; if ([string]$p.sshUser -cnotmatch '^[a-z_][a-z0-9_-]{0,31}$') { return $false }
    if ([string]$p.keyPath -notmatch '^[A-Za-z]:[\\/]' -or [string]$p.keyPath -match '["*?<>|\x00-\x1f]') { return $false }; return $true
}
function Invoke-UsbGuestAction($p, [string]$action) {
    if (-not (Test-UsbSavedProfile $p)) { return @{ ok = $false; code = 'USB_PROFILE_INVALID'; message = '保存的 USB 转发连接配置无效，请停用后重新配置。'; port = $null; ports = @(); raw = '' } }
    if (-not (Test-Path -LiteralPath ([string]$p.keyPath) -PathType Leaf)) { return @{ ok = $false; code = 'SSH_KEY_MISSING'; message = ('找不到配置的 SSH 私钥文件：' + [string]$p.keyPath); port = $null; ports = @(); raw = '' } }
    $ssh = Join-Path $env:SystemRoot 'System32\OpenSSH\ssh.exe'; if (-not (Test-Path -LiteralPath $ssh -PathType Leaf)) { return @{ ok = $false; code = 'SSH_UNAVAILABLE'; message = '本机缺少 OpenSSH 客户端，请安装 Windows OpenSSH Client。'; port = $null; ports = @(); raw = '' } }
    $remote = 'sudo -n /usr/local/libexec/hsg-usb-guest ' + $action
    $argLine = '-F NUL -T -x -o BatchMode=yes -o PasswordAuthentication=no -o KbdInteractiveAuthentication=no -o IdentitiesOnly=yes -o StrictHostKeyChecking=yes -o ConnectTimeout=5 -o ServerAliveInterval=2 -o ServerAliveCountMax=2 -o LogLevel=ERROR -i "' + [string]$p.keyPath + '" -p ' + [string][int]$p.sshPort + ' ' + [string]$p.sshUser + '@' + [string]$p.sshHost + ' ' + $remote
    $r = Invoke-NativeCapture $ssh $argLine 18000
    if ($r.timedOut) { return @{ ok = $false; code = 'GUEST_TIMEOUT'; message = '连接客户机 USB 助手超时；请检查虚拟机是否运行、地址/防火墙及客户机助手。'; port = $null; ports = @(); raw = '' } }
    $stdout = [string]$r.stdout; $stderr = [string]$r.stderr; $map = @{}; foreach ($line in ($stdout -split '\r?\n')) { $m = [regex]::Match($line, '^([A-Z_]+)=(.*)$'); if ($m.Success) { $map[$m.Groups[1].Value] = $m.Groups[2].Value.Trim() } }
    $hsg = ''; if ($map.ContainsKey('HSG_ERROR')) { $hsg = [string]$map['HSG_ERROR'] }
    if ($r.exitCode -ne 0 -or $hsg -ne '') {
        $detail = ''; if ($map.ContainsKey('HSG_DETAIL')) { $detail = [string]$map['HSG_DETAIL'] }; if ([string]::IsNullOrWhiteSpace($detail)) { $detail = @((($stderr + [string][char]10 + $stdout) -split '\r?\n') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) } | Select-Object -First 2) -join ' ' }; if ($detail.Length -gt 360) { $detail = $detail.Substring(0, 360) }
        if ($hsg -eq 'usbip_missing') { return @{ ok = $false; code = 'GUEST_USBIP_MISSING'; message = '客户机未安装 usbip 客户端。'; port = $null; ports = @(); raw = $detail } }
        if ($hsg -eq 'vhci_module_unavailable') { return @{ ok = $false; code = 'GUEST_VHCI_UNAVAILABLE'; message = '客户机无法加载 vhci-hcd；请确认内核提供 USB/IP 客户端模块。'; port = $null; ports = @(); raw = $detail } }
        if ($hsg -eq 'attach_failed' -or $hsg -eq 'no_new_port') { return @{ ok = $false; code = 'USB_ATTACH_FAILED'; message = ('客户机 usbip 未能建立新挂接（' + $hsg + '）：' + $detail); port = $null; ports = @(); raw = $detail } }
        if ($hsg -eq 'root_required') { return @{ ok = $false; code = 'GUEST_HELPER_DENIED'; message = '客户机助手未以所需的受限 root 权限运行。'; port = $null; ports = @(); raw = $detail } }
        if ([string]$r.stderr -match 'password|密码') { return @{ ok = $false; code = 'GUEST_HELPER_DENIED'; message = ('客户机拒绝免密调用 USB 助手，请安装助手及受控 sudoers 规则：' + $detail); port = $null; ports = @(); raw = $detail } }
        return @{ ok = $false; code = 'GUEST_HELPER_FAILED'; message = ('客户机 SSH/USB 助手调用失败（退出码 ' + [string]$r.exitCode + '）：' + $detail); port = $null; ports = @(); raw = $detail }
    }
    if ($action -eq 'status') {
        if (-not $map.ContainsKey('READY') -or [string]$map['READY'] -ne '1') { return @{ ok = $false; code = 'GUEST_HELPER_PROTOCOL'; message = '客户机助手没有返回预期的能力标识，请确认安装的是 HyperShellGui 配套版本。'; port = $null; ports = @(); raw = $stdout } }
        $ports = @(); if ($map.ContainsKey('PORTS') -and -not [string]::IsNullOrWhiteSpace([string]$map['PORTS'])) { $ports = @(([string]$map['PORTS'] -split ',') | Where-Object { $_ -match '^[0-9]{1,2}$' }) }; return @{ ok = $true; code = ''; message = '客户机 USB/IP 客户端就绪'; port = $null; ports = $ports; raw = $stdout }
    }
    if ($action -match '^attach [0-9]') {
        if (-not $map.ContainsKey('ATTACHED_PORT') -or [string]$map['ATTACHED_PORT'] -notmatch '^[0-9]{1,2}$') { return @{ ok = $false; code = 'USB_ATTACH_UNCONFIRMED'; message = 'usbip attach 返回成功，但客户机没有报告新占用的端口，无法确认挂接结果。'; port = $null; ports = @(); raw = $stdout } }
        return @{ ok = $true; code = ''; message = '设备已在客户机挂接'; port = [string]$map['ATTACHED_PORT']; ports = @(); raw = $stdout }
    }
    return @{ ok = $false; code = 'GUEST_HELPER_PROTOCOL'; message = '未知客户机助手动作。'; port = $null; ports = @(); raw = $stdout }
}
function Get-UsbSuggestedHost($vm) {
    try { foreach ($ip in @(Get-VMNetworkAdapter -VM $vm -ErrorAction Stop | ForEach-Object { @($_.IPAddresses) })) { $s = [string]$ip; if ($s -match '^(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(\.(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])){3}$' -and $s -notmatch '^(127\.|169\.254\.|0\.)') { return $s } } } catch { }; return $null
}
function Get-AllUsbOwners($store) {
    $owners = @{}; foreach ($entry in $store.profiles.GetEnumerator()) { foreach ($a in @($entry.Value.assignments)) { $id = [guid]::Empty; if ([guid]::TryParse([string]$a.persistedGuid, [ref]$id)) { $owners[$id.ToString('D')] = [string]$entry.Key } } }; return $owners
}
function Get-UsbForwardingStatus($vm) {
    $key = ([guid]$vm.Id).ToString('D'); $store = Read-UsbStore; $snap = Get-UsbHostSnapshot; $p = $store.profiles[$key]; $owners = Get-AllUsbOwners $store
    $result = @{ vmId = [guid]$vm.Id; enabled = $false; configured = $false; hostToolInstalled = [bool]$snap.installed; hostToolVersion = $snap.version; hostMessage = $snap.error; guestReady = $false; guestMessage = $null; guestPorts = $null; sshHost = $null; sshPort = 22; sshUser = $null; keyPath = $null; suggestedSshHost = (Get-UsbSuggestedHost $vm); devices = @() }
    if ($null -ne $p) { $result.configured = $true; $result.enabled = [bool]$p.enabled; $result.sshHost = [string]$p.sshHost; $result.sshPort = [int]$p.sshPort; $result.sshUser = [string]$p.sshUser; $result.keyPath = [string]$p.keyPath }
    $guestPorts = @(); if ($null -ne $p -and [bool]$p.enabled) { $guest = Invoke-UsbGuestAction $p 'status'; $result.guestReady = [bool]$guest.ok; $result.guestMessage = $guest.message; if ($guest.ok) { $guestPorts = @($guest.ports); $result.guestPorts = ($guestPorts -join ','); if ([string]::IsNullOrEmpty($result.guestPorts)) { $result.guestPorts = '无' } } }
    $seen = @{}; $rows = @()
    foreach ($d in @($snap.devices)) {
        $pg = [string]$d.persistedGuid; if ($pg) { $pg = ([guid]::Parse($pg)).ToString('D') }; $owned = $false; $port = $null; if ($p -and $pg) { foreach ($a in @($p.assignments)) { if ([string]$a.persistedGuid -ieq $pg) { $owned = $true; $seen[$pg] = $true; if ($null -ne $guestPorts -and $guestPorts -contains [string]$a.guestPort) { $port = [string]$a.guestPort } } } }
        $ownerKey = $null; if ($pg -and $owners.ContainsKey($pg)) { $ownerKey = [string]$owners[$pg] }; $other = ($null -ne $ownerKey -and $ownerKey -ne $key); $active = ($owned -and [bool]$d.attached -and $null -ne $p -and ([string]$d.clientIPAddress -eq [string]$p.sshHost) -and ($null -ne $port))
        $rows += @{ busId = [string]$d.busId; instanceId = [string]$d.instanceId; description = [string]$d.description; vidPid = [string]$d.vidPid; persistedGuid = $d.persistedGuid; clientIPAddress = $d.clientIPAddress; present = $true; shared = [bool]$d.shared; attached = [bool]$d.attached; ownedByThisVm = $owned; ownedByOtherVm = $other; activeOnThisVm = $active; guestPort = $port }
    }
    if ($null -ne $p) { foreach ($a in @($p.assignments)) { $id = [string]$a.persistedGuid; if (-not $seen.ContainsKey($id)) { $ownerKey = $null; if ($owners.ContainsKey($id)) { $ownerKey = [string]$owners[$id] }; $rows += @{ busId = [string]$a.busId; instanceId = [string]$a.instanceId; description = [string]$a.description; vidPid = ''; persistedGuid = $id; clientIPAddress = $null; present = $false; shared = $true; attached = $false; ownedByThisVm = $true; ownedByOtherVm = ($ownerKey -ne $key); activeOnThisVm = $false; guestPort = $null } } }
    }
    $result.devices = [object[]]$rows; return $result
}

function Find-UsbHostDevice($snapshot, [string]$busId) {
    foreach ($d in @($snapshot.devices)) { if ([string]$d.busId -ieq $busId) { return $d } }; return $null
}
function Find-UsbHostDeviceByGuid($snapshot, [string]$guid) {
    foreach ($d in @($snapshot.devices)) { if ($null -ne $d.persistedGuid -and ([string]$d.persistedGuid -ieq $guid)) { return $d } }; return $null
}
function Find-UsbAssignment($profile, [string]$guid) {
    if ($null -eq $profile) { return $null }; foreach ($entry in @($profile.assignments)) { if ([string]$entry.persistedGuid -ieq $guid) { return $entry } }; return $null
}
function Remove-UsbAssignment($profile, [string]$guid) {
    $kept = @(); foreach ($entry in @($profile.assignments)) { if ([string]$entry.persistedGuid -ine $guid) { $kept += $entry } }; $profile.assignments = [object[]]$kept
}
function Get-UsbNativeDetail($r) {
    $detail = (([string]$r.stderr + ' ' + [string]$r.stdout).Trim() -replace '\s+', ' '); if ($detail.Length -gt 320) { $detail = $detail.Substring(0, 320) }; return $detail
}
function Get-RequiredUsbHost([string]$guidRole = '') {
    $snap = Get-UsbHostSnapshot; if (-not [bool]$snap.installed) { FailOp 'USBIPD_UNAVAILABLE' '未安装 usbipd-win；请在宿主机先安装官方 usbipd-win。' }; if (-not [string]::IsNullOrWhiteSpace([string]$snap.error)) { FailOp 'USBIPD_UNAVAILABLE' ([string]$snap.error) }; return $snap
}
function Invoke-EnableVmUsbForwarding($vm, $a) {
    if ((State-String $vm) -ne 'Running') { FailOp 'INVALID_STATE' '请先启动虚拟机并确认客户机 USB 助手可访问，再启用 USB 转发。' }
    $null = Get-RequiredUsbHost
    $hostAddr = [string](GetArg $a 'sshHost'); $port = [int](GetArg $a 'sshPort'); $user = [string](GetArg $a 'sshUser'); $key = [string](GetArg $a 'keyPath')
    if ($hostAddr -cnotmatch '^(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(\.(25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])){3}$' -or $hostAddr -match '^(127\.|0\.|255\.255\.255\.255$)') { FailOp 'VALIDATION_FAILED' '客户机 SSH 地址不是可用的 IPv4 地址。' }
    if ($port -lt 1 -or $port -gt 65535) { FailOp 'VALIDATION_FAILED' 'SSH 端口必须在 1–65535 之间。' }; if ($user -cnotmatch '^[a-z_][a-z0-9_-]{0,31}$') { FailOp 'VALIDATION_FAILED' 'SSH 用户名格式无效。' }
    if ($key -notmatch '^[A-Za-z]:[\\/]' -or $key.Length -gt 260 -or $key -match '["*?<>|\x00-\x1f]' -or $key.EndsWith('\') -or $key.EndsWith('/')) { FailOp 'VALIDATION_FAILED' 'SSH 私钥路径无效，需为本机绝对路径且不含通配符/引号。' }
    if (-not (Test-Path -LiteralPath $key -PathType Leaf)) { FailOp 'SSH_KEY_MISSING' ('找不到 SSH 私钥文件：' + $key) }
    $key = [IO.Path]::GetFullPath($key); $store = Read-UsbStore; $vmKey = ([guid]$vm.Id).ToString('D'); $old = $store.profiles[$vmKey]; if ($null -ne $old -and [bool]$old.enabled) { FailOp 'RESOURCE_BUSY' '此虚拟机的 USB 转发已经启用；如需更换连接配置，请先停用。' }
    $candidate = @{ enabled = $true; sshHost = $hostAddr; sshPort = $port; sshUser = $user; keyPath = $key; assignments = [object[]]@() }
    $probe = Invoke-UsbGuestAction $candidate 'status'; if (-not [bool]$probe.ok) { FailOp ([string]$probe.code) ('未能启用 ' + [string]$vm.Name + ' 的 USB 转发：' + [string]$probe.message) }
    $store.profiles[$vmKey] = $candidate
    try { Save-UsbStore $store } catch { FailOp 'USB_STATE_SAVE_FAILED' ('客户机已就绪，但 USB 转发配置保存失败：' + $_.Exception.Message) }
    return @{ message = ('已为 ' + [string]$vm.Name + ' 启用 USB 转发；客户机助手就绪，尚未移动任何 USB 设备。'); vmId = [guid]$vm.Id }
}
function Invoke-DisableVmUsbForwarding($vm, $store) {
    $vmKey = ([guid]$vm.Id).ToString('D'); $profile = $store.profiles[$vmKey]; if ($null -eq $profile -or -not [bool]$profile.enabled) { return @{ message = '该虚拟机的 USB 转发未启用；未更改任何设备。' } }
    $remaining = @(); $failed = @(); $released = 0; $count = @($profile.assignments).Count
    if ($count -gt 0) {
        $snap = Get-RequiredUsbHost
        foreach ($assignment in @($profile.assignments)) {
            $guid = ([guid]::Parse([string]$assignment.persistedGuid)).ToString('D'); $r = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000
            if ($r.exitCode -eq 0) { $released++ } else { $after = Get-UsbHostSnapshot; $still = Find-UsbHostDeviceByGuid $after $guid; if ($null -eq $still -and -not [bool]$after.error) { $released++ } else { $remaining += $assignment; $failed += (([string]$assignment.description) + ' [' + [string]$assignment.busId + ']：' + (Get-UsbNativeDetail $r)) } }
        }
    }
    $profile.assignments = [object[]]$remaining
    if ($failed.Count -gt 0) { try { Save-UsbStore $store } catch { }; FailOp 'PARTIAL_FAILURE' ('未能归还全部 USB 设备，已归还 ' + [string]$released + ' 个，仍有 ' + [string]$remaining.Count + ' 个由本机 usbipd 绑定；配置保持启用以便重试。' + ($failed -join '；')) }
    $profile.enabled = $false
    try { Save-UsbStore $store } catch { FailOp 'USB_STATE_SAVE_FAILED' ('设备已归还，但停用状态保存失败：' + $_.Exception.Message) }
    return @{ message = ('已停用 ' + [string]$vm.Name + ' 的 USB 转发；已归还并取消绑定 ' + [string]$released + ' 个由本应用管理的设备。'); vmId = [guid]$vm.Id }
}
function Invoke-ReleaseVmUsbDevice($vm, $a, $store) {
    $vmKey = ([guid]$vm.Id).ToString('D'); $profile = $store.profiles[$vmKey]; $guid = ([guid]::Parse([string](GetArg $a 'persistedGuid'))).ToString('D'); $assignment = Find-UsbAssignment $profile $guid
    if ($null -eq $assignment) { FailOp 'USB_ASSIGNMENT_NOT_FOUND' '此虚拟机没有该 USB 设备的转发记录，请刷新状态。' }
    $snap = Get-RequiredUsbHost; $r = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000
    if ($r.exitCode -ne 0) { $after = Get-UsbHostSnapshot; $still = Find-UsbHostDeviceByGuid $after $guid; if ($null -ne $still -or [bool]$after.error) { FailOp 'USB_RELEASE_FAILED' ('usbipd-win 未能停止转发该设备，记录保持以便重试：' + (Get-UsbNativeDetail $r)) } }
    Remove-UsbAssignment $profile $guid
    try { Save-UsbStore $store } catch { FailOp 'USB_STATE_SAVE_FAILED' ('设备已归还宿主，但更新转发记录失败，请刷新核对：' + $_.Exception.Message) }
    return @{ message = ('已停止转发 ' + [string]$assignment.description + ' 并归还 Windows 宿主；未删除任何设备或驱动。'); vmId = [guid]$vm.Id }
}
function Invoke-AttachVmUsbDevice($vm, $a, $store) {
    if ((State-String $vm) -ne 'Running') { FailOp 'INVALID_STATE' '只有运行中的虚拟机可以挂接 USB 设备。' }
    $vmKey = ([guid]$vm.Id).ToString('D'); $profile = $store.profiles[$vmKey]; if ($null -eq $profile -or -not [bool]$profile.enabled) { FailOp 'USB_NOT_ENABLED' '请先在当前虚拟机启用 USB 转发，再选择设备。' }
    $busId = [string](GetArg $a 'busId'); if ($busId -cnotmatch '^[0-9]{1,3}-[0-9]{1,3}(\.[0-9]{1,2}){0,3}$') { FailOp 'VALIDATION_FAILED' 'USB 总线 ID 无效。' }
    $snap = Get-RequiredUsbHost; $device = Find-UsbHostDevice $snap $busId; if ($null -eq $device) { FailOp 'USB_DEVICE_NOT_FOUND' ('宿主机当前找不到总线 ' + $busId + ' 的 USB 设备，可能已拔出或重新枚举。请刷新。') }
    $owners = Get-AllUsbOwners $store; $guid = ''; if ($null -ne $device.persistedGuid) { $guid = ([guid]::Parse([string]$device.persistedGuid)).ToString('D') }
    if ($guid -and $owners.ContainsKey($guid) -and [string]$owners[$guid] -ne $vmKey) { FailOp 'RESOURCE_BUSY' ('该 USB 设备已分配给其他虚拟机（' + [string]$owners[$guid] + '）；请先在那台虚拟机停止转发。') }
    $existing = $null; if ($guid) { $existing = Find-UsbAssignment $profile $guid }
    $guest = $null
    if ($null -ne $existing) {
        $guest = Invoke-UsbGuestAction $profile 'status'
        if ([bool]$device.attached -and ([string]$device.clientIPAddress -eq [string]$profile.sshHost) -and [bool]$guest.ok -and (@($guest.ports) -contains [string]$existing.guestPort)) { return @{ message = ([string]$device.description + ' 已经转发到 ' + [string]$vm.Name + '（端口 ' + [string]$existing.guestPort + '），没有重复挂接。'); vmId = [guid]$vm.Id } }
        if ([bool]$device.attached -or [bool]$device.shared) {
            if ([bool]$device.attached -and ([string]$device.clientIPAddress -ne [string]$profile.sshHost)) { FailOp 'RESOURCE_BUSY' ('该 USB 设备当前附着在其他客户端（' + [string]$device.clientIPAddress + '），不会抢占。') }
            $ub = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000; if ($ub.exitCode -ne 0) { FailOp 'USB_RECOVERY_FAILED' ('旧的转发记录未能释放，无法重新挂接：' + (Get-UsbNativeDetail $ub)) }
            Remove-UsbAssignment $profile $guid; try { Save-UsbStore $store } catch { FailOp 'USB_STATE_SAVE_FAILED' ('旧记录清理失败：' + $_.Exception.Message) }; $existing = $null; $guid = ''; $snap = Get-RequiredUsbHost; $device = Find-UsbHostDevice $snap $busId; if ($null -eq $device) { FailOp 'USB_DEVICE_NOT_FOUND' '释放旧绑定后找不到该 USB 设备，请刷新后重试。' }
        }
    }
    if ([bool]$device.attached) {
        if ([string]$device.clientIPAddress -ne [string]$profile.sshHost) { FailOp 'RESOURCE_BUSY' ('该 USB 设备已被其他客户端占用（' + [string]$device.clientIPAddress + '）；不会抢占，请先在其所在系统断开。') }
        if ($null -eq $guest) { $guest = Invoke-UsbGuestAction $profile 'status' }; if (-not [bool]$guest.ok) { FailOp 'GUEST_UNAVAILABLE' ('设备当前附着到配置的客户机地址，但无法核对客户机端口：' + [string]$guest.message) }
        $used = @{}; foreach ($otherProfile in $store.profiles.Values) { foreach ($otherAssignment in @($otherProfile.assignments)) { $used[([string]$otherAssignment.guestPort)] = $true } }; $free = $null; foreach ($candidatePort in @($guest.ports)) { if (-not $used.ContainsKey([string]$candidatePort)) { $free = [string]$candidatePort; break } }
        if ($null -eq $free) { FailOp 'RESOURCE_BUSY' '设备已附着到该客户机地址，但客户机没有未登记的新端口可纳管；请先确认手工 USB/IP 连接来源。' }
        if (-not $guid) { FailOp 'USB_ID_UNCONFIRMED' '设备缺少 usbipd 持久化标识，不能安全记录归属。' }
        $profile.assignments = [object[]](@($profile.assignments) + @{ persistedGuid = $guid; busId = [string]$device.busId; instanceId = [string]$device.instanceId; description = [string]$device.description; guestPort = $free })
        try { Save-UsbStore $store } catch { FailOp 'USB_STATE_SAVE_FAILED' ('设备已附着，但纳管记录保存失败：' + $_.Exception.Message) }
        return @{ message = ('已将已附着到 ' + [string]$vm.Name + ' 的 ' + [string]$device.description + ' 纳入管理（客户机端口 ' + $free + '）。'); vmId = [guid]$vm.Id }
    }
    $newlyBound = $false
    if (-not [bool]$device.shared -or -not $guid) {
        $bind = Invoke-NativeCapture ([string]$snap.path) ('bind --busid ' + $busId) 12000; if ($bind.exitCode -ne 0) { FailOp 'USB_BIND_FAILED' ('usbipd-win 绑定设备失败：' + (Get-UsbNativeDetail $bind)) }
        $newlyBound = $true; $snap = Get-UsbHostSnapshot; if ([bool]$snap.error) { FailOp 'USB_STATE_UNCONFIRMED' ('绑定命令已成功，但无法读取新状态：' + [string]$snap.error) }; $device = Find-UsbHostDevice $snap $busId; if ($null -eq $device -or $null -eq $device.persistedGuid) { FailOp 'USB_STATE_UNCONFIRMED' '绑定后找不到持久化设备标识，无法确认归属；请在 usbipd 中核对。' }; $guid = ([guid]::Parse([string]$device.persistedGuid)).ToString('D')
    }
    if ($guid -and $owners.ContainsKey($guid) -and [string]$owners[$guid] -ne $vmKey) { if ($newlyBound) { $null = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000 }; FailOp 'RESOURCE_BUSY' '该 USB 设备已被其他虚拟机的记录占用，未挂接。' }
    $attached = Invoke-UsbGuestAction $profile ('attach ' + $busId)
    if (-not [bool]$attached.ok) {
        $rollback = '原有共享保持不变。'
        if ($newlyBound) { $rb = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000; if ($rb.exitCode -eq 0) { $rollback = '已撤销本次绑定，设备恢复为宿主独占。' } else { $rollback = ('回滚绑定失败，请在 usbipd 中检查 ' + $guid + '：' + (Get-UsbNativeDetail $rb)) } }
        FailOp ([string]$attached.code) ('无法把 ' + [string]$device.description + ' 转发到 ' + [string]$vm.Name + '：' + [string]$attached.message + ' ' + $rollback)
    }
    $port = [string]$attached.port; $confirmed = $false; $last = $null
    for ($i = 0; $i -lt 10; $i++) { Start-Sleep -Milliseconds 180; $last = Get-UsbHostSnapshot; if ([bool]$last.error) { continue }; $current = Find-UsbHostDeviceByGuid $last $guid; if ($null -ne $current -and [bool]$current.attached -and ([string]$current.clientIPAddress -eq [string]$profile.sshHost)) { $confirmed = $true; break } }
    if (-not $confirmed) { $rollback = '共享绑定保留，未登记为已转发。'; if ($newlyBound) { $rb = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000; if ($rb.exitCode -eq 0) { $rollback = '已撤销本次绑定并请求断开客户机连接。' } else { $rollback = '回滚绑定失败，请检查 usbipd。' } }; FailOp 'USB_ATTACH_UNCONFIRMED' ('客户机报告已占用端口 ' + $port + '，但 usbipd-win 没有确认设备附着到 ' + [string]$profile.sshHost + '；' + $rollback) }
    $profile.assignments = [object[]](@($profile.assignments) + @{ persistedGuid = $guid; busId = [string]$device.busId; instanceId = [string]$device.instanceId; description = [string]$device.description; guestPort = $port })
    try { Save-UsbStore $store } catch { $msg = $_.Exception.Message; if ($newlyBound) { $null = Invoke-NativeCapture ([string]$snap.path) ('unbind --guid ' + $guid) 12000 }; FailOp 'USB_STATE_SAVE_FAILED' ('设备已尝试挂接，但无法保存归属记录；已尝试归还设备。请刷新 usbipd 状态核对：' + $msg) }
    return @{ message = ('已将 ' + [string]$device.description + ' [' + [string]$device.vidPid + ', 总线 ' + $busId + '] 转发到 ' + [string]$vm.Name + '；客户机端口 ' + $port + '。该整设备现由来宾占用，Windows 宿主不再使用它。'); vmId = [guid]$vm.Id }
}
function Invoke-UsbWriteOperation([string]$op, [string]$vmId, $a) {
    $vm = Get-TargetVm $vmId; $store = Read-UsbStore
    switch ($op) {
        'EnableVmUsbForwarding' { return Invoke-EnableVmUsbForwarding $vm $a }
        'DisableVmUsbForwarding' { return Invoke-DisableVmUsbForwarding $vm $store }
        'ReleaseVmUsbDevice' { return Invoke-ReleaseVmUsbDevice $vm $a $store }
        'AttachVmUsbDevice' { return Invoke-AttachVmUsbDevice $vm $a $store }
        default { FailOp 'VALIDATION_FAILED' ('未知 USB 写操作：' + $op) }
    }
}

function Invoke-Request($req) {
    $op = [string]$req.op; $vmId = [string]$req.vmId; $a = $req.args; $readOps = @('ListVms','GetVmDetail','GetHostInfo','GetMetrics','ListSnapshots','ListSwitches','GetVmUsbForwarding','GetVmFileLocations','GetDiskConversionRecovery')
    if ($readOps -contains $op) { return Invoke-ReadOperation $op $vmId $a }
    return Invoke-WriteOperation $op $vmId $a
}

try { Import-Module Hyper-V -ErrorAction Stop } catch { Write-Frame @{ ready = $false; errorCode = 'MODULE_UNAVAILABLE'; errorMessage = ('无法导入 Hyper-V 模块：' + $_.Exception.Message) }; exit 1 }
Invoke-PendingConversionRecovery
Write-Frame @{ ready = $true; protocol = '1.0' }
$isAdministrator = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
while ($true) {
    $line = [Console]::In.ReadLine(); if ($null -eq $line) { break }; if ([string]::IsNullOrWhiteSpace($line)) { continue }
    $reqId = ''; $op = ''
    try { $req = $line | ConvertFrom-Json; $reqId = [string]$req.id; $op = [string]$req.op; if (-not $isAdministrator) { FailOp 'ACCESS_DENIED' 'Hyper-V 后端需要管理员权限。请通过界面授权启动提权助手，不要直接以普通权限运行宿主。' }; $data = Invoke-Request $req; Write-Frame @{ id = $reqId; ok = $true; data = $data } }
    catch {
        $raw = $_.Exception.Message; $code = 'BACKEND_ERROR'; $message = $raw
        if ($raw -match '(?s)^([A-Z_]+)\|(.*)$') { $code = $Matches[1]; $message = $Matches[2] }
        elseif ($raw -match 'authorization policy|required permission|Access is denied|拒绝访问|not authorized') { $code = 'ACCESS_DENIED'; $message = 'Hyper-V 拒绝了操作：管理员权限或策略不足。' }
        elseif ($raw -match 'Unable to find|not found|cannot be found|does not exist|could not be located') { $code = 'VM_NOT_FOUND'; $message = ('找不到对象或资源：' + $raw) }
        elseif ($raw -match 'not in a state|invalid state|cannot be performed|not allowed in|is not running|already exists|already running') { $code = 'INVALID_STATE'; $message = ('Hyper-V 拒绝当前状态下的操作：' + $raw) }
        $details = $_.Exception.ToString(); try { Write-Frame @{ id = $reqId; ok = $false; errorCode = $code; errorMessage = $message; technicalDetails = $details; outcomeUnknown = $false } } catch { }
    }
}
