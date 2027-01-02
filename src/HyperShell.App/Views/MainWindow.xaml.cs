using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using HyperShell.App.Services;
using HyperShell.App.ViewModels;
using HyperShell.Contracts;
using Microsoft.Win32;

namespace HyperShell.App.Views;

public partial class MainWindow : Window
{
    readonly MainViewModel _vm;
    readonly bool _closeToTray;
    TrayIconHost? _tray;
    bool _exitRequested;
    readonly Dictionary<Guid, Process> _consoles = new();
    ICollectionView? _view; DispatcherTimer? _timer; bool _loaded;
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr hWnd);
    [DllImport("user32.dll")] static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

    public MainWindow(IBackendClient backend, bool closeToTray = true)
    {
        _closeToTray = closeToTray; InitializeComponent(); _vm = new MainViewModel(backend); DataContext = _vm; _view = CollectionViewSource.GetDefaultView(_vm.Vms); _view.Filter = FilterVm; _loaded = true;
        _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) }; _timer.Tick += async (_, _) => { if (!IsVisible || WindowState == WindowState.Minimized) return; await _vm.PollAsync(); UpdateCount(); };
        Loaded += async (_, _) => { ApplyTheme(false); await _vm.InitializeAsync(); _timer.Start(); UpdateCount(); };
        Closed += async (_, _) => { _timer?.Stop(); _tray?.Dispose(); _tray = null; await backend.DisposeAsync(); };
        Closing += OnClosing;
        if (_closeToTray) Application.Current.SessionEnding += (_, _) => { _exitRequested = true; _timer?.Stop(); };
    }

    void OnClosing(object? sender, CancelEventArgs e)
    {
        if (_closeToTray && !_exitRequested) { e.Cancel = true; if (IsVisible) HideToTray(); return; }
        if (!_exitRequested && _vm.IsBusy && MessageBox.Show(this, "仍有操作在执行。直接退出不会撤回 Hyper-V 已接受的命令，且可能无法确认结果。仍要退出吗？", "Hyper-V 操作进行中", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) e.Cancel = true;
    }

    void HideToTray()
    {
        EnsureTray();
        _timer?.Stop();
        Hide();
        _vm.AddActivity("INFO", "主窗口已最小化到托盘", "HyperShellGui 仍在运行；单击托盘图标恢复，右键选择“退出 HyperShellGui”可退出。");
        _tray?.NotifyHiddenOnce();
    }

    void EnsureTray()
    {
        if (_tray is not null) return;
        _tray = new TrayIconHost();
        _tray.RestoreRequested += RestoreFromTray;
        _tray.ExitRequested += ExitFromTray;
    }

    void RestoreFromTray()
    {
        if (_exitRequested) return;
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
        var handle = new WindowInteropHelper(this).Handle;
        if (handle != IntPtr.Zero) SetForegroundWindow(handle);
        if (!_timer!.IsEnabled) _timer.Start();
    }

    void ExitFromTray()
    {
        if (_exitRequested) return;
        if (_vm.IsBusy)
        {
            RestoreFromTray();
            if (MessageBox.Show(this, "仍有操作在执行。直接退出不会撤回 Hyper-V 已接受的命令，且可能无法确认结果。仍要退出吗？", "Hyper-V 操作进行中", MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes) return;
        }
        _exitRequested = true;
        _timer?.Stop();
        Close();
    }

    internal async Task RunTrayDiagnosticAsync(string path)
    {
        var lines = new List<string> { $"STARTED visible={IsVisible} state={WindowState}" };
        Close();
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        lines.Add($"AFTER_CLOSE visible={IsVisible} hidden={!IsVisible} trayCreated={_tray is not null} exitRequested={_exitRequested}");
        _tray!.InvokeShowItemForDiagnostics();
        await Task.Delay(150);
        await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
        lines.Add($"AFTER_SHOW_MENU visible={IsVisible} state={WindowState} timer={_timer?.IsEnabled} exitRequested={_exitRequested}");
        await File.WriteAllLinesAsync(path, lines);
        _tray.InvokeExitItemForDiagnostics();
    }

    bool FilterVm(object o)
    {
        if (o is not VmItemViewModel v) return false; var q = SearchBox?.Text?.Trim(); if (!string.IsNullOrEmpty(q) && !(v.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase) || (v.Summary.Notes ?? "").Contains(q, StringComparison.CurrentCultureIgnoreCase))) return false;
        return FilterCombo?.SelectedIndex switch { 1 => v.State == VmPowerState.Running, 2 => v.State is VmPowerState.Paused or VmPowerState.PausedCritical, 3 => v.State is VmPowerState.Saved or VmPowerState.SavedCritical, 4 => v.State == VmPowerState.Off, 5 => v.State is not (VmPowerState.Running or VmPowerState.Paused or VmPowerState.PausedCritical or VmPowerState.Saved or VmPowerState.SavedCritical or VmPowerState.Off), _ => true };
    }
    void Search_Changed(object sender, TextChangedEventArgs e) { if (!_loaded) return; _view?.Refresh(); UpdateCount(); }
    void Filter_Changed(object sender, SelectionChangedEventArgs e) { if (!_loaded) return; _view?.Refresh(); UpdateCount(); }
    void UpdateCount() { if (CountText is not null && _view is not null) CountText.Text = $"{_view.Cast<object>().Count()} 台"; }

    void NavVms_Click(object sender, RoutedEventArgs e) => ShowWorkspace(0);
    async void NavSwitch_Click(object sender, RoutedEventArgs e) { ShowWorkspace(1); await _vm.RefreshAllAsync(true); }
    async void NavHost_Click(object sender, RoutedEventArgs e) { ShowWorkspace(2); await _vm.RefreshAllAsync(true); }
    void ShowWorkspace(int index)
    {
        VmWorkspace.Visibility = index == 0 ? Visibility.Visible : Visibility.Collapsed; SwitchWorkspace.Visibility = index == 1 ? Visibility.Visible : Visibility.Collapsed; HostWorkspace.Visibility = index == 2 ? Visibility.Visible : Visibility.Collapsed;
        NavVms.FontWeight = index == 0 ? FontWeights.SemiBold : FontWeights.Normal; NavSwitches.FontWeight = index == 1 ? FontWeights.SemiBold : FontWeights.Normal; NavHost.FontWeight = index == 2 ? FontWeights.SemiBold : FontWeights.Normal;
    }
    void SwitchList_SelectionChanged(object sender, SelectionChangedEventArgs e) { }
    void ToggleActivity_Click(object sender, RoutedEventArgs e) { ActivityPanel.Visibility = ActivityPanel.Visibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible; }

    void ApplyTheme(bool dark)
    {
        var dict = new ResourceDictionary { Source = new Uri(dark ? "Themes/Dark.xaml" : "Themes/Light.xaml", UriKind.Relative) }; if (Application.Current.Resources.MergedDictionaries.Count == 0) Application.Current.Resources.MergedDictionaries.Add(dict); else Application.Current.Resources.MergedDictionaries[0] = dict;
    }
    bool _dark; void Theme_Click(object sender, RoutedEventArgs e) { _dark = !_dark; ApplyTheme(_dark); _vm.AddActivity("INFO", "主题已切换", _dark ? "深色主题" : "浅色主题"); }

    void ImageConvert_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.IsConnected) { MessageBox.Show(this, "尚未连接后台助手。请先重试连接；只有演示模式可在未连接真实 Hyper-V 时模拟映像转换。", "独立磁盘映像转换", MessageBoxButton.OK, MessageBoxImage.Information); return; } var dialog = new DiskImageConvertWindow(_vm) { Owner = this }; dialog.ShowDialog();
    }
    async void Connect_Click(object sender, RoutedEventArgs e) => await _vm.ConnectAsync();
    async void Refresh_Click(object sender, RoutedEventArgs e) { if (!_vm.IsConnected) await _vm.ConnectAsync(); else await _vm.RefreshAllAsync(true); UpdateCount(); }

    string? PickFolder(string title, string? initial = null) { var d = new OpenFolderDialog { Title = title, Multiselect = false }; if (!string.IsNullOrWhiteSpace(initial) && Directory.Exists(initial)) d.InitialDirectory = initial; return d.ShowDialog(this) == true ? d.FolderName : null; }
    void Info(string title, string message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);
    void Warn(string title, string message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
    bool IsOff => _vm.SelectedVm?.State == VmPowerState.Off;
    bool Confirm(string title, string heading, string message, bool destructive = false) => new ConfirmDialog(this, title, heading, message, destructive).ShowDialog() == true;

    async void Start_Click(object sender, RoutedEventArgs e) => await _vm.ExecuteOperationAsync(OperationId.StartVm);
    async void Shutdown_Click(object sender, RoutedEventArgs e) { if (_vm.SelectedVm is null) return; if (!Confirm("正常关机", $"向 {_vm.SelectedVm.Name} 发送正常关机？", "Hyper-V 将请求客户机操作系统正常关机。若客户机无响应或未安装集成服务，操作可能失败或超时；应用不会自动升级为强制断电。", false)) return; await _vm.ExecuteOperationAsync(OperationId.ShutdownVm); }
    async void TurnOff_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null) return; if (new ConfirmDialog(this, "强制断电", $"强制关闭 {_vm.SelectedVm.Name}？", "这等同于直接拔掉电源。客户机内尚未保存的数据可能丢失，下次启动可能需要磁盘检查。正常关机失败时不会自动执行本操作。", true).ShowDialog() != true) return; await _vm.ExecuteOperationAsync(OperationId.TurnOffVm);
    }
    async void Pause_Click(object sender, RoutedEventArgs e) => await _vm.ExecuteOperationAsync(OperationId.SuspendVm);
    async void Resume_Click(object sender, RoutedEventArgs e) => await _vm.ExecuteOperationAsync(OperationId.ResumeVm);
    async void Reset_Click(object sender, RoutedEventArgs e) { if (_vm.SelectedVm is null) return; if (new ConfirmDialog(this, "重启电源", $"为 {_vm.SelectedVm.Name} 重启电源？", "将强制重启虚拟机的电源，效果类似突然断电后立即重新上电，而不是从客户机系统内部正常重启。内存中未保存的数据可能丢失，正在写入的磁盘也可能受损。\n\n此操作不会格式化虚拟磁盘，也不会还原检查点；虚拟机将从现有启动盘重新启动。", true).ShowDialog() != true) return; await _vm.ExecuteOperationAsync(OperationId.ResetVm); }
    async void Save_Click(object sender, RoutedEventArgs e) => await _vm.ExecuteOperationAsync(OperationId.SaveVm);
    async void DiscardSaved_Click(object sender, RoutedEventArgs e) { if (_vm.SelectedVm is null) return; if (!Confirm("丢弃已保存状态", $"丢弃 {_vm.SelectedVm.Name} 保存的会话？", "虚拟机将回到已关机状态，保存的内存/设备状态不可再恢复；磁盘内容保留。这不是删除检查点。", true)) return; await _vm.ExecuteOperationAsync(OperationId.DiscardSavedState); }

    void Console_Click(object sender, RoutedEventArgs e) => OpenConsole(nativeClipboard: false);
    void NativeClipboard_Click(object sender, RoutedEventArgs e) => OpenConsole(nativeClipboard: true);
    void OpenConsole(bool nativeClipboard)
    {
        var item = _vm.SelectedVm; if (item is null) return;
        if (_vm.ModeName.StartsWith("演示"))
        {
            if (nativeClipboard) { _vm.AddActivity("INFO", "原生剪贴板（演示）", "真实模式由 VMConnect 增强会话管理剪贴板，应用不再启动 SSH 轮询。"); Info("原生剪贴板", "原生剪贴板随 VMConnect 增强会话提供。\n\n真实模式会打开虚拟机控制台；来宾已启用增强会话并登录后，直接在控制台里使用 Ctrl+C / Ctrl+V。演示模式不会连接真实虚拟机，也不会读取剪贴板。"); }
            else { _vm.AddActivity("INFO", "控制台（演示）", "演示模式不会启动真实 VMConnect。真实模式将运行：vmconnect.exe localhost " + item.Name); Info("演示模式", "真实模式会在此打开微软原生 VMConnect：\nvmconnect.exe localhost \"" + item.Name + "\""); }
            return;
        }
        try
        {
            if (_consoles.TryGetValue(item.Id, out var existing))
            {
                try { if (!existing.HasExited) { existing.Refresh(); var h = existing.MainWindowHandle; if (h != IntPtr.Zero) { ShowWindow(h, 9); SetForegroundWindow(h); } _vm.AddActivity("INFO", nativeClipboard ? "原生剪贴板控制台已在运行" : "控制台已在运行", nativeClipboard ? "已尝试聚焦 " + item.Name + " 的 VMConnect。请在已登录的增强会话里复制粘贴；本应用未启动 SSH 轮询。" : "已尝试聚焦 " + item.Name + " 的 VMConnect 窗口。"); return; } } catch { }
            }
            var exe = Path.Combine(Environment.SystemDirectory, "vmconnect.exe"); if (!File.Exists(exe)) throw new FileNotFoundException("未找到 vmconnect.exe，请确认已安装 Hyper-V 管理工具。", exe);
            var psi = new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Environment.SystemDirectory }; psi.ArgumentList.Add("localhost"); psi.ArgumentList.Add(item.Name); var p = Process.Start(psi) ?? throw new InvalidOperationException("VMConnect 未启动。"); _consoles[item.Id] = p;
            if (nativeClipboard) _vm.AddActivity("INFO", "已打开原生剪贴板控制台", item.Name + " · vmconnect.exe PID " + p.Id + "；来宾需支持增强会话并已登录，之后直接使用 Ctrl+C / Ctrl+V。未启动 SSH 轮询。");
            else _vm.AddActivity("INFO", "已打开原生控制台", "vmconnect.exe localhost " + item.Name + " · PID " + p.Id);
        }
        catch (Exception ex) { _vm.AddActivity("ERROR", "打开控制台失败", ex.Message); Warn("控制台启动失败", ex.Message); }
    }

    void Settings_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanOpenSettings || _vm.SelectedVm is null) return;
        var settings = new VmSettingsWindow(_vm) { Owner = this }; settings.ShowDialog();
    }
    void VmList_RightClick(object sender, MouseButtonEventArgs e)
    {
        if (e.OriginalSource is not DependencyObject source) return;
        if (ItemsControl.ContainerFromElement(VmList, source) is ListBoxItem item && item.DataContext is VmItemViewModel target && !ReferenceEquals(_vm.SelectedVm, target)) { item.IsSelected = true; _vm.SelectedVm = target; }
    }
    void VmMenu_Opened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu || _vm.SelectedVm is null) return;
        menu.DataContext = _vm;
    }

    async void RevealVm_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanRevealVmFiles || _vm.SelectedVm is null) return;
        var locations = await _vm.GetVmFileLocationsAsync(); if (locations is null) return;
        if (_vm.ModeName.StartsWith("演示")) { Info("在资源管理器中显示（演示）", "演示模式不会打开真实文件夹。真实模式会打开资源管理器并选中：\n\n" + locations.ConfigurationPath); return; }
        var config = locations.ConfigurationPath; var directory = locations.ConfigurationDirectory;
        if (!InputRules.IsLocalAbsolutePath(config) || config.IndexOfAny(new[] { '"', '*', '?', '|', '<', '>' }) >= 0 || !InputRules.IsLocalAbsolutePath(directory)) { Warn("无法打开文件夹", "Hyper-V 返回的配置文件位置不是可安全打开的本机路径。"); return; }
        if (!File.Exists(config) || !Directory.Exists(directory)) { Warn("配置文件不存在", "当前找不到虚拟机配置文件或其目录，可能已被移动、删除或正在变更：\n" + config); return; }
        try
        {
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            var psi = new ProcessStartInfo { FileName = explorer, UseShellExecute = false }; psi.ArgumentList.Add("/select,"); psi.ArgumentList.Add(config);
            using var process = Process.Start(psi); _vm.AddActivity("INFO", "已在资源管理器中显示", config);
        }
        catch (Exception ex) { _vm.AddActivity("ERROR", "打开资源管理器失败", ex.Message); Warn("打开资源管理器失败", ex.Message); }
    }

    FormDialog CreateMoveVmDialog(VmFileLocations locations, VmItemViewModel selected)
    {
        var currentRoot = locations.StorageRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar); var defaultParent = Path.GetDirectoryName(currentRoot); if (string.IsNullOrWhiteSpace(defaultParent)) defaultParent = currentRoot;
        var suggested = Path.Combine(defaultParent, selected.Name); if (string.Equals(suggested.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar), currentRoot, StringComparison.OrdinalIgnoreCase)) suggested = currentRoot + "-moved";
        var diskLines = locations.DiskPaths.Count == 0 ? "（没有虚拟硬盘）" : string.Join("\n", locations.DiskPaths.Select(p => "· " + p));
        var info = "选择或输入这台虚拟机的完整目标目录。当前文件：\n" + locations.ConfigurationPath + "\n" + diskLines + "\n\n目标目录会成为新的存储根目录，Hyper-V 会在其中自动建立 Virtual Machines、Virtual Hard Disks 等子目录。目标可以是尚不存在的新文件夹，也可以是已存在的空文件夹，或者是当前存储根目录下的一个直接子文件夹。\n\n迁移后仍是同一台虚拟机（ID 不变），配置与虚拟硬盘将位于新目录，原位置不再保留这些文件，不是复制或克隆。\n\n仅支持已关机且没有检查点的虚拟机；外部 ISO 不会移动，与其他虚拟机共享的磁盘会被拒绝。移动中请勿关闭应用或强制终止 Hyper-V。";
        var fields = new[] { new FormField { Key = "destinationPath", Label = "目标目录（完整路径，可直接输入新路径或浏览选择已有空文件夹）", Value = suggested, Kind = "folder", DialogTitle = "选择虚拟机的目标目录" } };
        return new FormDialog(this, "移动虚拟机文件", "移动 " + selected.Name, info, fields);
    }

    async void MoveVm_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || !_vm.CanMoveVm) return; var selected = _vm.SelectedVm; var locations = await _vm.GetVmFileLocationsAsync(); if (locations is null) return;
        if (locations.SnapshotCount > 0) { Info("暂不支持带检查点移动", "这台虚拟机还有检查点。当前版本只移动已关机且没有检查点的虚拟机；请先在主界面处理检查点，或使用导出/克隆创建独立副本。"); return; }
        var dialog = CreateMoveVmDialog(locations, selected); if (dialog.ShowDialog() != true) return; var f = dialog.Values;
        var targetInput = f["destinationPath"].Trim();
        if (!InputRules.IsLocalAbsolutePath(targetInput)) { Warn("目标路径无效", "目标目录必须是本机绝对路径，不能是网络共享或包含 ..。"); return; }
        string targetPath; try { targetPath = Path.TrimEndingDirectorySeparator(Path.GetFullPath(targetInput)); } catch { Warn("目标路径无效", "无法解析目标文件夹路径。"); return; }
        var volumeRoot = Path.GetPathRoot(targetPath);
        if (string.IsNullOrEmpty(volumeRoot) || string.Equals(targetPath, Path.TrimEndingDirectorySeparator(volumeRoot), StringComparison.OrdinalIgnoreCase)) { Warn("目标路径无效", "请选择专用的虚拟机文件夹，不能直接把整个盘符根目录作为目标。"); return; }
        if (!InputRules.IsLocalDirectoryPath(targetPath)) { Warn("目标路径无效", "目录路径包含不支持的字符、通配符、保留设备名或首尾空格，请检查后重试。"); return; }
        if (_vm.ModeName.StartsWith("演示") == false)
        {
            if (File.Exists(targetPath)) { Warn("目标路径不可用", "目标路径已是一个现有文件，请选择文件夹路径：\n" + targetPath); return; }
            if (Directory.Exists(targetPath))
            {
                try
                {
                    if ((File.GetAttributes(targetPath) & FileAttributes.ReparsePoint) != 0) { Warn("目标路径不受支持", "目标文件夹是符号链接、联接点或其他重解析点。请选择普通本地文件夹。"); return; }
                    if (Directory.EnumerateFileSystemEntries(targetPath).Any()) { Warn("目标文件夹不为空", "为避免合并或覆盖其他文件，只能选择已存在的空文件夹，或输入一个尚不存在的新文件夹路径：\n" + targetPath); return; }
                }
                catch (Exception ex) { Warn("无法检查目标文件夹", ex.Message + "\n" + targetPath); return; }
            }
        }
        var diskLines = locations.DiskPaths.Count == 0 ? "（没有虚拟硬盘）" : string.Join("\n", locations.DiskPaths.Select(p => "· " + p));
        var warning = "源的当前文件位置：\n" + locations.ConfigurationPath + "\n" + diskLines + "\n\n完整目标目录：\n" + targetPath + "\n\nHyper-V 会将该目录作为新的存储根目录，并在其中放置 Virtual Machines 与 Virtual Hard Disks 等子目录。成功后原位置不再保留被迁移的虚拟机配置和虚拟硬盘，不是复制或克隆。虚拟机 ID 和名称保持不变。若目标位置空间不足、存在冲突或迁移中断，可能留下部分文件；应用不会自动删除或覆盖来“修复”。";
        if (!Confirm("确认移动虚拟机文件", "把 " + selected.Name + " 迁移到目标目录？", warning, true)) return;
        var r = await _vm.ExecuteOperationAsync(OperationId.MoveVm, new Dictionary<string, object?> { ["destinationPath"] = targetPath }, "移动 " + selected.Name + " 的文件");
        if (r is not null) Info("移动完成", r.Message + "\n\n新的虚拟机存储根目录：\n" + (r.MovedTo ?? targetPath) + (r.MovedDisks.Count > 0 ? "\n\n虚拟硬盘新路径：\n" + string.Join("\n", r.MovedDisks) : ""));
    }

    async void NewVm_Click(object sender, RoutedEventArgs e)
    {
        if (!_vm.CanUseGlobalActions) return; var swNames = new List<string> { "（不连接）" }; swNames.AddRange(_vm.Switches.Select(s => s.Name)); var defaultVhdDir = _vm.Host?.VirtualHardDiskPath ?? @"C:\Hyper-V";
        var fields = new[] { new FormField { Key = "name", Label = "虚拟机名称", Value = "" }, new FormField { Key = "path", Label = "虚拟机配置存放目录（留空使用 Hyper-V 默认路径）", Value = _vm.Host?.VirtualMachinePath ?? "", Kind = "folder", DialogTitle = "选择虚拟机配置存放目录" }, new FormField { Key = "generation", Label = "代次（创建后不可更改）", Value = "第 2 代（UEFI，推荐）", Kind = "combo", Options = new[] { "第 2 代（UEFI，推荐）", "第 1 代（BIOS）" } }, new FormField { Key = "cpu", Label = "虚拟处理器数量", Value = "2" }, new FormField { Key = "memoryMB", Label = "启动内存（MB，静态）", Value = "4096" }, new FormField { Key = "diskMode", Label = "磁盘", Value = "新建动态 VHDX", Kind = "combo", Options = new[] { "新建动态 VHDX", "新建固定 VHDX", "挂载已有磁盘", "暂不附加磁盘" } }, new FormField { Key = "diskPath", Label = "磁盘完整路径（新建或挂载时必填）", Value = Path.Combine(defaultVhdDir, "new-vm.vhdx"), Kind = "saveFile", DialogTitle = "选择虚拟磁盘的保存位置或已有磁盘", Filter = "虚拟磁盘 (*.vhdx;*.vhd)|*.vhdx;*.vhd", DefaultExtension = "vhdx" }, new FormField { Key = "diskSizeGB", Label = "新磁盘大小（GB，仅新建时使用）", Value = "32" }, new FormField { Key = "switchName", Label = "连接虚拟交换机（可选）", Value = "（不连接）", Kind = "combo", Options = swNames.ToArray() }, new FormField { Key = "isoPath", Label = "ISO 安装介质完整路径（可选）", Value = "", Kind = "openFile", DialogTitle = "选择 ISO 安装介质", Filter = "ISO 映像 (*.iso)|*.iso" }, new FormField { Key = "startAfterCreate", Label = "创建成功后立即启动（可选）", Value = "false", Kind = "checkbox" } };
        var f = FormDialog.Show(this, "新建空白虚拟机", "新建空白虚拟机", "按向导字段一次性描述虚拟机，由 Hyper-V PowerShell 创建。路径必须已存在，不会覆盖现有文件；失败时只清理本次确认新建的产物。", fields); if (f is null) return; if (string.IsNullOrWhiteSpace(f["name"])) { Warn("名称无效", "请输入虚拟机名称。"); return; }
        if (!int.TryParse(f["cpu"], out var cpu) || cpu < 1 || cpu > 512 || !long.TryParse(f["memoryMB"], out var mem) || mem < 32 || mem > 8388608) { Warn("输入无效", "vCPU 或内存数值超出范围。"); return; }
        var generation = f["generation"].StartsWith("第 1") ? 1 : 2; var mode = f["diskMode"] switch { "新建动态 VHDX" => "newDynamic", "新建固定 VHDX" => "newFixed", "挂载已有磁盘" => "attach", _ => "none" };
        var args = new Dictionary<string, object?> { ["name"] = f["name"], ["generation"] = generation, ["cpu"] = cpu, ["memoryMB"] = mem, ["diskMode"] = mode, ["startAfterCreate"] = f["startAfterCreate"] == "true" };
        if (!string.IsNullOrWhiteSpace(f["path"])) args["path"] = f["path"]; if (!string.IsNullOrWhiteSpace(f["isoPath"])) args["isoPath"] = f["isoPath"]; if (f["switchName"] != "（不连接）" && !string.IsNullOrWhiteSpace(f["switchName"])) args["switchName"] = f["switchName"];
        if (mode != "none") { if (string.IsNullOrWhiteSpace(f["diskPath"])) { Warn("缺少磁盘路径", "请填写已有磁盘路径或要新建的磁盘完整路径。"); return; } args["diskPath"] = f["diskPath"]; } if (mode is "newDynamic" or "newFixed") { if (!double.TryParse(f["diskSizeGB"], NumberStyles.Float, CultureInfo.InvariantCulture, out var gb) || !(gb > 0 && gb <= 65536)) { Warn("输入无效", "磁盘大小必须在 0–65536 GB 之间。"); return; } args["diskSizeGB"] = gb; }
        await _vm.ExecuteOperationAsync(OperationId.CreateVm, args, "新建空白虚拟机");
    }
    async void CreateCheckpoint_Click(object sender, RoutedEventArgs e) { if (_vm.SelectedVm is null) return; var f = FormDialog.Show(this, "创建检查点", "为 " + _vm.SelectedVm.Name + " 创建检查点", "运行中创建可能包含内存状态并需要一些时间；类型遵循本机 Hyper-V 默认。检查点不是备份。", new FormField { Key = "name", Label = "检查点名称", Value = "Checkpoint " + DateTime.Now.ToString("yyyy-MM-dd HHmmss") }); if (f is null || string.IsNullOrWhiteSpace(f["name"])) return; await _vm.ExecuteOperationAsync(OperationId.CreateCheckpoint, new Dictionary<string, object?> { ["name"] = f["name"] }); }
    async void RestoreCheckpoint_Click(object sender, RoutedEventArgs e) { if (_vm.SelectedVm is null || _vm.SelectedSnapshot is null) return; var s = _vm.SelectedSnapshot; if (!Confirm("恢复检查点", "恢复 " + _vm.SelectedVm.Name + " 到 " + s.Name + "？", "当前磁盘与（适用时的）内存状态将被该检查点取代，检查点之后写入的数据可能丢失。恢复期间请勿关闭应用或强制终止 Hyper-V 任务。", true)) return; await _vm.ExecuteOperationAsync(OperationId.RestoreCheckpoint, new Dictionary<string, object?> { ["snapshotId"] = s.Id.ToString() }); }
    async void DeleteCheckpoint_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || _vm.SelectedSnapshot is null) return; var s = _vm.SelectedSnapshot; var d = new ConfirmDialog(this, "删除检查点", "删除检查点 " + s.Name + "？", "Hyper-V 可能需要合并虚拟磁盘，耗时且不能撤回。如果要保留当前检查点下的较新检查点，请不要勾选同时删除子节点，否则可能因依赖关系失败。", true, null, "同时删除所有子检查点（若存在）"); if (d.ShowDialog() != true) return; await _vm.ExecuteOperationAsync(OperationId.DeleteCheckpoint, new Dictionary<string, object?> { ["snapshotId"] = s.Id.ToString(), ["includeChildren"] = d.DeleteDisksChecked });
    }
    async void NewSwitch_Click(object sender, RoutedEventArgs e)
    {
        var f = FormDialog.Show(this, "新建虚拟交换机", "新建虚拟交换机", "Internal 带宿主虚拟网卡，Private 仅虚拟机互连，External 绑定物理网卡并可能影响宿主网络。", new[] { new FormField { Key = "name", Label = "交换机名称", Value = "" }, new FormField { Key = "switchType", Label = "类型", Value = "Private", Kind = "combo", Options = new[] { "Private", "Internal", "External" } }, new FormField { Key = "netAdapterName", Label = "物理网卡名称（仅 External 必填，例如以太网）", Value = "" }, new FormField { Key = "allowManagementOS", Label = "允许宿主机管理操作系统共享此适配器（仅 External）", Value = "true", Kind = "checkbox" }, new FormField { Key = "notes", Label = "备注", Value = "" } }); if (f is null) return; var type = f["switchType"]; if (type == "External") { if (string.IsNullOrWhiteSpace(f["netAdapterName"])) { Warn("缺少物理网卡", "创建外部交换机必须填写本机物理网卡名称。"); return; } var cd = new ConfirmDialog(this, "外部交换机影响宿主网络", "创建外部交换机 " + f["name"] + "？", "绑定物理网卡可能在创建、切换绑定时短暂中断宿主网络，甚至使远程会话断开。应用不会自动回滚已绑定的网卡。", true, f["name"]); if (cd.ShowDialog() != true) return; } var args = new Dictionary<string, object?> { ["name"] = f["name"], ["switchType"] = type, ["allowManagementOS"] = f["allowManagementOS"] == "true", ["notes"] = f["notes"] }; if (type == "External") args["netAdapterName"] = f["netAdapterName"]; await _vm.ExecuteOperationAsync(OperationId.CreateSwitch, args, "创建虚拟交换机");
    }
    async void EditSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (SwitchList.SelectedItem is not SwitchInfo sw) { Info("未选择交换机", "请先在列表中选择要编辑的虚拟交换机。"); return; } var fields = new List<FormField> { new FormField { Key = "notes", Label = "备注", Value = sw.Notes }, new FormField { Key = "allowManagementOS", Label = "允许宿主机共享此适配器（仅 External 生效）", Value = sw.AllowManagementOS ? "true" : "false", Kind = "checkbox" } }; if (sw.SwitchType == "External") fields.Add(new FormField { Key = "netAdapterName", Label = "更换绑定的物理网卡名称（留空保持不变）", Value = "" }); var f = FormDialog.Show(this, "编辑虚拟交换机", sw.Name, "只修改备注、宿主共享或外部绑定；不重命名交换机。", fields.ToArray()); if (f is null) return; var args = new Dictionary<string, object?> { ["switchName"] = sw.Name, ["notes"] = f["notes"], ["allowManagementOS"] = f["allowManagementOS"] == "true" }; if (sw.SwitchType == "External" && !string.IsNullOrWhiteSpace(f.GetValueOrDefault("netAdapterName"))) { args["netAdapterName"] = f["netAdapterName"]; if (!Confirm("更改外部交换机物理绑定", "更改外部交换机的物理网卡绑定？", "热切换绑定可能短暂中断宿主网络，导致当前远程连接断开。应用不会自动回滚。", true)) return; } await _vm.ExecuteOperationAsync(OperationId.UpdateSwitch, args, "编辑虚拟交换机");
    }
    async void DeleteSwitch_Click(object sender, RoutedEventArgs e)
    {
        if (SwitchList.SelectedItem is not SwitchInfo sw) { Info("未选择交换机", "请先在列表中选择要删除的虚拟交换机。"); return; } var msg = $"将删除虚拟交换机 {sw.Name}（{sw.SwitchType}）。当前显示已连接适配器 {sw.ConnectedVmCount} 个。删除外部交换机可能中断宿主网络；不会自动删除任何虚拟机。";
        var d = new ConfirmDialog(this, "删除虚拟交换机", "删除 " + sw.Name + "？", msg, true, sw.Name); if (d.ShowDialog() != true) return; await _vm.ExecuteOperationAsync(OperationId.DeleteSwitch, new Dictionary<string, object?> { ["switchName"] = sw.Name }, "删除虚拟交换机");
    }

    async void SetHostPaths_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Host is null) return; var vmPath = PickFolder("选择默认虚拟机配置目录", _vm.Host.VirtualMachinePath); if (vmPath is null) return; var vhdPath = PickFolder("选择默认虚拟硬盘目录", _vm.Host.VirtualHardDiskPath); if (vhdPath is null) return; if (!Confirm("修改默认路径", "更新 Hyper-V 默认路径？", "默认虚拟机路径：" + vmPath + "\n默认虚拟硬盘路径：" + vhdPath + "\n此修改只影响之后新建虚拟机/磁盘的默认位置，不迁移现有文件。", true)) return; await _vm.ExecuteOperationAsync(OperationId.SetHostPaths, new Dictionary<string, object?> { ["vmPath"] = vmPath, ["vhdPath"] = vhdPath }, "修改默认路径");
    }
    async void ToggleEnhanced_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.Host is null) return; var target = !_vm.Host.EnhancedSessionModeEnabled; if (!Confirm("增强会话模式", "将宿主机增强会话模式" + (target ? "开启" : "关闭") + "？", "这会改变之后 VMConnect 的默认连接方式；实际能否使用还取决于客户机集成服务与系统支持。已打开的控制台不受影响。", true)) return; await _vm.ExecuteOperationAsync(OperationId.SetEnhancedSessionMode, new Dictionary<string, object?> { ["enabled"] = target }, "修改增强会话模式");
    }
    async void Export_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || !IsOff) { Info("需要先关机", "首版导出要求虚拟机已关机且没有检查点。"); return; } var folder = PickFolder("选择导出包所在的目标根目录", _vm.Host?.VirtualMachinePath); if (folder is null) return; var r = await _vm.ExecuteOperationAsync(OperationId.ExportVm, new Dictionary<string, object?> { ["destinationRoot"] = folder }, "导出 " + _vm.SelectedVm.Name); if (r is not null && !string.IsNullOrEmpty(r.ExportFolder)) Info("导出完成", r.Message + "\n\n" + r.ExportFolder);
    }
    async void Import_Click(object sender, RoutedEventArgs e)
    {
        var source = PickFolder("选择 Hyper-V 导出包目录（包含 .vmcx）"); if (source is null) return; var f = FormDialog.Show(this, "导入为新虚拟机", "导入导出包", "导入始终使用 -Copy -GenerateNewId 生成新虚拟机，不覆盖现有对象；结果保持关机。导出包及其中的配置视为不可信文件，仅解析，不执行其中任何脚本。", new FormField { Key = "newName", Label = "新虚拟机名称", Value = "Imported-" + DateTime.Now.ToString("HHmmss") }); if (f is null || string.IsNullOrWhiteSpace(f["newName"])) return; var dest = PickFolder("选择导入目标根目录", _vm.Host?.VirtualMachinePath); if (dest is null) return; await _vm.ExecuteOperationAsync(OperationId.ImportVm, new Dictionary<string, object?> { ["sourceFolder"] = source, ["newName"] = f["newName"], ["destinationRoot"] = dest }, "导入为新虚拟机");
    }
    async void Clone_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || !IsOff) { Info("需要先关机", "首版完整克隆要求虚拟机已关机且没有检查点。"); return; } var f = FormDialog.Show(this, "完整克隆虚拟机", "克隆 " + _vm.SelectedVm.Name, "将把配置和磁盘导出后导入为一个新 ID 的独立完整副本，源虚拟机不被修改。要求源已关机且没有检查点。目标需要足够磁盘空间，耗时取决于磁盘大小。", new FormField { Key = "newName", Label = "新虚拟机名称", Value = _vm.SelectedVm.Name + "-clone" }); if (f is null || string.IsNullOrWhiteSpace(f["newName"])) return; if (string.Equals(f["newName"], _vm.SelectedVm.Name, StringComparison.OrdinalIgnoreCase)) { Warn("名称冲突", "新虚拟机名称不能与源虚拟机相同。"); return; } var dest = PickFolder("选择克隆目标根目录", _vm.Host?.VirtualMachinePath); if (dest is null) return; await _vm.ExecuteOperationAsync(OperationId.CloneVm, new Dictionary<string, object?> { ["newName"] = f["newName"], ["destinationRoot"] = dest }, "完整克隆 " + _vm.SelectedVm.Name);
    }
    async void DeleteVm_Click(object sender, RoutedEventArgs e)
    {
        if (_vm.SelectedVm is null || !IsOff) { Info("需要先关机", "请先正常关闭虚拟机，再执行删除。应用不会在删除流程中自动强制关机。"); return; } var item = _vm.SelectedVm; var d = new ConfirmDialog(this, "删除虚拟机", "移除 " + item.Name + "？", "默认只移除 Hyper-V 中的虚拟机注册，磁盘文件全部保留。\n\n只有勾选下方选项，才会在移除注册后删除经引用扫描确认由该虚拟机独占的 VHD/VHDX。共享磁盘、其他虚拟机或其检查点引用的父盘、ISO，以及不属于该虚拟机挂载的磁盘文件不会被删除。删除的磁盘不进回收站。", true, item.Name, "同时删除此虚拟机独占的磁盘文件（不可恢复；默认不勾选）"); if (d.ShowDialog() != true) return; await _vm.ExecuteOperationAsync(OperationId.DeleteVm, new Dictionary<string, object?> { ["deleteOwnedDisks"] = d.DeleteDisksChecked, ["confirmationName"] = item.Name }, "删除 " + item.Name);
    }



    public void SaveDiagnosticScreenshot(string path)
    {
        var root = (FrameworkElement)Content; root.UpdateLayout(); int fullW = Math.Max(1, (int)Math.Ceiling(ActualWidth)), fullH = Math.Max(1, (int)Math.Ceiling(ActualHeight)); int w = Math.Min(fullW, Math.Max(1, (int)Math.Ceiling(root.ActualWidth))), h = Math.Min(fullH, Math.Max(1, (int)Math.Ceiling(root.ActualHeight))); var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(fullW, fullH, 96, 96, PixelFormats.Pbgra32); rtb.Render(this); System.Windows.Media.Imaging.BitmapSource shot = new System.Windows.Media.Imaging.CroppedBitmap(rtb, new Int32Rect(0, 0, w, h)); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(shot)); var dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); using var fs = File.Create(path); enc.Save(fs);
    }


    public async Task ApplyDiagnosticOptionsAsync(string[] args)
    {
        string? Opt(string name) { int i = Array.FindIndex(args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i + 1 < args.Length ? args[i + 1] : null; }
        var sel = Opt("--select"); if (!string.IsNullOrEmpty(sel)) { var it = _vm.Vms.FirstOrDefault(v => string.Equals(v.Name, sel, StringComparison.OrdinalIgnoreCase)); if (it is not null) { _vm.SelectedVm = it; for (int i = 0; i < 50 && _vm.SelectedDetail?.Id != it.Id; i++) await Task.Delay(80); } }
        if (string.Equals(Opt("--theme"), "dark", StringComparison.OrdinalIgnoreCase)) { _dark = true; ApplyTheme(true); }
        var view = Opt("--view") ?? "overview"; if (view == "snapshots") { ShowWorkspace(0); DetailTabs.SelectedIndex = 1; } else if (view == "switches") { ShowWorkspace(1); if (SwitchList.Items.Count > 0) SwitchList.SelectedIndex = 0; } else if (view == "host") { ShowWorkspace(2); } await Task.Yield();
    }

    public async Task CaptureMenuDiagnosticAsync(string path)
    {
        if (VmList.SelectedItem is not VmItemViewModel selected) return;
        VmList.UpdateLayout(); await Task.Delay(150); if (VmList.ItemContainerGenerator.ContainerFromItem(selected) is not ListBoxItem container || container.ContextMenu is not ContextMenu menu) return;
        menu.PlacementTarget = container; menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Bottom; menu.IsOpen = true;
        await Task.Delay(450); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); menu.UpdateLayout();
        int w = Math.Max(1, (int)Math.Ceiling(menu.ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(menu.ActualHeight)); var rtb = new System.Windows.Media.Imaging.RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(menu); var enc = new System.Windows.Media.Imaging.PngBitmapEncoder(); enc.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rtb)); var dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); using (var fs = File.Create(path)) enc.Save(fs);
        var details = string.Join(" | ", menu.Items.Cast<object>().Select(x => x is FrameworkElement fe ? fe.GetType().Name + ":" + fe.ActualHeight + "/" + fe.DesiredSize.Height : x.GetType().Name)); await File.WriteAllTextAsync(path + ".txt", "menu=" + menu.ActualWidth + "x" + menu.ActualHeight + " desired=" + menu.DesiredSize + " render=" + menu.RenderSize + " count=" + menu.Items.Count + "\n" + details);
        menu.IsOpen = false;
    }
    public async Task CaptureSettingsDiagnosticAsync(string section, string path)
    {
        var window = new VmSettingsWindow(_vm) { Owner = this }; window.Show();
        await Task.Delay(1200); window.SelectSection(section); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); await Task.Delay(250); window.UpdateLayout(); window.SaveDiagnosticScreenshot(path); window.Close();
    }
    public async Task CaptureConvertDiagnosticAsync(string path)
    {
        var disk = _vm.SelectedDetail?.Disks.FirstOrDefault(); if (disk is null) return; var dialog = new DiskConvertDialog(this, disk, _vm.IsDemo) { Owner = this }; dialog.Show();
        await Task.Delay(400); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); dialog.UpdateLayout(); var content = (FrameworkElement)dialog.Content; await File.WriteAllTextAsync(path + ".txt", "window=" + dialog.ActualWidth + "x" + dialog.ActualHeight + " desired=" + dialog.DesiredSize + " width=" + dialog.Width + " height=" + dialog.Height + " root=" + content.ActualWidth + "x" + content.ActualHeight + " rootDesired=" + content.DesiredSize); dialog.SaveDiagnosticScreenshot(path); dialog.Close();
    }
    public async Task CaptureImageConvertDiagnosticAsync(string path)
    {
        var dialog = new DiskImageConvertWindow(_vm) { Owner = this }; dialog.Show(); await dialog.PrepareDiagnosticAsync(@"D:\Lab Images\ubuntu-appliance.vmdk", @"D:\Lab Images\ubuntu-appliance.vhdx", "vhdx"); await Task.Delay(300); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); dialog.UpdateLayout(); await File.WriteAllTextAsync(path + ".txt", "window=" + dialog.ActualWidth + "x" + dialog.ActualHeight + " desired=" + dialog.DesiredSize + " width=" + dialog.Width + " height=" + dialog.Height); dialog.SaveDiagnosticScreenshot(path); dialog.Close();
    }
    public async Task CaptureMoveDiagnosticAsync(string path)
    {
        if (_vm.SelectedVm is null) return; var locations = await _vm.GetVmFileLocationsAsync(); if (locations is null) return;
        var dialog = CreateMoveVmDialog(locations, _vm.SelectedVm); dialog.Show();
        await Task.Delay(400); await Dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle); dialog.UpdateLayout(); var content = (FrameworkElement)dialog.Content; await File.WriteAllTextAsync(path + ".txt", "window=" + dialog.ActualWidth + "x" + dialog.ActualHeight + " desired=" + dialog.DesiredSize + " width=" + dialog.Width + " height=" + dialog.Height + " root=" + content.ActualWidth + "x" + content.ActualHeight + " rootDesired=" + content.DesiredSize); dialog.SaveDiagnosticScreenshot(path); dialog.Close();
    }

}
