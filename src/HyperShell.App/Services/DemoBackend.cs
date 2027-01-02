using System.IO;
using System.Text.Json;
using HyperShell.Contracts;

namespace HyperShell.App.Services;

public sealed class DemoBackend : IBackendClient
{
    readonly Dictionary<Guid, VmDetail> _vms = new();
    readonly List<SnapshotInfo> _snapshots = new();
    readonly List<SwitchInfo> _switches = new();
    readonly HashSet<Guid> _demoUsbEnabled = new();
    readonly Dictionary<Guid, string> _demoUsbAssigned = new();
    readonly Dictionary<Guid, string> _demoConfigRoots = new();
    readonly HashSet<string> _demoConvertedPaths = new(StringComparer.OrdinalIgnoreCase);
    const string DemoUsbGuid = "11111111-1111-4111-8111-111111111111";
    int _tick;
    public string ModeName => "演示数据 · 不连接真实 Hyper-V";
    public bool IsConnected { get; private set; }

    public DemoBackend() { Seed(); }
    public Task ConnectAsync(CancellationToken ct = default) { IsConnected = true; return Task.CompletedTask; }
    public ValueTask DisposeAsync() { IsConnected = false; return ValueTask.CompletedTask; }

    void Seed()
    {
        var s1 = new SwitchInfo { Id = Guid.NewGuid(), Name = "Default Switch", SwitchType = "Internal", Notes = "Hyper-V 默认 NAT 交换机", AllowManagementOS = true, ConnectedVmCount = 2 };
        var s2 = new SwitchInfo { Id = Guid.NewGuid(), Name = "Lab-Trunk", SwitchType = "Private", Notes = "隔离实验网络", AllowManagementOS = false, ConnectedVmCount = 1 };
        _switches.AddRange(new[] { s1, s2 });
        AddDemo("Win11-Dev", VmPowerState.Running, 2, 8192, 4, s1.Name, "Win11-Dev.vhdx", 80, "桌面应用与 WPF 开发环境", @"D:\Hyper-V\Win11-Dev\Virtual Hard Disks\Win11-Dev.vhdx");
        AddDemo("Ubuntu-24.04-Lab", VmPowerState.Running, 2, 6144, 4, s2.Name, "Ubuntu-24.04-Lab.vhdx", 48, "Linux 构建与容器实验", @"D:\Hyper-V\Ubuntu-Lab\Ubuntu-24.04-Lab.vhdx");
        AddDemo("SQL-Server-2022", VmPowerState.Paused, 2, 12288, 6, s1.Name, "SQL-Server-2022.vhdx", 120, "数据库性能实验（已暂停）", @"D:\Hyper-V\SQL2022\SQL-Server-2022.vhdx");
        AddDemo("Windows10-Base", VmPowerState.Off, 2, 4096, 2, "", "Windows10-Base.vhdx", 64, "干净基准镜像，保留做差分实验", @"D:\Hyper-V\Win10-Base\Windows10-Base.vhdx");
        AddDemo("Legacy-2008-Test", VmPowerState.Saved, 1, 2048, 1, s2.Name, "Legacy-2008-Test.vhd", 30, "第 1 代兼容性验证（已保存状态）", @"D:\Hyper-V\Legacy\Legacy-2008-Test.vhd");
        foreach (var vm in _vms.Values) { if (vm.State == VmPowerState.Running) { vm.Heartbeat = "OK"; } }
        var target = _vms.Values.First(v => v.Name == "Win11-Dev");
        var t0 = DateTimeOffset.Now.AddDays(-4);
        _snapshots.Add(new SnapshotInfo { Id = Guid.NewGuid(), VmId = target.Id, Name = "Clean install", SnapshotType = "Standard", CreatedAt = t0.ToString("o") });
        _snapshots.Add(new SnapshotInfo { Id = Guid.NewGuid(), VmId = target.Id, Name = "Before SDK update", SnapshotType = "Production", CreatedAt = t0.AddDays(2).ToString("o") });
    }

    void AddDemo(string name, VmPowerState state, int generation, long memoryMb, int cpu, string switchName, string diskFile, long diskGb, string notes, string diskPath)
    {
        var id = Guid.NewGuid(); var bytes = memoryMb * 1024 * 1024;
        var d = new VmDetail { Id = id, Name = name, State = state, RawState = state.ToString(), Generation = generation, ProcessorCount = cpu, MemoryAssignedBytes = state == VmPowerState.Off ? 0 : bytes, MemoryDemandBytes = state == VmPowerState.Running ? bytes * 7 / 10 : 0, Uptime = state == VmPowerState.Running ? "02:14:37" : "", Notes = notes, Status = "Operating normally", Heartbeat = state == VmPowerState.Running ? "OK" : null, HostName = "DEMO-HOST", Version = "10.0", ProcessorDescription = "Hyper-V 虚拟处理器", Memory = new VmMemoryInfo { DynamicEnabled = false, StartupBytes = bytes, MinimumBytes = bytes, MaximumBytes = bytes, AssignedBytes = state == VmPowerState.Off ? 0 : bytes, DemandBytes = state == VmPowerState.Running ? bytes * 7 / 10 : 0, BufferPercent = 20 } };
        d.Adapters.Add(new VmAdapterInfo { Id = "NIC-1", Name = "NIC-1", SwitchName = switchName, Connected = !string.IsNullOrEmpty(switchName), MacAddress = "00-15-5D-01-02-0" + _vms.Count });
        var legacyVhd = diskFile.EndsWith(".vhd", StringComparison.OrdinalIgnoreCase);
        var actualGb = legacyVhd ? diskGb : Math.Round(diskGb * 0.42, 1);
        d.Disks.Add(new VmDiskInfo { Path = diskPath, ControllerType = generation == 2 ? "SCSI" : "IDE", ControllerNumber = 0, ControllerLocation = 0, VhdFormat = legacyVhd ? "VHD" : "VHDX", VhdType = legacyVhd ? "Fixed" : "Dynamic", VirtualSizeBytes = diskGb * 1024L * 1024 * 1024, FileSizeBytes = (long)(actualGb * 1024 * 1024 * 1024) });
        d.Dvds.Add(new VmDvdInfo { ControllerType = "IDE", ControllerNumber = generation == 2 ? 1 : 0, ControllerLocation = generation == 2 ? 0 : 1, Path = null });
        d.IntegrationServices.Add(new VmIntegrationInfo { Name = "Heartbeat", Enabled = true, Running = state == VmPowerState.Running, Healthy = state == VmPowerState.Running });
        d.IntegrationServices.Add(new VmIntegrationInfo { Name = "Key-Value Pair Exchange", Enabled = true, Running = state == VmPowerState.Running, Healthy = state == VmPowerState.Running });
        if (generation == 2) d.BootOrder.AddRange(new[] { "Hard Drive", "DVD Drive", "Network Adapter" }); else d.BootOrder.AddRange(new[] { "CD", "IDE", "LegacyNetworkAdapter" });
        _demoConfigRoots[id] = Path.Combine(@"D:\Hyper-V", name);
        _vms[id] = d;
    }

