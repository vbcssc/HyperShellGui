using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Text.Json;
using HyperShell.App.Services;
using HyperShell.Contracts;

namespace HyperShell.App.ViewModels;

public sealed class ActivityItem
{
    public DateTimeOffset Time { get; init; } = DateTimeOffset.Now;
    public string TimeText => Time.ToString("HH:mm:ss");
    public string Title { get; init; } = "";
    public string Detail { get; init; } = "";
    public string Level { get; init; } = "INFO";
    public string? Preview { get; init; }
    public string? TechnicalDetails { get; init; }
    public bool IsError => Level is "ERROR" or "WARN";
}

public sealed class MainViewModel : BindableBase
{
    readonly IBackendClient _backend;
    bool _initialized, _connecting, _polling; int _selectionVersion, _pollCount; int _refreshingVms;
    VmItemViewModel? _selectedVm; VmDetail? _detail; SnapshotInfo? _selectedSnapshot; HostInfo? _host; VmUsbForwardingStatus? _usbStatus; string? _usbError; bool _usbLoading;
    bool _isConnected, _isBusy, _conversionRecoveryReported; string _busyText = ""; string _connectionTitle = "尚未连接", _connectionDetail = "启动时已请求管理员权限，正在准备连接本机 Hyper-V 后端。"; string _lastRefresh = "—";

    public ObservableCollection<VmItemViewModel> Vms { get; } = new();
    public ObservableCollection<SnapshotInfo> Snapshots { get; } = new();
    public ObservableCollection<SwitchInfo> Switches { get; } = new();
    public ObservableCollection<UsbDeviceItemViewModel> UsbDevices { get; } = new();
    public ObservableCollection<ActivityItem> Activities { get; } = new();
    public ObservableCollection<double?> CpuHistory { get; } = new();
    public ObservableCollection<double?> DiskHistory { get; } = new();
    public ObservableCollection<double?> NetHistory { get; } = new();

