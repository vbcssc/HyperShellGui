using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HyperShell.App.ViewModels;
using HyperShell.Contracts;
using Microsoft.Win32;

namespace HyperShell.App.Views;

public partial class VmSettingsWindow : Window
{
    readonly MainViewModel _vm;
    public VmSettingsWindow(MainViewModel vm)
    {
        _vm = vm; InitializeComponent(); DataContext = vm; SectionList.SelectedIndex = 0;
        Loaded += async (_, _) => { if (_vm.CanRefreshUsb) await _vm.RefreshUsbAsync(); };
        Closing += (_, e) => { if (_vm.IsBusy && MessageBox.Show(this, "仍有设置操作正在执行。关闭设置页面不会撤回已提交给 Hyper-V 的命令，且可能无法立即确认结果。仍要关闭设置页面吗？", "Hyper-V 操作进行中", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) e.Cancel = true; };
    }

    void Section_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (SectionList.SelectedItem is ListBoxItem item && item.Tag is string key) ShowSection(key);
    }

    void ShowSection(string key)
    {
        GeneralPanel.Visibility = key == "general" ? Visibility.Visible : Visibility.Collapsed; HardwarePanel.Visibility = key == "hardware" ? Visibility.Visible : Visibility.Collapsed; NetworkPanel.Visibility = key == "network" ? Visibility.Visible : Visibility.Collapsed; StoragePanel.Visibility = key == "storage" ? Visibility.Visible : Visibility.Collapsed; BootPanel.Visibility = key == "boot" ? Visibility.Visible : Visibility.Collapsed; UsbPanel.Visibility = key == "usb" ? Visibility.Visible : Visibility.Collapsed;
    }