    static VmSummary Summary(VmDetail d) => new() { Id = d.Id, Name = d.Name, State = d.State, RawState = d.RawState, Generation = d.Generation, ProcessorCount = d.ProcessorCount, MemoryAssignedBytes = d.MemoryAssignedBytes, MemoryDemandBytes = d.MemoryDemandBytes, Uptime = d.Uptime, Notes = d.Notes, Status = d.Status, Heartbeat = d.Heartbeat };
    static ResponseEnvelope Ok(string id, object data) => new() { RequestId = id, Success = true, Data = JsonSerializer.SerializeToElement(data, JsonDefaults.Options) };
    static ResponseEnvelope Err(string id, string code, string msg) => new() { RequestId = id, Success = false, ErrorCode = code, ErrorMessage = msg };
    VmDetail? Find(string? vmId) => Guid.TryParse(vmId, out var id) && _vms.TryGetValue(id, out var vm) ? vm : null;

    public Task<ResponseEnvelope> SendAsync(RequestEnvelope r, CancellationToken ct = default)
    {
        var a = r.Arguments; var id = r.RequestId; var op = r.Operation;
        try
        {
            switch (op)
            {
                case OperationId.ListVms: return Task.FromResult(Ok(id, new VmListResult { Vms = _vms.Values.OrderBy(v => v.Name).Select(Summary).ToList() }));
                case OperationId.GetVmDetail: { var vm = Find(r.VmId); return Task.FromResult(vm is null ? Err(id, "VM_NOT_FOUND", "找不到虚拟机") : Ok(id, vm)); }
                case OperationId.GetHostInfo:
                    var vals = _vms.Values.ToList(); var hi = new HostInfo { HostName = "DEMO-HOST", HyperVVersion = "10.0 (演示)", LogicalProcessorCount = Environment.ProcessorCount, TotalMemoryBytes = 32L * 1024 * 1024 * 1024, AvailableMemoryBytes = 12L * 1024 * 1024 * 1024, TotalVms = vals.Count, RunningVms = vals.Count(v => v.State == VmPowerState.Running), PausedVms = vals.Count(v => v.State == VmPowerState.Paused), SavedVms = vals.Count(v => v.State == VmPowerState.Saved), OffVms = vals.Count(v => v.State == VmPowerState.Off), VirtualMachinePath = @"D:\Hyper-V\Virtual Machines", VirtualHardDiskPath = @"D:\Hyper-V\Virtual Hard Disks", EnhancedSessionModeEnabled = true };
                    return Task.FromResult(Ok(id, hi));
                case OperationId.ListSnapshots: return Task.FromResult(Ok(id, new SnapshotListResult { Snapshots = _snapshots.Where(s => s.VmId.ToString() == r.VmId).OrderBy(s => s.CreatedAt).ToList() }));
                case OperationId.ListSwitches: return Task.FromResult(Ok(id, new SwitchListResult { Switches = _switches.ToList() }));
                case OperationId.GetVmUsbForwarding:
                    var uvm = Find(r.VmId); if (uvm is null) return Task.FromResult(Err(id, "VM_NOT_FOUND", "找不到虚拟机"));
                    var uenabled = _demoUsbEnabled.Contains(uvm.Id); var uassigned = _demoUsbAssigned.TryGetValue(uvm.Id, out var assignedId) && assignedId == DemoUsbGuid;
                    var us = new VmUsbForwardingStatus { VmId = uvm.Id, Enabled = uenabled, Configured = uenabled, HostToolInstalled = true, HostToolVersion = "5.3.0（演示）", GuestReady = uenabled, GuestMessage = uenabled ? "演示客户机 USB/IP 就绪" : null, GuestPorts = uassigned ? "00" : "无", SshHost = uenabled ? "192.0.2.80" : null, SshUser = uenabled ? "lab" : null, SshPort = 22, KeyPath = uenabled ? @"C:\Users\Lab\.ssh\id_ed25519" : null, SuggestedSshHost = "192.0.2.80" };
                    us.Devices.Add(new VmUsbDeviceInfo { BusId = "3-4", InstanceId = "USB\\VID_18D1&PID_0006\\DEMO00000001", Description = "T153 ADB+RNDIS（演示设备）", VidPid = "18d1:0006", PersistedGuid = uassigned ? DemoUsbGuid : null, ClientIPAddress = uassigned ? "192.0.2.80" : null, Present = true, Shared = uassigned, Attached = uassigned, OwnedByThisVm = uassigned, ActiveOnThisVm = uassigned, GuestPort = uassigned ? "00" : null });
                    us.Devices.Add(new VmUsbDeviceInfo { BusId = "2-7", InstanceId = "USB\\VID_1D6B&PID_0002\\DEMO2", Description = "USB 调试接口（演示设备）", VidPid = "1d6b:0002", Present = true });
                    return Task.FromResult(Ok(id, us));
                case OperationId.GetVmFileLocations:
                    { var fvm = Find(r.VmId); if (fvm is null) return Task.FromResult(Err(id, "VM_NOT_FOUND", "找不到虚拟机")); var root = _demoConfigRoots[fvm.Id]; var cfg = root + @"\Virtual Machines\" + fvm.Id.ToString("D").ToUpperInvariant() + ".VMCX"; return Task.FromResult(Ok(id, new VmFileLocations { VmId = fvm.Id, Name = fvm.Name, StorageRoot = root, ConfigurationPath = cfg, ConfigurationDirectory = Path.GetDirectoryName(cfg)!, DiskPaths = fvm.Disks.Select(d => d.Path).ToList(), SnapshotCount = _snapshots.Count(x => x.VmId == fvm.Id) })); }
                case OperationId.GetDiskConversionRecovery: return Task.FromResult(Ok(id, new DiskConversionRecoveryResult { Status = "none", Message = "演示模式不读取本机转换恢复记录。" }));
                case OperationId.GetImageConverterStatus: return Task.FromResult(Ok(id, DemoImageStatus()));
                case OperationId.InspectImageFile: return Task.FromResult(DemoInspectImage(id, ArgReader.String(r.Arguments, "sourcePath") ?? ""));
                case OperationId.GetMetrics:
                    _tick++; var list = new List<VmMetricSample>(); var rnd = new Random(_tick * 7919);
                    foreach (var v in _vms.Values.Where(x => x.State == VmPowerState.Running)) { var cpu = Math.Round(8 + rnd.NextDouble() * Math.Min(55, v.ProcessorCount * 22), 1); list.Add(new VmMetricSample { VmId = v.Id, Sample = new MetricSample { Timestamp = DateTimeOffset.Now, CpuPercent = cpu, AssignedMemoryBytes = v.Memory.RemainingOrAssigned(), DemandMemoryBytes = (long)(v.Memory.StartupBytes * (0.55 + rnd.NextDouble() * 0.3)), DiskReadBytesPerSec = 2_000_000 + rnd.NextDouble() * 38_000_000, DiskWriteBytesPerSec = 400_000 + rnd.NextDouble() * 9_000_000, NetworkBytesPerSec = 20_000 + rnd.NextDouble() * 4_000_000, Heartbeat = "OK" } }); }
                    return Task.FromResult(Ok(id, new MetricsResult { Samples = list }));
                default: return Task.FromResult(HandleWrite(r));
            }
        }
        catch (Exception ex) { return Task.FromResult(Err(id, "BACKEND_ERROR", ex.Message)); }
    }

    ImageConverterStatus DemoImageStatus() => new() { EngineName = "qemu-img（演示）", Available = true, EngineVersion = "演示模拟器", Message = "演示模式：只模拟通用映像检测与转换，不调用真实 qemu-img，也不读写映像文件。", SourceFormats = new[] { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw" }, TargetFormats = new[] { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw" }, DeepVerificationAvailable = true };
    static string DemoImageFormat(string path) => Path.GetExtension(path).ToLowerInvariant() switch { ".vhd" => "vhd", ".vhdx" => "vhdx", ".vdi" => "vdi", ".vmdk" => "vmdk", ".qcow2" => "qcow2", ".raw" or ".img" => "raw", _ => "" };
    static (long Virtual, long Actual) DemoImageSizes(string format) => format switch { "raw" => (32L * 1024 * 1024 * 1024, 32L * 1024 * 1024 * 1024), "vdi" => (48L * 1024 * 1024 * 1024, 18L * 1024 * 1024 * 1024), "vmdk" => (64L * 1024 * 1024 * 1024, 23L * 1024 * 1024 * 1024), "qcow2" => (40L * 1024 * 1024 * 1024, 12L * 1024 * 1024 * 1024), "vhd" or "vhdx" => (64L * 1024 * 1024 * 1024, 26L * 1024 * 1024 * 1024), _ => (0L, 0L) };
    ResponseEnvelope DemoInspectImage(string id, string path)
    {
        if (!InputRules.IsLocalAbsolutePath(path)) return Err(id, "IMAGE_INVALID_SOURCE", "源映像必须是本机绝对路径，不能是 UNC 或包含 .."); var fmt = DemoImageFormat(path); var sizes = DemoImageSizes(fmt); var name = Path.GetFileName(path); var lower = name.ToLowerInvariant();
        if (fmt.Length == 0) return Ok(id, new ImageFileInfo { Path = path, Exists = true, Format = "unknown", ActualSizeBytes = 4096, Eligible = false, Reason = "演示：不支持的映像格式。", EngineVersion = "演示模拟器" });
        var encrypted = lower.Contains("encrypt") || lower.Contains("加密"); var backing = lower.Contains("backing") || lower.Contains("parent") || lower.Contains("snapshot"); var reason = encrypted ? "演示：检测到加密映像；首版不支持需要密码或密钥的磁盘。" : backing ? "演示：检测到父盘或 backing 链；首版只转换自包含的独立映像。" : "";
        return Ok(id, new ImageFileInfo { Path = path, Exists = true, Format = fmt, VirtualSizeBytes = sizes.Virtual, ActualSizeBytes = sizes.Actual, HasBackingFile = backing, Encrypted = encrypted, Eligible = reason.Length == 0, Reason = reason, EngineVersion = "演示模拟器" });
    }
    ResponseEnvelope DemoConvertImage(string id, IReadOnlyDictionary<string, System.Text.Json.JsonElement>? a)
    {
        var source = ArgReader.String(a, "sourcePath") ?? ""; var destination = ArgReader.String(a, "destinationPath") ?? ""; var target = ArgReader.String(a, "targetFormat") ?? ""; var verify = ArgReader.Bool(a, "verify") ?? true;
        if (!InputRules.IsLocalAbsolutePath(source) || !InputRules.IsLocalAbsolutePath(destination)) return Err(id, "VALIDATION_FAILED", "演示：源和目标必须是本机绝对路径。"); if (!ImageConversionFormats.IsTargetFormat(target)) return Err(id, "VALIDATION_FAILED", "演示：不支持的目标格式。"); if (!ImageConversionFormats.TargetExtensionMatches(target, destination)) return Err(id, "VALIDATION_FAILED", "演示：目标扩展名与所选格式不一致。"); if (source.Equals(destination, StringComparison.OrdinalIgnoreCase)) return Err(id, "VALIDATION_FAILED", "演示：目标不能与源是同一个文件。");
        var inspected = DemoInspectImage(id, source); if (!inspected.Success) return inspected; var info = inspected.Data!.Value.Deserialize<ImageFileInfo>(JsonDefaults.Options)!; if (!info.Eligible) return Err(id, info.HasBackingFile ? "IMAGE_HAS_BACKING" : info.Encrypted ? "IMAGE_ENCRYPTED" : "IMAGE_UNSUPPORTED", info.Reason); if (_demoConvertedPaths.Contains(destination)) return Err(id, "IMAGE_DESTINATION_EXISTS", "演示：目标文件已存在（此前已由演示转换生成）。");
        _demoConvertedPaths.Add(destination); var (tv, ta) = DemoImageSizes(target); var targetActual = target == "raw" ? info.VirtualSizeBytes : Math.Max(16L * 1024 * 1024, Math.Min(info.ActualSizeBytes * 9 / 10, info.VirtualSizeBytes)); var verifiedText = verify ? "已完成完整内容比较（演示）。" : "未执行完整内容比较（演示）。";
        return Ok(id, new ImageConversionResult { Message = "已将独立映像从 " + info.Format.ToUpperInvariant() + " 转换为 " + target.ToUpperInvariant() + "（演示，不读写真实文件）。源文件保留，未修改或注册任何虚拟机。" + verifiedText, SourcePath = source, DestinationPath = destination, SourceFormat = info.Format, TargetFormat = target, VirtualSizeBytes = info.VirtualSizeBytes, SourceActualBytes = info.ActualSizeBytes, DestinationActualBytes = targetActual, SourceRetained = true, DeepVerified = verify, EngineVersion = "演示模拟器" });
    }

    ResponseEnvelope HandleWrite(RequestEnvelope r)
    {
        var op = r.Operation; var a = r.Arguments; var id = r.RequestId; if (op == OperationId.ConvertImageFile) return DemoConvertImage(id, a); var vm = Find(r.VmId);
        if (op == OperationId.CreateSwitch) { var n = ArgReader.String(a, "name")!; if (_switches.Any(s => s.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) return Err(id, "RESOURCE_BUSY", "已有同名虚拟交换机"); _switches.Add(new SwitchInfo { Id = Guid.NewGuid(), Name = n, SwitchType = ArgReader.String(a, "switchType") ?? "Private", Notes = ArgReader.String(a, "notes") ?? "", AllowManagementOS = ArgReader.Bool(a, "allowManagementOS") ?? false }); return Ok(id, new MessageResult { Message = "虚拟交换机已创建" }); }
        if (op == OperationId.UpdateSwitch) { var sw = _switches.FirstOrDefault(s => s.Name == ArgReader.String(a, "switchName")); if (sw is null) return Err(id, "VM_NOT_FOUND", "找不到虚拟交换机"); if (a?.ContainsKey("notes") == true) sw.Notes = ArgReader.String(a, "notes") ?? ""; if (ArgReader.Bool(a, "allowManagementOS") is bool am) sw.AllowManagementOS = am; return Ok(id, new MessageResult { Message = "虚拟交换机设置已更新" }); }
        if (op == OperationId.DeleteSwitch) { var sw = _switches.FirstOrDefault(s => s.Name == ArgReader.String(a, "switchName")); if (sw is null) return Err(id, "VM_NOT_FOUND", "找不到虚拟交换机"); if (sw.ConnectedVmCount > 0) return Err(id, "RESOURCE_BUSY", "仍有虚拟机适配器连接到此交换机"); _switches.Remove(sw); return Ok(id, new MessageResult { Message = "虚拟交换机已删除" }); }
        if (op == OperationId.CreateVm)
        {
            var n = ArgReader.String(a, "name")!; if (_vms.Values.Any(v => v.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) return Err(id, "RESOURCE_BUSY", "已有同名虚拟机"); var g = new VmDetail { Id = Guid.NewGuid(), Name = n, State = VmPowerState.Off, RawState = "Off", Generation = ArgReader.Int(a, "generation") ?? 2, ProcessorCount = ArgReader.Int(a, "cpu") ?? 2, Notes = "", Status = "Operating normally", Version = "10.0", HostName = "DEMO-HOST", ProcessorDescription = "Hyper-V 虚拟处理器" }; var bytes = (ArgReader.Long(a, "memoryMB") ?? 1024) * 1024 * 1024; g.Memory = new VmMemoryInfo { StartupBytes = bytes, MinimumBytes = bytes, MaximumBytes = bytes, BufferPercent = 20 }; g.Adapters.Add(new VmAdapterInfo { Id = "NIC-1", Name = "NIC-1", SwitchName = ArgReader.String(a, "switchName") ?? "", Connected = !string.IsNullOrEmpty(ArgReader.String(a, "switchName")), MacAddress = "00-15-5D-DE-MO-00" }); var dm = ArgReader.String(a, "diskMode"); if (dm is "newDynamic" or "newFixed" or "attach") g.Disks.Add(new VmDiskInfo { Path = ArgReader.String(a, "diskPath") ?? "", ControllerType = g.Generation == 2 ? "SCSI" : "IDE", ControllerNumber = 0, ControllerLocation = 0 }); g.Dvds.Add(new VmDvdInfo { ControllerType = "IDE", ControllerNumber = g.Generation == 2 ? 1 : 0, ControllerLocation = g.Generation == 2 ? 0 : 1, Path = string.IsNullOrEmpty(ArgReader.String(a, "isoPath")) ? null : ArgReader.String(a, "isoPath") }); g.IntegrationServices.Add(new VmIntegrationInfo { Name = "Heartbeat", Enabled = true }); if (g.Generation == 2) g.BootOrder.AddRange(new[] { "Hard Drive", "DVD Drive", "Network Adapter" }); else g.BootOrder.AddRange(new[] { "CD", "IDE", "LegacyNetworkAdapter" }); _vms[g.Id] = g; return Ok(id, new MessageResult { Message = "空白虚拟机已创建（演示）", VmId = g.Id });
        }
        if (op == OperationId.ImportVm) { var n = ArgReader.String(a, "newName")!; if (_vms.Values.Any(v => v.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) return Err(id, "RESOURCE_BUSY", "已有同名虚拟机"); AddDemo(n, VmPowerState.Off, 2, 4096, 2, "", n + ".vhdx", 40, "从导出包导入（演示）", (ArgReader.String(a, "destinationRoot") ?? @"D:\Hyper-V") + "\\" + n + "\\VirtualHardDisks\\" + n + ".vhdx"); var nv = _vms.Values.First(v => v.Name == n); return Ok(id, new MessageResult { Message = "已作为新虚拟机导入（演示）", NewVmId = nv.Id }); }
        if (op == OperationId.SetHostPaths) return Ok(id, new MessageResult { Message = "默认路径已更新（演示）" });
        if (op == OperationId.SetEnhancedSessionMode) return Ok(id, new MessageResult { Message = "增强会话模式设置已更新（演示）" });
        if (vm is null) return Err(id, "VM_NOT_FOUND", "找不到虚拟机，请刷新列表");
        if (op == OperationId.EnableVmUsbForwarding) { if (vm.State != VmPowerState.Running) return Err(id, "INVALID_STATE", "演示：请先启动虚拟机"); _demoUsbEnabled.Add(vm.Id); return Ok(id, new MessageResult { Message = "已启用 USB 转发（演示）；没有移动真实 USB 设备。", VmId = vm.Id }); }
        if (op == OperationId.DisableVmUsbForwarding) { _demoUsbEnabled.Remove(vm.Id); _demoUsbAssigned.Remove(vm.Id); return Ok(id, new MessageResult { Message = "已停用 USB 转发并归还演示设备。", VmId = vm.Id }); }
        if (op == OperationId.AttachVmUsbDevice) { if (!_demoUsbEnabled.Contains(vm.Id)) return Err(id, "USB_NOT_ENABLED", "请先启用 USB 转发"); if (ArgReader.String(a, "busId") != "3-4") return Err(id, "USB_DEVICE_NOT_FOUND", "演示：找不到该 USB 设备"); _demoUsbAssigned[vm.Id] = DemoUsbGuid; return Ok(id, new MessageResult { Message = "已将 T153 ADB+RNDIS（演示）转发到 " + vm.Name + "。", VmId = vm.Id }); }
        if (op == OperationId.ReleaseVmUsbDevice) { if (!_demoUsbAssigned.TryGetValue(vm.Id, out var held) || held != ArgReader.String(a, "persistedGuid")) return Err(id, "USB_ASSIGNMENT_NOT_FOUND", "演示：没有该转发记录"); _demoUsbAssigned.Remove(vm.Id); return Ok(id, new MessageResult { Message = "已停止转发并归还演示设备。", VmId = vm.Id }); }
        if (op == OperationId.MoveVm)
        {
            if (RequireOff(vm.State) is { } em) return em;
            if (_snapshots.Any(x => x.VmId == vm.Id)) return Err(id, "INVALID_STATE", "演示：移动要求没有检查点");
            var targetInput = ArgReader.String(a, "destinationPath");
            if (!InputRules.IsLocalDirectoryPath(targetInput)) return Err(id, "VALIDATION_FAILED", "演示：目标必须是一个完整的本机目录路径");
            string target;
            try { target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetInput!)); } catch { return Err(id, "PATH_INVALID", "演示：目标路径无效"); }
            var current = Path.TrimEndingDirectorySeparator(_demoConfigRoots[vm.Id]);
            if (string.Equals(current, target, StringComparison.OrdinalIgnoreCase)) return Err(id, "VALIDATION_FAILED", "新位置与当前位置相同");
            if (target.StartsWith(current + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase) && !string.Equals(Path.GetDirectoryName(target), current, StringComparison.OrdinalIgnoreCase)) return Err(id, "PATH_INVALID", "演示：只能直接在当前存储根目录下新建一个子文件夹");
            if (_demoConfigRoots.Values.Any(x => string.Equals(Path.TrimEndingDirectorySeparator(x), target, StringComparison.OrdinalIgnoreCase))) return Err(id, "RESOURCE_BUSY", "演示：另一个虚拟机已使用该目录");
            _demoConfigRoots[vm.Id] = target;
            foreach (var disk in vm.Disks) disk.Path = Path.Combine(target, "Virtual Hard Disks", Path.GetFileName(disk.Path));
            return Ok(id, new MessageResult { Message = "虚拟机文件已移动（演示，未操作真实文件）", VmId = vm.Id, MovedTo = target, MovedDisks = vm.Disks.Select(x => x.Path).ToList() });
        }
        var st = vm.State;
        switch (op)
        {
            case OperationId.StartVm: if (st is not (VmPowerState.Off or VmPowerState.Saved)) return Bad(); vm.State = VmPowerState.Running; vm.RawState = "Running"; vm.MemoryAssignedBytes = vm.Memory.StartupBytes; vm.Uptime = "00:00:01"; vm.Heartbeat = "OK"; break;
            case OperationId.ShutdownVm: if (st != VmPowerState.Running) return Bad(); vm.State = VmPowerState.Off; vm.MemoryAssignedBytes = 0; vm.Uptime = ""; vm.Heartbeat = null; break;
            case OperationId.TurnOffVm: if (st == VmPowerState.Off) return Bad(); vm.State = VmPowerState.Off; vm.MemoryAssignedBytes = 0; vm.Uptime = ""; vm.Heartbeat = null; break;
            case OperationId.SuspendVm: if (st != VmPowerState.Running) return Bad(); vm.State = VmPowerState.Paused; vm.Heartbeat = null; break;
            case OperationId.ResumeVm: if (st != VmPowerState.Paused) return Bad(); vm.State = VmPowerState.Running; vm.Heartbeat = "OK"; break;
            case OperationId.ResetVm: if (st != VmPowerState.Running) return Bad(); vm.Uptime = "00:00:01"; break;
            case OperationId.SaveVm: if (st is not (VmPowerState.Running or VmPowerState.Paused)) return Bad(); vm.State = VmPowerState.Saved; vm.RawState = "Saved"; vm.Heartbeat = null; vm.Uptime = ""; break;
            case OperationId.DiscardSavedState: if (st != VmPowerState.Saved) return Bad(); vm.State = VmPowerState.Off; vm.RawState = "Off"; vm.MemoryAssignedBytes = 0; break;
            case OperationId.SetVmNotes: vm.Notes = ArgReader.String(a, "notes") ?? ""; break;
            case OperationId.RenameVm: if (RequireOff(st) is { } e1) return e1; vm.Name = ArgReader.String(a, "name")!; break;
            case OperationId.SetVmCpu: if (RequireOff(st) is { } e2) return e2; vm.ProcessorCount = ArgReader.Int(a, "count") ?? vm.ProcessorCount; break;
            case OperationId.SetVmMemory: if (RequireOff(st) is { } e3) return e3; var dyn = ArgReader.Bool(a, "dynamic") ?? false; vm.Memory.DynamicEnabled = dyn; vm.Memory.StartupBytes = (ArgReader.Long(a, "startupMB") ?? 1024) * 1024 * 1024; vm.Memory.MinimumBytes = (ArgReader.Long(a, "minimumMB") ?? 512) * 1024 * 1024; vm.Memory.MaximumBytes = (ArgReader.Long(a, "maximumMB") ?? 4096) * 1024 * 1024; vm.Memory.BufferPercent = ArgReader.Int(a, "buffer") ?? 20; break;
            case OperationId.AddVmNic: if (RequireOff(st) is { } e4) return e4; vm.Adapters.Add(new VmAdapterInfo { Id = "NIC-" + (vm.Adapters.Count + 1), Name = "NIC-" + (vm.Adapters.Count + 1), SwitchName = ArgReader.String(a, "switchName") ?? "", Connected = !string.IsNullOrEmpty(ArgReader.String(a, "switchName")), MacAddress = "00-15-5D-DE-00-01" }); break;
            case OperationId.RemoveVmNic: if (RequireOff(st) is { } e5) return e5; vm.Adapters.RemoveAll(x => x.Name == ArgReader.String(a, "adapterName")); break;
            case OperationId.ConnectVmNic: if (RequireOff(st) is { } e6) return e6; { var nic = vm.Adapters.FirstOrDefault(x => x.Name == ArgReader.String(a, "adapterName")); if (nic is null) return Err(id, "VM_NOT_FOUND", "找不到指定网络适配器"); nic.SwitchName = ArgReader.String(a, "switchName") ?? ""; nic.Connected = true; break; }
            case OperationId.DisconnectVmNic: if (RequireOff(st) is { } e7) return e7; { var nic = vm.Adapters.FirstOrDefault(x => x.Name == ArgReader.String(a, "adapterName")); if (nic is null) return Err(id, "VM_NOT_FOUND", "找不到指定网络适配器"); nic.SwitchName = ""; nic.Connected = false; break; }
            case OperationId.AddVmDisk: if (RequireOff(st) is { } e8) return e8; vm.Disks.Add(new VmDiskInfo { Path = ArgReader.String(a, "path")!, ControllerType = "SCSI", ControllerNumber = 0, ControllerLocation = vm.Disks.Count, VhdFormat = "VHDX", VhdType = "Dynamic", FileSizeBytes = 4L * 1024 * 1024 * 1024 }); break;
            case OperationId.CreateAndAttachVmDisk: if (RequireOff(st) is { } e9) return e9; { var isDynamic = ArgReader.Bool(a, "dynamic") ?? false; var createdSize = (long)((ArgReader.Double(a, "sizeGB") ?? 1) * 1024 * 1024 * 1024); vm.Disks.Add(new VmDiskInfo { Path = ArgReader.String(a, "path")!, ControllerType = "SCSI", ControllerNumber = 0, ControllerLocation = vm.Disks.Count, VhdFormat = "VHDX", VhdType = isDynamic ? "Dynamic" : "Fixed", FileSizeBytes = isDynamic ? 24L * 1024 * 1024 : createdSize }); } break;
            case OperationId.ReclaimVmDiskSpace:
                if (RequireOff(st) is { } e10r) return e10r;
                if (_snapshots.Any(x => x.VmId == vm.Id)) return Err(id, "INVALID_STATE", "演示：回收空间要求虚拟机没有检查点");
                { var disk = vm.Disks.FirstOrDefault(x => string.Equals(x.Path, ArgReader.String(a, "path"), StringComparison.OrdinalIgnoreCase)); if (disk is null) return Err(id, "VM_NOT_FOUND", "演示：找不到该磁盘挂载"); if (!disk.IsReclaimEligible) return Err(id, "VALIDATION_FAILED", "演示：仅支持回收动态扩展 VHDX 的空间"); var before = disk.FileSizeBytes ?? 8L * 1024 * 1024 * 1024; var freed = Math.Max(256L * 1024 * 1024, before / 4); var after = Math.Max(0L, before - freed); disk.FileSizeBytes = after; return Ok(id, new MessageResult { Message = "已回收动态 VHDX 的空间（演示，未操作真实文件）。", VmId = vm.Id, DiskPath = disk.Path, BeforeBytes = before, AfterBytes = after, FreedBytes = before - after }); }
            case OperationId.ConvertVmDisk:
                if (RequireOff(st) is { } e10c) return e10c;
                if (_snapshots.Any(x => x.VmId == vm.Id)) return Err(id, "INVALID_STATE", "演示：转换要求虚拟机没有检查点");
                {
                    var reqPath = ArgReader.String(a, "path") ?? ""; var destPath = ArgReader.String(a, "destinationPath") ?? ""; var targetType = ArgReader.String(a, "vhdType") ?? ""; var shouldSwitch = ArgReader.Bool(a, "switchToConverted") ?? true;
                    var disk = vm.Disks.FirstOrDefault(x => string.Equals(x.Path, reqPath, StringComparison.OrdinalIgnoreCase)); if (disk is null) return Err(id, "VM_NOT_FOUND", "演示：找不到该磁盘挂载");
                    if (!disk.IsConvertEligible) return Err(id, "VALIDATION_FAILED", "演示：仅支持独立的固定或动态 VHD/VHDX");
                    if (targetType is not ("Dynamic" or "Fixed")) return Err(id, "VALIDATION_FAILED", "演示：目标类型无效");
                    var destExt = Path.GetExtension(destPath).ToLowerInvariant(); if (destExt is not (".vhd" or ".vhdx")) return Err(id, "VALIDATION_FAILED", "演示：目标必须是 .vhd 或 .vhdx");
                    if (destPath.Equals(disk.Path, StringComparison.OrdinalIgnoreCase) || _demoConvertedPaths.Contains(destPath) || _vms.Values.SelectMany(x => x.Disks).Any(x => x.Path.Equals(destPath, StringComparison.OrdinalIgnoreCase))) return Err(id, "RESOURCE_BUSY", "演示：目标路径已存在或与源文件相同");
                    var targetFormat = destExt == ".vhdx" ? "VHDX" : "VHD"; if (targetFormat.Equals(disk.VhdFormat, StringComparison.OrdinalIgnoreCase) && targetType.Equals(disk.VhdType, StringComparison.OrdinalIgnoreCase)) return Err(id, "VALIDATION_FAILED", "演示：目标格式和类型与源磁盘相同");
                    var virtualBytes = disk.VirtualSizeBytes ?? (long)(64L * 1024 * 1024 * 1024); var sourceBytes = disk.FileSizeBytes ?? virtualBytes / 4; var destBytes = targetType == "Fixed" ? virtualBytes : Math.Max(16L * 1024 * 1024, Math.Min(sourceBytes * 8 / 10, virtualBytes / 2));
                    _demoConvertedPaths.Add(destPath);
                    if (shouldSwitch) { disk.Path = destPath; disk.VhdFormat = targetFormat; disk.VhdType = targetType; disk.VirtualSizeBytes = virtualBytes; disk.FileSizeBytes = destBytes; }
                    return Ok(id, new MessageResult { Message = (shouldSwitch ? "已切换到转换后的新磁盘（演示，未操作真实文件）。原磁盘文件保留。" : "已生成转换后的新磁盘并完成校验，虚拟机仍使用原磁盘（演示，未操作真实文件）。"), VmId = vm.Id, SourceDiskPath = reqPath, NewDiskPath = destPath, TargetVhdType = targetType, TargetVhdFormat = targetFormat, SourceFileBytes = sourceBytes, DestinationFileBytes = destBytes, VirtualSizeBytes = virtualBytes, SwitchedToConverted = shouldSwitch, OriginalRetained = true });
                }
            case OperationId.RemoveVmDisk: if (RequireOff(st) is { } e10) return e10; vm.Disks.RemoveAll(x => string.Equals(x.Path, ArgReader.String(a, "path"), StringComparison.OrdinalIgnoreCase)); break;
            case OperationId.SetVmDvd: if (RequireOff(st) is { } e11) return e11; if (vm.Dvds.Count == 0) vm.Dvds.Add(new VmDvdInfo { ControllerType = "IDE", ControllerNumber = 1, ControllerLocation = 0 }); vm.Dvds[0].Path = string.IsNullOrEmpty(ArgReader.String(a, "path")) ? null : ArgReader.String(a, "path"); break;
            case OperationId.AddVmDvd: if (RequireOff(st) is { } e12) return e12; vm.Dvds.Add(new VmDvdInfo { ControllerType = "IDE", ControllerNumber = 1, ControllerLocation = vm.Dvds.Count, Path = string.IsNullOrEmpty(ArgReader.String(a, "path")) ? null : ArgReader.String(a, "path") }); break;
            case OperationId.RemoveVmDvd: if (RequireOff(st) is { } e13) return e13; vm.Dvds.RemoveAll(x => x.ControllerNumber == ArgReader.Int(a, "controllerNumber") && x.ControllerLocation == ArgReader.Int(a, "controllerLocation")); break;
            case OperationId.SetBootOrder: if (RequireOff(st) is { } e14) return e14; if (ArgReader.StringArray(a, "devices") is { } bo) vm.BootOrder = bo.ToList(); break;
            case OperationId.CreateCheckpoint: if (string.IsNullOrWhiteSpace(ArgReader.String(a, "name"))) return Err(id, "VALIDATION_FAILED", "名称不能为空"); _snapshots.Add(new SnapshotInfo { Id = Guid.NewGuid(), VmId = vm.Id, Name = ArgReader.String(a, "name")!, SnapshotType = "Standard", CreatedAt = DateTimeOffset.Now.ToString("o") }); break;
            case OperationId.RestoreCheckpoint: _snapshots.RemoveAll(s => s.VmId == vm.Id && s.Id.ToString() == ArgReader.String(a, "snapshotId") && false); vm.Notes = (vm.Notes ?? "") + "（已恢复到检查点，演示）"; break;
            case OperationId.DeleteCheckpoint: var sid = ArgReader.String(a, "snapshotId"); var sn = _snapshots.FirstOrDefault(s => s.VmId == vm.Id && s.Id.ToString() == sid); if (sn is null) return Err(id, "VM_NOT_FOUND", "找不到检查点"); _snapshots.Remove(sn); break;
            case OperationId.ExportVm: return Ok(id, new MessageResult { Message = "已导出到 " + ArgReader.String(a, "destinationRoot") + "\\" + vm.Name + "（演示）", ExportFolder = ArgReader.String(a, "destinationRoot") + "\\" + vm.Name });
            case OperationId.CloneVm: if (RequireOff(st) is { } e15) return e15; var nn = ArgReader.String(a, "newName")!; if (_vms.Values.Any(v => v.Name.Equals(nn, StringComparison.OrdinalIgnoreCase))) return Err(id, "RESOURCE_BUSY", "已有同名虚拟机"); AddDemo(nn, VmPowerState.Off, vm.Generation, vm.Memory.StartupBytes / 1024 / 1024, vm.ProcessorCount, "", nn + ".vhdx", 64, "克隆自 " + vm.Name, ArgReader.String(a, "destinationRoot") + "\\" + nn + "\\VirtualHardDisks\\" + nn + ".vhdx"); var nv = _vms.Values.First(v => v.Name == nn); return Ok(id, new MessageResult { Message = "完整克隆完成（演示）", NewVmId = nv.Id });
            case OperationId.DeleteVm: if (RequireOff(st) is { } e16) return e16; if (!string.Equals(ArgReader.String(a, "confirmationName"), vm.Name, StringComparison.Ordinal)) return Err(id, "VALIDATION_FAILED", "确认名称不一致"); _vms.Remove(vm.Id); _snapshots.RemoveAll(s => s.VmId == vm.Id); return Ok(id, new MessageResult { Message = ArgReader.Bool(a, "deleteOwnedDisks") == true ? "虚拟机与独占磁盘已删除（演示）" : "虚拟机注册已移除，磁盘保留（演示）" });
            default: return Err(id, "VALIDATION_FAILED", "演示后端未实现该操作：" + op);
        }
        return Ok(id, new MessageResult { Message = OperationCatalog.Get(op).Title + " 已完成（演示）", VmId = vm.Id });
        ResponseEnvelope Bad() => Err(id, "INVALID_STATE", "当前状态不允许该操作，请刷新后重试");
        ResponseEnvelope? RequireOff(VmPowerState state) => state == VmPowerState.Off ? null : Err(id, "INVALID_STATE", "首版要求先正常关机，再修改硬件配置");
    }
}

internal static class DemoMemoryExtensions { public static long RemainingOrAssigned(this VmMemoryInfo m) => m.AssignedBytes > 0 ? m.AssignedBytes : m.StartupBytes; }