    public string ModeName => _backend.ModeName;
    public bool IsDemo => _backend is DemoBackend;
    public bool IsConnected { get => _isConnected; private set { if (SetProperty(ref _isConnected, value)) { Raise(nameof(ConnectionBadge)); RaiseActionStates(); } } }
    public string ConnectionBadge => IsConnected ? "已连接" : "未连接";
    public string ConnectionTitle { get => _connectionTitle; private set => SetProperty(ref _connectionTitle, value); }
    public string ConnectionDetail { get => _connectionDetail; private set => SetProperty(ref _connectionDetail, value); }
    public string LastRefresh { get => _lastRefresh; private set => SetProperty(ref _lastRefresh, value); }
    public bool IsBusy { get => _isBusy; private set { if (SetProperty(ref _isBusy, value)) { Raise(nameof(BusyVisibility)); RaiseActionStates(); } } }
    public string BusyText { get => _busyText; private set { if (SetProperty(ref _busyText, value)) Raise(nameof(BusyVisibility)); } }
    public string BusyVisibility => IsBusy ? "Visible" : "Collapsed";
    public HostInfo? Host { get => _host; private set => SetProperty(ref _host, value); }
    public VmUsbForwardingStatus? UsbStatus { get => _usbStatus; private set { if (SetProperty(ref _usbStatus, value)) { RaiseUsb(); } } }
    public bool UsbEnabled => _usbStatus?.Enabled == true;
    public bool CanRefreshUsb => IsConnected && !IsBusy && SelectedVm is not null && !_usbLoading;
    public bool CanToggleUsb => IsConnected && !IsBusy && SelectedVm is not null && _usbStatus?.VmId == SelectedVm.Id && _usbStatus.HostToolInstalled && (UsbEnabled || SelectedVm.State == VmPowerState.Running);
    public string UsbToggleText => UsbEnabled ? "停用 USB 转发…" : "启用 USB 转发…";
    public string UsbHeadline => _usbLoading && _usbStatus is null ? "正在读取 USB 转发状态…" : _usbStatus is null ? "USB 转发状态不可用" : !_usbStatus.HostToolInstalled ? "宿主机缺少 usbipd-win" : UsbEnabled ? (_usbStatus.GuestReady ? "USB 转发已启用 · 客户机助手就绪" : "USB 转发已启用 · 客户机尚未就绪") : "USB 转发未启用";
    public string UsbDescription => _usbError ?? (_usbStatus is null ? "选择虚拟机后读取状态。" : !_usbStatus.HostToolInstalled ? (_usbStatus.HostMessage ?? "请安装 usbipd-win。") : UsbEnabled ? (_usbStatus.GuestReady ? "此虚拟机可接收你明确选择的 USB 设备；当前没有自动移交任何设备。" : (_usbStatus.GuestMessage ?? "客户机 USB 助手不可用。") ) : "为此虚拟机配置来宾 SSH 连接并启用后，可以从下方逐台选择转发到它的 USB 设备。启用本身不会移动或共享任何设备。");
    public string UsbEndpoint => _usbStatus is { Configured: true, Enabled: true } u ? "来宾连接：" + u.SshUser + "@" + u.SshHost + ":" + u.SshPort + " · 客户机 USB/IP 已占用端口：" + (u.GuestReady ? (u.GuestPorts ?? "无") : "未知") : "";
    public string UsbHostInfo => _usbStatus is null ? "" : _usbStatus.HostToolInstalled ? "usbipd-win " + (_usbStatus.HostToolVersion ?? "") + (_usbStatus.HostMessage is { Length: > 0 } hm ? " · " + hm : " · 服务状态正常") : "未检测到 usbipd-win";
    public string UsbDeviceHint => _usbStatus is null ? "尚无宿主机设备快照。" : !_usbStatus.HostToolInstalled ? "安装 usbipd-win 后才能读取设备。" : !UsbEnabled ? "先按上方按钮启用此虚拟机的 USB 转发，才能操作设备。" : !_usbStatus.GuestReady ? "客户机助手未就绪，设备暂时不能转发；可刷新或检查 SSH、密钥、地址和来宾助手。" : UsbDevices.Count == 0 ? "宿主机当前没有可显示的 USB 设备。" : "只操作所选的那一台整设备。转发后 Windows 侧对应接口会断开；归还时取消本应用记录的 usbipd 绑定。";
    public VmDetail? SelectedDetail { get => _detail; private set { if (SetProperty(ref _detail, value)) { RaiseOverview(); RaiseActionStates(); } } }
    public SnapshotInfo? SelectedSnapshot { get => _selectedSnapshot; set { if (SetProperty(ref _selectedSnapshot, value)) RaiseActionStates(); } }

    string _cpuText = "—", _diskReadText = "—", _diskWriteText = "—", _netText = "—", _heartbeatText = "—";
    public string CpuText { get => _cpuText; private set => SetProperty(ref _cpuText, value); }
    public string DiskReadText { get => _diskReadText; private set => SetProperty(ref _diskReadText, value); }
    public string DiskWriteText { get => _diskWriteText; private set => SetProperty(ref _diskWriteText, value); }
    public string NetText { get => _netText; private set => SetProperty(ref _netText, value); }
    public string HeartbeatText { get => _heartbeatText; private set => SetProperty(ref _heartbeatText, value); }

    public VmItemViewModel? SelectedVm
    {
        get => _selectedVm;
        set
        {
            if (!SetProperty(ref _selectedVm, value)) return;
            _selectionVersion++; SelectedSnapshot = null; SelectedDetail = null; Snapshots.Clear(); ClearMetrics(); _usbError = null; _usbLoading = false; UsbStatus = null; UsbDevices.Clear(); RaiseUsb(); RaiseOverview(); RaiseActionStates();
            if (value is not null) _ = LoadSelectionAsync(value, _selectionVersion);
        }
    }

    public MainViewModel(IBackendClient backend) { _backend = backend; }

    public async Task InitializeAsync()
    {
        if (_initialized) return; _initialized = true; AddActivity("INFO", "应用启动", _backend.ModeName); await ConnectAsync();
    }