    public void SelectSection(string key)
    {
        for (int i = 0; i < SectionList.Items.Count; i++) if (SectionList.Items[i] is ListBoxItem item && item.Tag is string tag && tag == key) { SectionList.SelectedIndex = i; ShowSection(key); return; }
        SectionList.SelectedIndex = 0; ShowSection("general");
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
    void Info(string title, string message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    void Warn(string title, string message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    bool Confirm(string title, string heading, string message, bool destructive = false) => new ConfirmDialog(this, title, heading, message, destructive).ShowDialog() == true;

    async void EditNotes_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedDetail is null) return; var f = FormDialog.Show(this, "编辑备注", "编辑虚拟机备注", "备注保存在 Hyper-V 的虚拟机 Notes 字段中，可多行。", new FormField { Key = "notes", Label = "备注内容", Value = _vm.SelectedDetail.Notes ?? "", Kind = "multiline" }); if (f is null) return; await _vm.ExecuteOperationAsync(OperationId.SetVmNotes, new Dictionary<string, object?> { ["notes"] = f["notes"] });
    }
    async void RenameVm_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null) return; var f = FormDialog.Show(this, "重命名虚拟机", "重命名虚拟机", "仅修改 Hyper-V 显示名称；应用内部始终按不可变 GUID 跟踪。首版要求虚拟机已关机。", new FormField { Key = "name", Label = "新名称", Value = _vm.SelectedVm.Name }); if (f is null) return; if (f["name"] == _vm.SelectedVm.Name) return; await _vm.ExecuteOperationAsync(OperationId.RenameVm, new Dictionary<string, object?> { ["name"] = f["name"] });
    }
    async void SetCpu_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedDetail is null || !_vm.CanEditHardware) return; var f = FormDialog.Show(this, "修改虚拟处理器", "虚拟处理器数量", "只修改 vCPU 数量；宿主机实际可分配范围由 Hyper-V 最终校验。", new FormField { Key = "count", Label = "vCPU 数量（1–512）", Value = _vm.SelectedDetail.ProcessorCount.ToString(CultureInfo.InvariantCulture) }); if (f is null) return; if (!int.TryParse(f["count"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var count) || count < 1 || count > 512) { Warn("输入无效", "vCPU 必须是 1–512 的整数。"); return; } await _vm.ExecuteOperationAsync(OperationId.SetVmCpu, new Dictionary<string, object?> { ["count"] = count });
    }
    async void SetMemory_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedDetail is null || !_vm.CanEditHardware) return; var m = _vm.SelectedDetail.Memory; string Mb(long b) => Math.Max(1, b / 1048576).ToString(CultureInfo.InvariantCulture);
        var f = FormDialog.Show(this, "修改内存", "内存与动态内存", "所有数值单位为 MB。关闭动态内存时仅使用启动内存；开启时须满足 最小 ≤ 启动 ≤ 最大。修改后重启虚拟机才能看到新分配。", new[] { new FormField { Key = "dynamic", Label = "启用动态内存", Value = m.DynamicEnabled ? "true" : "false", Kind = "checkbox" }, new FormField { Key = "startupMB", Label = "启动内存（MB）", Value = Mb(m.StartupBytes) }, new FormField { Key = "minimumMB", Label = "动态最小内存（MB）", Value = Mb(m.MinimumBytes) }, new FormField { Key = "maximumMB", Label = "动态最大内存（MB）", Value = Mb(m.MaximumBytes) }, new FormField { Key = "buffer", Label = "内存缓冲百分比", Value = m.BufferPercent.ToString(CultureInfo.InvariantCulture) } }); if (f is null) return;
        if (!long.TryParse(f["startupMB"], out var startup) || !long.TryParse(f["minimumMB"], out var minimum) || !long.TryParse(f["maximumMB"], out var maximum) || !int.TryParse(f["buffer"], out var buffer)) { Warn("输入无效", "内存大小必须是整数 MB，缓冲必须是整数百分比。"); return; } if (minimum < 32 || startup < 32 || maximum < 32 || minimum > startup || startup > maximum || buffer < 0 || buffer > 10000) { Warn("输入无效", "需满足 32 ≤ 最小 ≤ 启动 ≤ 最大（MB），缓冲在 0–10000 之间。"); return; } await _vm.ExecuteOperationAsync(OperationId.SetVmMemory, new Dictionary<string, object?> { ["dynamic"] = f["dynamic"] == "true", ["startupMB"] = startup, ["minimumMB"] = minimum, ["maximumMB"] = maximum, ["buffer"] = buffer });
    }

    async void AddNic_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanEditHardware) return; var names = _vm.Switches.Select(s => s.Name).ToList(); names.Insert(0, "（暂不连接）"); var f = FormDialog.Show(this, "添加网络适配器", "添加合成网络适配器", "首版要求关机。新适配器将使用 NIC-n 名称，便于之后识别与连接。", new FormField { Key = "switchName", Label = "连接的虚拟交换机", Value = names[0], Kind = "combo", Options = names.ToArray() }); if (f is null) return; var sw = f["switchName"] == "（暂不连接）" ? "" : f["switchName"]; await _vm.ExecuteOperationAsync(OperationId.AddVmNic, new Dictionary<string, object?> { ["switchName"] = sw });
    }
    async void ConnectNic_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanEditHardware || sender is not Button b || b.Tag is not string nic) return; var names = _vm.Switches.Select(s => s.Name).ToList(); if (names.Count == 0) { Info("没有虚拟交换机", "请先在“虚拟交换机”工作区创建交换机。"); return; } var f = FormDialog.Show(this, "连接虚拟交换机", "将 " + nic + " 连接到虚拟交换机", "首版要求虚拟机关机。", new FormField { Key = "switchName", Label = "虚拟交换机", Value = names[0], Kind = "combo", Options = names.ToArray() }); if (f is null) return; await _vm.ExecuteOperationAsync(OperationId.ConnectVmNic, new Dictionary<string, object?> { ["adapterName"] = nic, ["switchName"] = f["switchName"] });
    }
    async void DisconnectNic_Click(object sender, RoutedEventArgs e) { if (!_vm.CanEditHardware || sender is not Button b || b.Tag is not string nic) return; await _vm.ExecuteOperationAsync(OperationId.DisconnectVmNic, new Dictionary<string, object?> { ["adapterName"] = nic }); }
    async void RemoveNic_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanEditHardware || sender is not Button b || b.Tag is not string nic) return; if (!Confirm("移除网络适配器", "从虚拟机移除 " + nic + "？", "这只会移除虚拟机的适配器配置，不会删除任何虚拟交换机。", true)) return; await _vm.ExecuteOperationAsync(OperationId.RemoveVmNic, new Dictionary<string, object?> { ["adapterName"] = nic });
    }
    string? PickFolder(string title, string? initial = null) { var d = new OpenFolderDialog { Title = title, Multiselect = false }; if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial)) d.InitialDirectory = initial; return d.ShowDialog(this) == true ? d.FolderName : null; }
    string? PickFile(string title, string filter) { var d = new OpenFileDialog { Title = title, Filter = filter, CheckFileExists = true, Multiselect = false }; return d.ShowDialog(this) == true ? d.FileName : null; }

    async void AttachDisk_Click(object sender, RoutedEventArgs e) { if (!_vm.CanEditHardware) return; var p = PickFile("选择要挂载的虚拟磁盘", "虚拟磁盘 (*.vhdx;*.vhd)|*.vhdx;*.vhd"); if (p is null) return; await _vm.ExecuteOperationAsync(OperationId.AddVmDisk, new Dictionary<string, object?> { ["path"] = p }); }
    async void CreateDisk_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanEditHardware || _vm.SelectedVm is null) return; var existing = _vm.SelectedDetail?.Disks.FirstOrDefault()?.Path; var dir = string.IsNullOrEmpty(existing) ? (_vm.Host?.VirtualHardDiskPath ?? "C:\\Hyper-V") : Path.GetDirectoryName(existing); var suggested = Path.Combine(dir ?? "C:\\Hyper-V", _vm.SelectedVm.Name + "-data.vhdx");
        var f = FormDialog.Show(this, "新建空白磁盘", "创建并挂载新的 VHDX", "文件必须尚不存在，父目录必须已存在。新建文件不会格式化；客户机内仍需初始化磁盘。", new[] { new FormField { Key = "path", Label = "磁盘文件完整路径（.vhdx / .vhd）", Value = suggested }, new FormField { Key = "sizeGB", Label = "大小（GB）", Value = "16" }, new FormField { Key = "dynamic", Label = "动态扩展磁盘（取消勾选为固定大小）", Value = "true", Kind = "checkbox" } }); if (f is null) return; if (!double.TryParse(f["sizeGB"], NumberStyles.Float, CultureInfo.InvariantCulture, out var gb) || !(gb > 0 && gb <= 65536)) { Warn("输入无效", "磁盘大小必须在 0–65536 GB 之间。"); return; } await _vm.ExecuteOperationAsync(OperationId.CreateAndAttachVmDisk, new Dictionary<string, object?> { ["path"] = f["path"], ["sizeGB"] = gb, ["dynamic"] = f["dynamic"] == "true" });
    }
    async void RemoveDisk_Click(object sender, RoutedEventArgs e) { if (!_vm.CanEditHardware || sender is not Button b || b.Tag is not string p) return; if (!Confirm("移除磁盘挂载", "从虚拟机移除该磁盘挂载？", "仅移除虚拟机的挂载关系，磁盘文件不会删除：\n" + p, true)) return; await _vm.ExecuteOperationAsync(OperationId.RemoveVmDisk, new Dictionary<string, object?> { ["path"] = p }); }
    async void ReclaimDisk_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || sender is not Button b || b.Tag is not VmDiskInfo disk || !_vm.CanReclaimDiskSpace || !disk.IsReclaimEligible) return;
        var warning = "将离线压缩下面这个动态扩展 VHDX 的宿主文件：\n\n" + disk.Path +
            "\n\nHyper-V 会将其只读挂载、执行 Optimize-VHD 完整压缩，然后卸载。虚拟机必须保持关机，过程中可能耗时较长；请勿关闭应用、强制终止 Hyper-V 或中断磁盘。\n\n" +
            "只回收虚拟磁盘内已释放或为零的空闲块，不会删除磁盘、格式化文件系统或改变最大容量。若 Debian 等来宾删除文件后未丢弃空闲块（例如未执行 sudo fstrim -av），文件可能不会明显缩小。建议先做好备份。";
        if (new ConfirmDialog(this, "回收空间", "回收 " + Path.GetFileName(disk.Path) + " 的空间？", warning).ShowDialog() != true) return;
        var result = await _vm.ExecuteOperationAsync(OperationId.ReclaimVmDiskSpace, new Dictionary<string, object?> { ["path"] = disk.Path }, "回收 " + Path.GetFileName(disk.Path) + " 的空间");
        if (result is null) { Warn("空间回收未完成", "Hyper-V 没有确认回收成功。请查看主窗口任务中心的错误详情；如果压缩已经启动，宿主可能仍在处理磁盘，请先刷新核对，不要立即重复操作。"); return; }
        var before = result.BeforeBytes ?? 0; var after = result.AfterBytes ?? 0; var freed = result.FreedBytes ?? 0;
        var sizeLine = before > 0 && after > 0 ? MainViewModel.FormatBytes(before) + " → " + MainViewModel.FormatBytes(after) : "见任务中心记录";
        var detail = freed > 0 ? "已释放 " + MainViewModel.FormatBytes(freed) + " 的宿主磁盘空间。\n\n宿主文件：" + sizeLine + "\n\n" + disk.Path : "Hyper-V 已完成压缩，但宿主文件大小没有减少。这通常表示 VHDX 内没有可进一步识别的未使用或零块。\n\n宿主文件：" + sizeLine + "\n\n如果刚刚在 Debian 内删除了大量文件，可以先执行 sudo fstrim -av；必要时在来宾内安全清零空闲空间后再试。";
        Info("空间回收完成", detail + "\n\n虚拟机保持关机，动态磁盘的最大容量未改变，文件内容未被主动删除。");
    }
    async void ConvertDisk_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || sender is not Button b || b.Tag is not VmDiskInfo disk || !_vm.CanReclaimDiskSpace || !disk.IsConvertEligible) return;
        var wizard = new DiskConvertDialog(this, disk, _vm.IsDemo); if (wizard.ShowDialog() != true) return;
        var target = wizard.TargetPath; var targetType = wizard.TargetType; var switchToNew = wizard.SwitchToConverted;
        var title = "转换 " + Path.GetFileName(disk.Path) + " → " + Path.GetFileName(target);
        var args = new Dictionary<string, object?> { ["path"] = disk.Path, ["destinationPath"] = target, ["vhdType"] = targetType, ["switchToConverted"] = switchToNew };
        var result = await _vm.ExecuteOperationAsync(OperationId.ConvertVmDisk, args, title);
        if (result is null) { Warn("磁盘转换未完成", "Hyper-V 没有确认转换成功。原磁盘是保留的；若操作已开始，宿主可能仍在处理或已依据恢复记录处理挂载。请先查看主窗口任务中心的错误详情并刷新实际磁盘状态，不要立即重复转换。"); return; }
        if (result.OriginalRetained != true || string.IsNullOrWhiteSpace(result.NewDiskPath) || string.IsNullOrWhiteSpace(result.SourceDiskPath)) { Warn("转换结果缺少核对信息", result.Message + "\n\n后端没有返回完整的原盘保留与新文件信息。请刷新设置页并在资源管理器中核对两个文件后再使用虚拟机。"); return; }
        var detail = result.Message + "\n\n原磁盘：" + result.SourceDiskPath + "\n新磁盘：" + result.NewDiskPath + "\n目标类型：" + result.TargetVhdType + " " + result.TargetVhdFormat + "\n虚拟容量：" + (result.VirtualSizeBytes is long vs ? MainViewModel.FormatBytes(vs) : "见任务中心") + "\n原文件实际大小：" + (result.SourceFileBytes is long sb ? MainViewModel.FormatBytes(sb) : "见任务中心") + "\n新文件实际大小：" + (result.DestinationFileBytes is long db ? MainViewModel.FormatBytes(db) : "见任务中心");
        if (result.SwitchedToConverted == true) detail += "\n\n虚拟机现在使用新磁盘。请先启动并验证操作系统、应用和数据读写正常，再决定如何另行备份或处理原盘。";
        else detail += "\n\n虚拟机仍挂载原磁盘，新文件已作为独立副本保留。";
        Info(result.SwitchedToConverted == true ? "磁盘转换完成，已切换新盘" : "磁盘转换完成，新盘已保留", detail);
    }
    async void MountIso_Click(object sender, RoutedEventArgs e) { if (!_vm.CanEditHardware) return; var p = PickFile("选择要挂载的 ISO 安装介质", "ISO 映像 (*.iso)|*.iso"); if (p is null) return; await _vm.ExecuteOperationAsync(OperationId.SetVmDvd, new Dictionary<string, object?> { ["path"] = p }); }
    async void EjectIso_Click(object sender, RoutedEventArgs e) { if (!_vm.CanEditHardware) return; await _vm.ExecuteOperationAsync(OperationId.SetVmDvd, new Dictionary<string, object?> { ["path"] = "" }, "弹出光驱介质"); }
    async void RemoveDvd_Click(object sender, RoutedEventArgs e) { if (!_vm.CanEditHardware || sender is not Button b || b.Tag is not VmDvdInfo d) return; if (!Confirm("移除虚拟光驱", "移除这个虚拟光驱设备？", "只移除虚拟光驱硬件配置，ISO 文件不会被删除。", true)) return; await _vm.ExecuteOperationAsync(OperationId.RemoveVmDvd, new Dictionary<string, object?> { ["controllerNumber"] = d.ControllerNumber, ["controllerLocation"] = d.ControllerLocation }); }
    async void BootOrder_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanEditHardware || _vm.SelectedDetail is null) return; var d = new BootOrderDialog(this, _vm.SelectedDetail.BootOrder); if (d.ShowDialog() != true) return; if (d.Result.SequenceEqual(_vm.SelectedDetail.BootOrder)) return; if (!Confirm("修改启动顺序", "保存新的启动顺序？", "启动顺序：" + string.Join(" → ", d.Result) + "\n错误的顺序可能导致虚拟机无法从预期设备启动。", false)) return; await _vm.ExecuteOperationAsync(OperationId.SetBootOrder, new Dictionary<string, object?> { ["devices"] = d.Result.ToArray() });
    }

    async void RefreshUsb_Click(object sender, RoutedEventArgs e) => await _vm.RefreshUsbAsync();
    string DefaultSshKey()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        foreach (var name in new[] { "id_ed25519", "id_rsa" }) { var candidate = Path.Combine(home, ".ssh", name); if (File.Exists(candidate)) return candidate; }
        return "";
    }
    async void ToggleUsb_Click(object sender, RoutedEventArgs e)
    {
        var status = _vm.UsbStatus; if (status is null || _vm.SelectedVm is null || !_vm.CanToggleUsb) return;
        if (!status.Enabled)
        {
            var key = string.IsNullOrEmpty(status.KeyPath) ? DefaultSshKey() : status.KeyPath;
            var host = !string.IsNullOrEmpty(status.SshHost) ? status.SshHost : (status.SuggestedSshHost ?? "");
            var f = FormDialog.Show(this, "启用 USB 转发", "为 " + _vm.SelectedVm.Name + " 启用 USB 转发",
                "连接由本机 OpenSSH 使用密钥登录来宾，不保存或询问 SSH 密码。来宾需已安装 usbip 客户端、vhci-hcd 模块与配套 hsg-usb-guest 助手；主机公钥需已在 known_hosts 中受信任。启用只登记连接并验证助手，不会自动绑定或转发任何 USB 设备。虚拟机需保持运行。",
                new FormField { Key = "sshHost", Label = "客户机 SSH 地址（IPv4）", Value = host }, new FormField { Key = "sshPort", Label = "SSH 端口", Value = (status.SshPort > 0 ? status.SshPort : 22).ToString(CultureInfo.InvariantCulture) }, new FormField { Key = "sshUser", Label = "有权限调用 USB 助手的 SSH 用户名", Value = status.SshUser ?? "" }, new FormField { Key = "keyPath", Label = "SSH 私钥文件的本机绝对路径（不保存私钥内容）", Value = key });
            if (f is null) return;
            if (!int.TryParse(f["sshPort"], NumberStyles.Integer, CultureInfo.InvariantCulture, out var port) || port < 1 || port > 65535) { Warn("端口无效", "SSH 端口必须是 1–65535 的整数。"); return; }
            if (string.IsNullOrWhiteSpace(f["sshHost"]) || string.IsNullOrWhiteSpace(f["sshUser"]) || string.IsNullOrWhiteSpace(f["keyPath"])) { Warn("信息不完整", "请填写客户机地址、SSH 用户名和私钥路径。"); return; }
            await _vm.ExecuteOperationAsync(OperationId.EnableVmUsbForwarding, new Dictionary<string, object?> { ["sshHost"] = f["sshHost"].Trim(), ["sshPort"] = port, ["sshUser"] = f["sshUser"].Trim(), ["keyPath"] = f["keyPath"].Trim() }, "启用 USB 转发");
        }
        else
        {
            var owned = _vm.UsbDevices.Where(d => d.OwnedByThisVm).Select(d => d.Description).ToList();
            var warning = owned.Count > 0 ? "以下由当前虚拟机转发的设备将被断开并归还 Windows：\n" + string.Join("\n", owned.Select(x => "· " + x)) + "\n\n来宾会看到突然断开；未保存的传输可能中断。配置会保留，连接入口关闭，之后可重新启用。" : "当前没有由此虚拟机管理的已转发设备。停用会关闭连接入口；之后可重新启用，不会删除任何 USB 设备或驱动。";
            if (!Confirm("停用 USB 转发", "停用 " + _vm.SelectedVm.Name + " 的 USB 转发？", warning, owned.Count > 0)) return;
            await _vm.ExecuteOperationAsync(OperationId.DisableVmUsbForwarding, null, "停用 USB 转发");
        }
    }
    async void UsbForward_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || sender is not Button b || b.Tag is not UsbDeviceItemViewModel item || !item.CanClickForward || item.Device.BusId is not { } busId) return;
        var warning = "将整台设备移交给来宾 " + _vm.SelectedVm.Name + "：" + item.Description + "（总线 " + busId + "）。\n\n转发期间 Windows 宿主无法同时使用这个 USB 设备，其接口可能从宿主消失。若它是键盘、摄像头、网卡或存储等设备，相关任务可能中断。只有这里选中的设备会被绑定并挂接；其他共享设备不会自动移交。";
        if (new ConfirmDialog(this, "转发 USB 设备", item.Description + " → " + _vm.SelectedVm.Name, warning, true).ShowDialog() != true) return;
        await _vm.ExecuteOperationAsync(OperationId.AttachVmUsbDevice, new Dictionary<string, object?> { ["busId"] = busId }, "转发 USB 设备");
    }
    async void UsbRelease_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || sender is not Button b || b.Tag is not UsbDeviceItemViewModel item || !item.CanClickRelease || string.IsNullOrEmpty(item.Device.PersistedGuid)) return;
        if (!Confirm("停止转发 USB 设备", "停止转发 " + item.Description + "？", "将从来宾断开该整设备，并取消本应用为此设备记录的 usbipd 绑定，让它重新由 Windows 宿主独占。正在使用该设备的客户机程序或传输会中断；不会删除设备驱动、磁盘内容或固件。", true)) return;
        await _vm.ExecuteOperationAsync(OperationId.ReleaseVmUsbDevice, new Dictionary<string, object?> { ["persistedGuid"] = item.Device.PersistedGuid }, "停止转发 USB 设备");
    }

    public void SaveDiagnosticScreenshot(string path)
    {
        var root = (FrameworkElement)Content; root.UpdateLayout(); int fullW = Math.Max(1, (int)Math.Ceiling(ActualWidth)), fullH = Math.Max(1, (int)Math.Ceiling(ActualHeight)); int w = Math.Min(fullW, Math.Max(1, (int)Math.Ceiling(root.ActualWidth))), h = Math.Min(fullH, Math.Max(1, (int)Math.Ceiling(root.ActualHeight))); var rtb = new RenderTargetBitmap(fullW, fullH, 96, 96, PixelFormats.Pbgra32); rtb.Render(this); BitmapSource shot = new CroppedBitmap(rtb, new Int32Rect(0, 0, w, h)); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(shot)); var dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); using var fs = File.Create(path); enc.Save(fs);
    }
}