    public async Task ConnectAsync()
    {
        if (_connecting) return; _connecting = true; ConnectionTitle = "正在连接…"; ConnectionDetail = _backend is DemoBackend ? "加载演示数据" : "主界面已提权，正在启动本机 Hyper-V 后端…"; RaiseActionStates();
        try
        {
            await _backend.ConnectAsync(); IsConnected = true; ConnectionTitle = "已连接"; ConnectionDetail = _backend.ModeName + "；Hyper-V 是唯一事实来源。";
            await RefreshAllAsync(true); AddActivity("SUCCESS", "已连接", _backend.ModeName); await ReportConversionRecoveryAsync();
        }
        catch (WorkerStartException ex)
        {
            IsConnected = false; ConnectionTitle = ex.Code == "UAC_DECLINED" ? "未获得管理员授权" : "连接失败"; ConnectionDetail = ex.Message; AddActivity("ERROR", "连接未建立", ex.Code + "：" + ex.Message);
        }
        catch (Exception ex) { IsConnected = false; ConnectionTitle = "连接失败"; ConnectionDetail = ex.Message; AddActivity("ERROR", "连接未建立", ex.GetType().Name + "：" + ex.Message); }
        finally { _connecting = false; RaiseActionStates(); }
    }

    public async Task RefreshAllAsync(bool includeAux = true)
    {
        if (!IsConnected) return; await RefreshVmsAsync(); if (includeAux) { await RefreshHostAsync(); await RefreshSwitchesAsync(); }
        if (SelectedVm is not null && SelectedDetail is null) await LoadSelectionAsync(SelectedVm, _selectionVersion);
    }

    async Task RefreshVmsAsync(Guid? preferId = null)
    {
        if (Interlocked.Exchange(ref _refreshingVms, 1) == 1) return;
        try
        {
            var resp = await Send(OperationId.ListVms, null, null); if (!resp.Success) return; var data = resp.Data?.Deserialize<VmListResult>(JsonDefaults.Options); if (data is null) return;
            var incoming = data.Vms.OrderBy(v => v.Name, StringComparer.CurrentCultureIgnoreCase).ToList(); var ids = incoming.Select(v => v.Id).ToHashSet();
            for (int i = Vms.Count - 1; i >= 0; i--) if (!ids.Contains(Vms[i].Id)) Vms.RemoveAt(i);
            foreach (var s in incoming) { var existing = Vms.FirstOrDefault(x => x.Id == s.Id); if (existing is not null) existing.Update(s); }
            foreach (var s in incoming) { if (Vms.Any(x => x.Id == s.Id)) continue; var item = new VmItemViewModel(s); int idx = 0; while (idx < Vms.Count && StringComparer.CurrentCultureIgnoreCase.Compare(Vms[idx].Name, item.Name) <= 0) idx++; Vms.Insert(idx, item); }
            var wanted = preferId ?? SelectedVm?.Id; var next = wanted is Guid id ? Vms.FirstOrDefault(v => v.Id == id) : null; next ??= Vms.FirstOrDefault(v => v.State == VmPowerState.Running) ?? Vms.FirstOrDefault();
            if (!ReferenceEquals(next, SelectedVm)) SelectedVm = next;
            LastRefresh = DateTimeOffset.Now.ToString("HH:mm:ss");
        }
        finally { Interlocked.Exchange(ref _refreshingVms, 0); }
    }

    async Task LoadSelectionAsync(VmItemViewModel item, int version)
    {
        var resp = await Send(OperationId.GetVmDetail, item.Id.ToString(), null); if (version != _selectionVersion || SelectedVm?.Id != item.Id) return;
        if (!resp.Success) { AddActivity("ERROR", "读取虚拟机详情失败", resp.ErrorMessage ?? resp.ErrorCode ?? "未知错误"); return; }
        var detail = resp.Data?.Deserialize<VmDetail>(JsonDefaults.Options); if (detail is null) return; if (version != _selectionVersion) return;
        SelectedDetail = detail;
        var sr = await Send(OperationId.ListSnapshots, item.Id.ToString(), null); if (version != _selectionVersion) return;
        if (sr.Success) { var ss = sr.Data?.Deserialize<SnapshotListResult>(JsonDefaults.Options)?.Snapshots ?? new(); Snapshots.Clear(); foreach (var s in ss.OrderBy(x => x.CreatedAt)) Snapshots.Add(s); }
        RaiseOverview(); RaiseActionStates();
        if (version == _selectionVersion && SelectedVm?.Id == item.Id) await LoadUsbAsync(item, version);
    }

    public async Task<VmFileLocations?> GetVmFileLocationsAsync()
    {
        var item = SelectedVm; if (item is null || !IsConnected || IsBusy) return null;
        var resp = await Send(OperationId.GetVmFileLocations, item.Id.ToString(), null);
        if (!resp.Success) { AddActivity("ERROR", "读取虚拟机文件位置失败", resp.ErrorCode + "：" + resp.ErrorMessage); return null; }
        var locations = resp.Data?.Deserialize<VmFileLocations>(JsonDefaults.Options); if (locations is null || locations.VmId != item.Id) { AddActivity("ERROR", "读取虚拟机文件位置失败", "后端没有返回与所选虚拟机一致的位置。"); return null; }
        return locations;
    }

    public async Task<ImageConverterStatus?> GetImageConverterStatusAsync()
    {
        if (!IsConnected) return null; var resp = await Send(OperationId.GetImageConverterStatus, null, null); if (!resp.Success) { AddActivity("WARN", "读取映像转换引擎状态失败", resp.ErrorCode + "：" + resp.ErrorMessage); return null; }
        try { return resp.Data?.Deserialize<ImageConverterStatus>(JsonDefaults.Options); } catch (JsonException) { return null; }
    }

    public async Task<(ImageFileInfo? Info, string? Error)> InspectImageAsync(string path)
    {
        if (!IsConnected) return (null, "尚未连接后台助手。"); if (string.IsNullOrWhiteSpace(path)) return (null, "请选择要检测的磁盘映像。");
        var typed = new Dictionary<string, JsonElement> { ["sourcePath"] = JsonSerializer.SerializeToElement(path, JsonDefaults.Options) }; var resp = await Send(OperationId.InspectImageFile, null, typed);
        if (!resp.Success) return (null, (resp.ErrorCode ?? "IMAGE_INSPECTION_FAILED") + "：" + (resp.ErrorMessage ?? "无法检测该映像。"));
        try { var info = resp.Data?.Deserialize<ImageFileInfo>(JsonDefaults.Options); return info is null ? (null, "后台没有返回有效的映像检测结果。") : (info, null); } catch (JsonException) { return (null, "无法解析映像检测结果。"); }
    }

    public async Task<(ImageConversionResult? Result, string? Error)> ConvertImageAsync(string sourcePath, string destinationPath, string targetFormat, bool verify)
    {
        if (!IsConnected) return (null, "尚未连接后台助手。"); if (IsBusy) return (null, "后台正在执行其他操作，请等待结束或只取消界面等待后再试。");
        var typed = new Dictionary<string, JsonElement> { ["sourcePath"] = JsonSerializer.SerializeToElement(sourcePath, JsonDefaults.Options), ["destinationPath"] = JsonSerializer.SerializeToElement(destinationPath, JsonDefaults.Options), ["targetFormat"] = JsonSerializer.SerializeToElement(targetFormat, JsonDefaults.Options), ["verify"] = JsonSerializer.SerializeToElement(verify, JsonDefaults.Options) };
        var title = "转换磁盘映像 " + System.IO.Path.GetFileName(sourcePath); var preview = PreviewBuilder.Build(OperationId.ConvertImageFile, null, typed); IsBusy = true; BusyText = "正在转换独立磁盘映像：" + System.IO.Path.GetFileName(sourcePath) + "（请勿中断引擎）"; RaiseActionStates();
        try
        {
            var req = new RequestEnvelope { RequestId = Guid.NewGuid().ToString("N"), Operation = OperationId.ConvertImageFile, VmId = null, Arguments = typed }; var resp = await _backend.SendAsync(req);
            if (resp.Success)
            {
                ImageConversionResult? result = null; try { result = resp.Data?.Deserialize<ImageConversionResult>(JsonDefaults.Options); } catch (JsonException) { } if (result is null) { AddActivity("ERROR", title + " 失败", "后台报告成功，但没有返回可核对的转换结果。", preview); return (null, "后台没有返回可核对的转换结果。请先检查目标文件，不要立即重复转换。"); }
                AddActivity("SUCCESS", title, result.Message, preview); return (result, null);
            }
            var level = resp.OutcomeUnknown ? "WARN" : "ERROR"; var message = (resp.ErrorCode ?? "IMAGE_CONVERSION_FAILED") + "：" + (resp.ErrorMessage ?? "未知错误"); AddActivity(level, title + " 失败", message, preview, resp.TechnicalDetails); if (resp.ErrorCode == "NOT_CONNECTED") { IsConnected = false; ConnectionTitle = "助手连接已断开"; ConnectionDetail = "点击“重试连接”重新请求管理员授权。"; } return (null, message);
        }
        catch (Exception ex) { AddActivity("ERROR", title + " 失败", ex.GetType().Name + "：" + ex.Message, preview); return (null, ex.GetType().Name + "：" + ex.Message); }
        finally { IsBusy = false; BusyText = ""; _pollCount = 0; RaiseActionStates(); }
    }

    public async Task RefreshUsbAsync()
    {
        var item = SelectedVm; if (item is null || !IsConnected || IsBusy || _usbLoading) return;
        var version = _selectionVersion; _usbLoading = true; RaiseUsb(); RaiseActionStates(); try { await LoadUsbAsync(item, version); } finally { if (version == _selectionVersion) { _usbLoading = false; RaiseUsb(); RaiseActionStates(); } }
    }

    async Task LoadUsbAsync(VmItemViewModel item, int version)
    {
        if (_usbLoading) { _usbLoading = false; Raise(nameof(CanRefreshUsb)); }
        _usbLoading = true; Raise(nameof(CanRefreshUsb));
        try
        {
            var resp = await Send(OperationId.GetVmUsbForwarding, item.Id.ToString(), null); if (version != _selectionVersion || SelectedVm?.Id != item.Id) return;
            if (!resp.Success) { _usbError = resp.ErrorCode + "：" + resp.ErrorMessage; UsbStatus = null; UsbDevices.Clear(); RaiseUsb(); return; }
            var status = resp.Data?.Deserialize<VmUsbForwardingStatus>(JsonDefaults.Options); if (status is null || status.VmId != item.Id) return;
            _usbError = null; UsbStatus = status; UsbDevices.Clear(); foreach (var d in status.Devices.OrderByDescending(x => x.Attached).ThenByDescending(x => x.Present).ThenBy(x => x.BusId, StringComparer.OrdinalIgnoreCase)) UsbDevices.Add(new UsbDeviceItemViewModel(d, status)); RaiseUsb();
        }
        finally { _usbLoading = false; RaiseUsb(); RaiseActionStates(); }
    }

    void RaiseUsb() => RaiseAll(nameof(UsbStatus), nameof(UsbEnabled), nameof(CanRefreshUsb), nameof(CanToggleUsb), nameof(UsbToggleText), nameof(UsbHeadline), nameof(UsbDescription), nameof(UsbEndpoint), nameof(UsbHostInfo), nameof(UsbDeviceHint));

    async Task RefreshHostAsync() { var resp = await Send(OperationId.GetHostInfo, null, null); if (resp.Success) { Host = resp.Data?.Deserialize<HostInfo>(JsonDefaults.Options); Raise(nameof(Host)); } }
    async Task RefreshSwitchesAsync() { var resp = await Send(OperationId.ListSwitches, null, null); if (resp.Success) { var sw = resp.Data?.Deserialize<SwitchListResult>(JsonDefaults.Options)?.Switches ?? new(); Switches.Clear(); foreach (var s in sw) Switches.Add(s); Raise(nameof(Switches)); } }

    public async Task PollAsync()
    {
        if (!IsConnected || IsBusy || _connecting || _polling) return; _polling = true;
        try
        {
            await RefreshVmsAsync(); if (SelectedVm is not null && SelectedDetail is not null && SelectedDetail.State != SelectedVm.State && !IsBusy) await LoadSelectionAsync(SelectedVm, _selectionVersion);
            await UpdateMetricsAsync(); _pollCount++; if (_pollCount % 5 == 0) await RefreshHostAsync();
        }
        finally { _polling = false; }
    }

    async Task UpdateMetricsAsync()
    {
        var resp = await Send(OperationId.GetMetrics, null, null); if (!resp.Success) return; var data = resp.Data?.Deserialize<MetricsResult>(JsonDefaults.Options); if (data is null || SelectedVm is null) return;
        var sample = data.Samples.FirstOrDefault(x => x.VmId == SelectedVm.Id)?.Sample;
        if (sample is null || SelectedVm.State != VmPowerState.Running) { CpuText = "—"; DiskReadText = "—"; DiskWriteText = "—"; NetText = "—"; HeartbeatText = SelectedDetail?.IntegrationServices.FirstOrDefault(i => i.Name == "Heartbeat") is { } hb ? (hb.Running ? "正常" : hb.Enabled ? "未就绪" : "已禁用") : "不可用"; Append(CpuHistory, null); Append(DiskHistory, null); Append(NetHistory, null); return; }
        CpuText = sample.CpuPercent is double c ? $"{c:F1} %" : "暂不可用"; DiskReadText = FormatRate(sample.DiskReadBytesPerSec); DiskWriteText = FormatRate(sample.DiskWriteBytesPerSec); NetText = FormatRate(sample.NetworkBytesPerSec); HeartbeatText = string.IsNullOrEmpty(sample.Heartbeat) ? "未知" : string.Equals(sample.Heartbeat, "OK", StringComparison.OrdinalIgnoreCase) ? "正常 (OK)" : sample.Heartbeat!;
        Append(CpuHistory, sample.CpuPercent); Append(DiskHistory, (sample.DiskReadBytesPerSec ?? 0) + (sample.DiskWriteBytesPerSec ?? 0)); Append(NetHistory, sample.NetworkBytesPerSec);
    }
    static void Append(ObservableCollection<double?> c, double? v) { c.Add(v); while (c.Count > 150) c.RemoveAt(0); }
    static string FormatRate(double? bytes) => bytes is null ? "—" : FormatBytes((long)bytes.Value) + "/s";

    public void ClearMetrics() { CpuText = "—"; DiskReadText = "—"; DiskWriteText = "—"; NetText = "—"; HeartbeatText = "—"; CpuHistory.Clear(); DiskHistory.Clear(); NetHistory.Clear(); }

    public async Task<MessageResult?> ExecuteOperationAsync(OperationId op, IDictionary<string, object?>? args = null, string? title = null)
    {
        if (!IsConnected || IsBusy) return null; var desc = OperationCatalog.Get(op); string? vmId = SelectedVm?.Id.ToString();
        Dictionary<string, JsonElement>? typed = null; if (args is not null) { typed = new(); foreach (var kv in args) typed[kv.Key] = JsonSerializer.SerializeToElement(kv.Value, JsonDefaults.Options); }
        var preview = PreviewBuilder.Build(op, vmId, typed); IsBusy = true; BusyText = "正在执行：" + (title ?? desc.Title); var sw = Stopwatch.StartNew(); RaiseActionStates();
        try
        {
            var req = new RequestEnvelope { RequestId = Guid.NewGuid().ToString("N"), Operation = op, VmId = vmId, Arguments = typed }; var resp = await _backend.SendAsync(req);
            if (resp.Success)
            {
                var result = resp.Data is { } d && d.ValueKind == JsonValueKind.Object ? d.Deserialize<MessageResult>(JsonDefaults.Options) : null; result ??= new MessageResult { Message = (title ?? desc.Title) + " 已完成" };
                AddActivity("SUCCESS", title ?? desc.Title, result.Message, preview);
                var prefer = result.NewVmId ?? result.VmId ?? (Guid.TryParse(vmId, out var oldId) ? oldId : (Guid?)null);
                await RefreshVmsAsync(prefer); await RefreshHostAsync(); await RefreshSwitchesAsync(); if (SelectedVm is not null) await LoadSelectionAsync(SelectedVm, _selectionVersion);
                return result;
            }
            else
            {
                var level = resp.OutcomeUnknown ? "WARN" : "ERROR"; AddActivity(level, (title ?? desc.Title) + " 失败", $"{resp.ErrorCode}：{resp.ErrorMessage}", preview, resp.TechnicalDetails);
                if (resp.ErrorCode is "NOT_CONNECTED") { IsConnected = false; ConnectionTitle = "助手连接已断开"; ConnectionDetail = "点击“重试连接”重新请求管理员授权。"; }
                else { await RefreshVmsAsync(); if (SelectedVm is not null) await LoadSelectionAsync(SelectedVm, _selectionVersion); }
                return null;
            }
        }
        catch (Exception ex) { AddActivity("ERROR", (title ?? desc.Title) + " 失败", ex.GetType().Name + "：" + ex.Message, preview); return null; }
        finally { IsBusy = false; BusyText = ""; _pollCount = 0; RaiseActionStates(); }
    }

    async Task ReportConversionRecoveryAsync()
    {
        if (_conversionRecoveryReported) return; _conversionRecoveryReported = true;
        var resp = await Send(OperationId.GetDiskConversionRecovery, null, null); if (!resp.Success) { AddActivity("WARN", "无法读取磁盘转换恢复状态", resp.ErrorCode + "：" + resp.ErrorMessage); return; }
        var status = resp.Data?.Deserialize<DiskConversionRecoveryResult>(JsonDefaults.Options); if (status is null || string.IsNullOrWhiteSpace(status.Message) || status.Status == "none") return;
        var level = status.Status == "recovered" ? "WARN" : status.Status is "pending" or "error" ? "ERROR" : "INFO";
        var title = status.Status == "recovered" ? "已从原盘恢复中断的磁盘转换" : status.Status == "cleared" ? "已清理磁盘转换恢复记录" : status.Status == "pending" ? "磁盘转换恢复等待处理" : "磁盘转换恢复需要检查";
        AddActivity(level, title, status.Message);
    }

    async Task<ResponseEnvelope> Send(OperationId op, string? vmId, Dictionary<string, JsonElement>? args)
    {
        try { return await _backend.SendAsync(new RequestEnvelope { RequestId = Guid.NewGuid().ToString("N"), Operation = op, VmId = vmId, Arguments = args }); }
        catch (Exception ex) { return new ResponseEnvelope { RequestId = "", Success = false, ErrorCode = "CLIENT_ERROR", ErrorMessage = ex.Message }; }
    }

    public void AddActivity(string level, string title, string detail, string? preview = null, string? tech = null)
    {
        Activities.Insert(0, new ActivityItem { Level = level, Title = title, Detail = detail, Preview = preview, TechnicalDetails = tech }); while (Activities.Count > 100) Activities.RemoveAt(Activities.Count - 1);
    }

    public bool CanUseGlobalActions => IsConnected && !IsBusy;
    bool ReadyVm => IsConnected && !IsBusy && SelectedVm is not null;
    VmPowerState State => SelectedVm?.State ?? VmPowerState.Unknown;
    public bool CanStart => ReadyVm && State is VmPowerState.Off or VmPowerState.Saved or VmPowerState.SavedCritical;
    public bool CanShutdown => ReadyVm && State == VmPowerState.Running;
    public bool CanTurnOff => ReadyVm && State is VmPowerState.Running or VmPowerState.Paused or VmPowerState.PausedCritical;
    public bool CanPause => ReadyVm && State == VmPowerState.Running;
    public bool CanResume => ReadyVm && State is VmPowerState.Paused or VmPowerState.PausedCritical;
    public bool CanReset => ReadyVm && State == VmPowerState.Running;
    public bool CanSave => ReadyVm && State is VmPowerState.Running or VmPowerState.Paused;
    public bool CanDiscardSaved => ReadyVm && State is VmPowerState.Saved or VmPowerState.SavedCritical;
    public bool CanConsole => ReadyVm;
    public bool CanOpenSettings => ReadyVm;
    public bool CanRevealVmFiles => ReadyVm;
    public bool CanMoveVm => ReadyVm && State == VmPowerState.Off;
    public bool CanUseNativeClipboard => ReadyVm && State == VmPowerState.Running;
    public bool CanEditIdentity => ReadyVm;
    public bool CanEditHardware => ReadyVm && State == VmPowerState.Off;
    public bool CanReclaimDiskSpace => CanEditHardware && SelectedDetail is not null && Snapshots.Count == 0;
    public bool CanExportClone => ReadyVm && State == VmPowerState.Off;
    public bool CanDeleteVm => ReadyVm && State == VmPowerState.Off;
    public bool CanCreateCheckpoint => ReadyVm && State is VmPowerState.Off or VmPowerState.Running or VmPowerState.Paused or VmPowerState.PausedCritical;
    public bool CanRestoreCheckpoint => IsConnected && !IsBusy && SelectedVm is not null && SelectedSnapshot is not null && State != VmPowerState.Starting && State != VmPowerState.Stopping && State != VmPowerState.Saving;
    public bool CanDeleteCheckpoint => CanRestoreCheckpoint;
    public string HardwareHint => SelectedVm is null ? "" : State == VmPowerState.Off ? "虚拟机已关机，可以编辑硬件配置。所有磁盘/ISO 变更仅影响配置或新建文件。" : "硬件配置在首版中只读：请先正常关机，再修改 CPU、内存、网络、磁盘或启动顺序。";
    public string ActionHint => SelectedVm is null ? "从左侧选择一台虚拟机；右键单击可从菜单快速操作或打开设置。" : State == VmPowerState.Running ? "运行中：右键可快速关机、暂停或打开控制台；USB 转发与备注在独立设置页面中管理。" : State == VmPowerState.Paused || State == VmPowerState.PausedCritical ? "已暂停：可继续或断电；右键菜单提供同样的快捷操作。" : State == VmPowerState.Off ? "已关机：右键打开设置可编辑硬件、网络、启动顺序与 USB 转发，也可启动、克隆或删除。" : State is VmPowerState.Saved or VmPowerState.SavedCritical ? "已保存：可恢复保存的会话或丢弃保存状态；右键菜单提供同样的快捷操作。" : "Hyper-V 正在进行过渡操作，请等待状态稳定。";

    void RaiseOverview() => RaiseAll(nameof(ActionHint), nameof(HardwareHint));
    public void RaiseActionStates() { foreach (var device in UsbDevices) device.InteractionAvailable = IsConnected && !IsBusy; RaiseAll(nameof(CanUseGlobalActions), nameof(CanStart), nameof(CanShutdown), nameof(CanTurnOff), nameof(CanPause), nameof(CanResume), nameof(CanReset), nameof(CanSave), nameof(CanDiscardSaved), nameof(CanConsole), nameof(CanOpenSettings), nameof(CanRevealVmFiles), nameof(CanMoveVm), nameof(CanUseNativeClipboard), nameof(CanEditIdentity), nameof(CanEditHardware), nameof(CanReclaimDiskSpace), nameof(CanExportClone), nameof(CanDeleteVm), nameof(CanCreateCheckpoint), nameof(CanRestoreCheckpoint), nameof(CanDeleteCheckpoint), nameof(HardwareHint), nameof(ActionHint), nameof(CanRefreshUsb), nameof(CanToggleUsb)); }

    public static string FormatBytes(long bytes) { if (bytes >= 1L << 30) return $"{bytes / (double)(1L << 30):F2} GB"; if (bytes >= 1L << 20) return $"{bytes / (double)(1L << 20):F1} MB"; if (bytes >= 1L << 10) return $"{bytes / 1024.0:F1} KB"; return $"{bytes} B"; }
}

