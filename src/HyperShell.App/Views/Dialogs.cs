using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;
using HyperShell.Contracts;
using HyperShell.App.ViewModels;

namespace HyperShell.App.Views;

public sealed class FormField
{
    public string Key { get; init; } = ""; public string Label { get; init; } = ""; public string Value { get; init; } = "";
    public string Kind { get; init; } = "text"; public string[] Options { get; init; } = Array.Empty<string>();
    public string DialogTitle { get; init; } = ""; public string Filter { get; init; } = ""; public string DefaultExtension { get; init; } = "";
}

public sealed class ConfirmDialog : Window
{
    public bool DeleteDisksChecked { get; private set; }
    readonly TextBox? _typeBox; readonly string? _expected; readonly Button _ok; readonly CheckBox? _diskBox;

    public ConfirmDialog(Window owner, string title, string heading, string message, bool destructive = false, string? typeToConfirm = null, string? optionalCheckbox = null)
    {
        Owner = owner; Title = title; Width = 540; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false;
        Dialogs.StyleWindow(this); _expected = typeToConfirm;
        var root = new Grid { Margin = new Thickness(24) }; root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var head = new TextBlock { Text = heading, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) }; Grid.SetRow(head, 0); root.Children.Add(head);
        var body = new TextBlock { Text = message, TextWrapping = TextWrapping.Wrap, LineHeight = 22, FontSize = 13 }; Grid.SetRow(body, 1); root.Children.Add(body);
        var stack = new StackPanel { Margin = new Thickness(0, 14, 0, 0) }; Grid.SetRow(stack, 2); root.Children.Add(stack);
        if (!string.IsNullOrEmpty(typeToConfirm)) { stack.Children.Add(new TextBlock { Text = $"请输入名称 “{typeToConfirm}” 以确认：", Margin = new Thickness(0, 0, 0, 5) }); _typeBox = new TextBox { Height = 32 }; _typeBox.TextChanged += (_, _) => Update(); stack.Children.Add(_typeBox); }
        if (!string.IsNullOrEmpty(optionalCheckbox)) { _diskBox = new CheckBox { Content = optionalCheckbox, Margin = new Thickness(0, 14, 0, 0), Foreground = (Brush)Application.Current.FindResource("TextBrush") }; stack.Children.Add(_diskBox); }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 22, 0, 0) }; Grid.SetRow(buttons, 4); root.Children.Add(buttons);
        var cancel = new Button { Content = "取消", MinWidth = 88, IsCancel = true, Margin = new Thickness(8, 0, 0, 0) }; buttons.Children.Add(cancel);
        _ok = new Button { Content = destructive ? "确认并继续" : "确认", MinWidth = 108, Margin = new Thickness(8, 0, 0, 0) }; if (destructive) _ok.Style = (Style)Application.Current.FindResource("DangerButton"); else _ok.Style = (Style)Application.Current.FindResource("AccentButton"); _ok.IsDefault = true; _ok.Click += (_, _) => { DeleteDisksChecked = _diskBox?.IsChecked == true; DialogResult = true; }; buttons.Children.Add(_ok);
        Content = root; Loaded += (_, _) => { _typeBox?.Focus(); Update(); };
    }
    void Update() { if (_ok is null) return; _ok.IsEnabled = _expected is null || string.Equals(_typeBox?.Text, _expected, StringComparison.Ordinal); }
}

public sealed class FormDialog : Window
{
    readonly Dictionary<string, Control> _controls = new();
    public Dictionary<string, string> Values { get; } = new();

    public FormDialog(Window owner, string title, string heading, string? intro, IEnumerable<FormField> fields, string okText = "确定")
    {
        Owner = owner; Title = title; Width = 540; SizeToContent = SizeToContent.Height; MaxHeight = 760; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Dialogs.StyleWindow(this);
        var outer = new DockPanel { Margin = new Thickness(24) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 20, 0, 0) }; DockPanel.SetDock(buttons, Dock.Bottom); outer.Children.Add(buttons);
        var cancel = new Button { Content = "取消", MinWidth = 84, IsCancel = true }; buttons.Children.Add(cancel); var ok = new Button { Content = okText, MinWidth = 96, Margin = new Thickness(8, 0, 0, 0), Style = (Style)Application.Current.FindResource("AccentButton"), IsDefault = true }; ok.Click += (_, _) => { if (Collect()) DialogResult = true; }; buttons.Children.Add(ok);
        var panel = new StackPanel(); var scroll = new ScrollViewer { Content = panel, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; outer.Children.Add(scroll);
        panel.Children.Add(new TextBlock { Text = heading, FontSize = 19, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        if (!string.IsNullOrWhiteSpace(intro)) panel.Children.Add(new TextBlock { Text = intro, TextWrapping = TextWrapping.Wrap, Foreground = (Brush)Application.Current.FindResource("MutedBrush"), Margin = new Thickness(0, 0, 0, 10), LineHeight = 20 });
        foreach (var f in fields)
        {
            panel.Children.Add(new TextBlock { Text = f.Label, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 9, 0, 5) });
            if (f.Kind is "folder" or "openFile" or "saveFile")
            {
                var box = new TextBox { Text = f.Value, Height = 32 };
                var browse = new Button { Content = "浏览…", Height = 32, MinWidth = 78, Padding = new Thickness(12, 0, 12, 0), Margin = new Thickness(8, 0, 0, 0), ToolTip = "打开资源管理器选择路径" };
                browse.Click += (_, _) => { var picked = BrowsePath(this, f, box.Text); if (picked is not null) box.Text = picked; };
                var row = new Grid(); row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                Grid.SetColumn(box, 0); Grid.SetColumn(browse, 1); row.Children.Add(box); row.Children.Add(browse);
                _controls[f.Key] = box; panel.Children.Add(row); continue;
            }
            Control input;
            switch (f.Kind)
            {
                case "checkbox": input = new CheckBox { Content = f.Label, IsChecked = string.Equals(f.Value, "true", StringComparison.OrdinalIgnoreCase), Margin = new Thickness(0, 2, 0, 4) }; panel.Children.RemoveAt(panel.Children.Count - 1); break;
                case "combo": input = new ComboBox { ItemsSource = f.Options, SelectedItem = f.Options.Contains(f.Value) ? f.Value : f.Options.FirstOrDefault(), Height = 32 }; break;
                case "multiline": input = new TextBox { Text = f.Value, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 78, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; break;
                default: input = new TextBox { Text = f.Value, Height = 32 }; break;
            }
            _controls[f.Key] = input; panel.Children.Add(input);
        }
        Content = outer; Loaded += (_, _) => _controls.Values.OfType<TextBox>().FirstOrDefault(t => t.IsVisible)?.Focus();
    }

    static (string? Directory, string? Name) SuggestFileLocation(string? current)
    {
        if (string.IsNullOrWhiteSpace(current)) return (null, null);
        try
        {
            var path = current.Trim();
            var dir = Path.GetDirectoryName(path);
            var name = Path.GetFileName(path);
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) name = null;
            var existingDir = NearestExistingDirectory(dir);
            return (existingDir, string.IsNullOrWhiteSpace(name) ? null : name);
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return (null, null);
        }
    }

    static string? NearestExistingDirectory(string? current)
    {
        if (string.IsNullOrWhiteSpace(current)) return null;
        try
        {
            var path = Path.GetFullPath(current.Trim());
            while (!string.IsNullOrEmpty(path))
            {
                if (Directory.Exists(path)) return path;
                path = Path.GetDirectoryName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            }
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or NotSupportedException or UnauthorizedAccessException or System.Security.SecurityException) { }
        return null;
    }

    static string? BrowsePath(Window owner, FormField field, string? current)
    {
        if (field.Kind == "folder")
        {
            var dialog = new OpenFolderDialog { Title = field.DialogTitle, Multiselect = false };
            var initialFolder = NearestExistingDirectory(current);
            if (initialFolder is not null) dialog.InitialDirectory = initialFolder;
            return dialog.ShowDialog(owner) == true ? dialog.FolderName : null;
        }
        var location = SuggestFileLocation(current);
        if (field.Kind == "saveFile")
        {
            var dialog = new SaveFileDialog { Title = field.DialogTitle, Filter = field.Filter, DefaultExt = field.DefaultExtension, AddExtension = true, OverwritePrompt = false, CheckFileExists = false, CheckPathExists = true, InitialDirectory = location.Directory ?? "", FileName = location.Name ?? "" };
            return dialog.ShowDialog(owner) == true ? dialog.FileName : null;
        }
        var open = new OpenFileDialog { Title = field.DialogTitle, Filter = field.Filter, CheckFileExists = true, CheckPathExists = true, Multiselect = false, InitialDirectory = location.Directory ?? "", FileName = location.Name ?? "" };
        return open.ShowDialog(owner) == true ? open.FileName : null;
    }

    bool Collect()
    {
        Values.Clear(); foreach (var kv in _controls) { Values[kv.Key] = kv.Value switch { TextBox t => t.Text, ComboBox c => c.SelectedItem?.ToString() ?? "", CheckBox cb => cb.IsChecked == true ? "true" : "false", _ => "" }; } return true;
    }

    public void SaveDiagnosticScreenshot(string path)
    {
        ((FrameworkElement)Content).UpdateLayout(); int w = Math.Max(1, (int)Math.Ceiling(ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(ActualHeight)); var visual = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); visual.Render(this); var backdrop = new DrawingVisual(); using (var dc = backdrop.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h)); dc.DrawImage(visual, new Rect(0, 0, w, h)); } var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(backdrop); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb)); var dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); using var fs = File.Create(path); enc.Save(fs);
    }

    public static Dictionary<string, string>? Show(Window owner, string title, string heading, string? intro, params FormField[] fields) { var d = new FormDialog(owner, title, heading, intro, fields); return d.ShowDialog() == true ? d.Values : null; }
}

public sealed class BootOrderDialog : Window
{
    readonly ListBox _list; public List<string> Result { get; private set; } = new();
    public BootOrderDialog(Window owner, IEnumerable<string> devices)
    {
        Owner = owner; Title = "编辑启动顺序"; Width = 470; SizeToContent = SizeToContent.Height; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Dialogs.StyleWindow(this);
        var root = new DockPanel { Margin = new Thickness(24) }; var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 18, 0, 0) }; DockPanel.SetDock(buttons, Dock.Bottom); root.Children.Add(buttons);
        var cancel = new Button { Content = "取消", MinWidth = 84, IsCancel = true }; buttons.Children.Add(cancel); var ok = new Button { Content = "保存顺序", MinWidth = 100, Margin = new Thickness(8, 0, 0, 0), Style = (Style)Application.Current.FindResource("AccentButton"), IsDefault = true }; ok.Click += (_, _) => { Result = _list!.Items.Cast<string>().ToList(); DialogResult = true; }; buttons.Children.Add(ok);
        var side = new StackPanel { Width = 92, Margin = new Thickness(12, 0, 0, 0) }; DockPanel.SetDock(side, Dock.Right); root.Children.Add(side);
        _list = new ListBox { Height = 220 }; foreach (var d in devices) _list.Items.Add(d); root.Children.Add(_list);
        var up = new Button { Content = "↑ 上移", Margin = new Thickness(0, 0, 0, 8) }; var down = new Button { Content = "↓ 下移" }; side.Children.Add(up); side.Children.Add(down);
        void Move(int delta) { int i = _list.SelectedIndex, j = i + delta; if (i < 0 || j < 0 || j >= _list.Items.Count) return; var item = _list.Items[i]; _list.Items.RemoveAt(i); _list.Items.Insert(j, item); _list.SelectedIndex = j; }
        up.Click += (_, _) => Move(-1); down.Click += (_, _) => Move(1); _list.SelectionChanged += (_, _) => { up.IsEnabled = _list.SelectedIndex > 0; down.IsEnabled = _list.SelectedIndex >= 0 && _list.SelectedIndex < _list.Items.Count - 1; }; if (_list.Items.Count > 0) _list.SelectedIndex = 0;
        var head = new TextBlock { Text = "启动顺序（越靠上越先启动）", FontSize = 17, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 12), TextWrapping = TextWrapping.Wrap }; DockPanel.SetDock(head, Dock.Top); root.Children.Add(head); Content = root;
    }
}

public sealed class DiskConvertDialog : Window
{
    readonly VmDiskInfo _disk; readonly bool _demo; readonly TextBox _path; readonly TextBlock _estimate, _message, _freeSpace; readonly Button _confirm; readonly RadioButton _vhdx, _vhd, _dynamic, _fixed; readonly CheckBox _switch; readonly string _sourceDir; bool _setting;
    public string TargetPath { get; private set; } = ""; public string TargetType { get; private set; } = ""; public bool SwitchToConverted { get; private set; }
    string SelectedFormat => _vhd?.IsChecked == true ? "VHD" : "VHDX";
    string SelectedType => _fixed?.IsChecked == true ? "Fixed" : "Dynamic";
    string SourceFormat => _disk.VhdFormat.ToUpperInvariant();
    bool SourceDynamic => string.Equals(_disk.VhdType, "Dynamic", StringComparison.OrdinalIgnoreCase);

    public DiskConvertDialog(Window owner, VmDiskInfo disk, bool demoMode = false)
    {
        _disk = disk; _demo = demoMode; Owner = owner; Title = "转换磁盘格式"; Width = 660; SizeToContent = SizeToContent.Height; MaxHeight = 860; ResizeMode = ResizeMode.NoResize; WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Dialogs.StyleWindow(this);
        _sourceDir = Path.GetDirectoryName(disk.Path) ?? "";
        var root = new StackPanel { Margin = new Thickness(24) }; var heading = new TextBlock { Text = "转换磁盘格式", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) }; root.Children.Add(heading);
        root.Children.Add(Note("将所选磁盘离线转换到新文件。原文件始终保留，不提供自动删除。", 12, "MutedBrush", new Thickness(0, 0, 0, 14)));
        var source = Card(); var sp = new StackPanel(); source.Child = sp; sp.Children.Add(Note("源磁盘", 12, "MutedBrush", new Thickness(0, 0, 0, 4))); sp.Children.Add(new TextBlock { Text = disk.Path, FontFamily = new FontFamily("Consolas"), FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) });
        var summary = disk.VhdTypeText + "  ·  虚拟容量 " + (disk.VirtualSizeBytes is long vs && vs > 0 ? MainViewModel.FormatBytes(vs) : "未知") + "  ·  宿主文件 " + (disk.FileSizeBytes is long fs ? MainViewModel.FormatBytes(fs) : "未知") + "  ·  " + disk.ControllerType + " 控制器 " + disk.ControllerNumber + " / 位置 " + disk.ControllerLocation;
        sp.Children.Add(new TextBlock { Text = summary, FontSize = 12, Foreground = Resource("TextBrush"), TextWrapping = TextWrapping.Wrap }); root.Children.Add(source);

        root.Children.Add(Section("目标格式")); var formats = new StackPanel { Orientation = Orientation.Horizontal }; root.Children.Add(formats); _vhdx = Option("VHDX  ·  现代格式（推荐）", true); _vhd = Option("VHD  ·  旧式兼容格式", false); formats.Children.Add(_vhdx); formats.Children.Add(_vhd);
        root.Children.Add(Note("VHDX 支持更大的容量和更可靠的断电保护；旧式 VHD 用于兼容旧工具，容量上限 2040 GB。", 11, "MutedBrush", new Thickness(2, 0, 0, 10)));
        root.Children.Add(Section("目标磁盘类型")); var types = new StackPanel { Orientation = Orientation.Horizontal }; root.Children.Add(types); var defaultFixed = SourceFormat == "VHDX" && SourceDynamic; _dynamic = Option("动态扩展（推荐）", !defaultFixed); _fixed = Option("固定大小", defaultFixed); types.Children.Add(_dynamic); types.Children.Add(_fixed);
        _estimate = Note("", 11, "MutedBrush", new Thickness(2, 0, 0, 10)); root.Children.Add(_estimate);

        root.Children.Add(Section("目标文件")); var pathRow = new Grid(); pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) }); pathRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto }); _path = new TextBox { Height = 34, VerticalContentAlignment = VerticalAlignment.Center }; Grid.SetColumn(_path, 0); pathRow.Children.Add(_path); var browse = new Button { Content = "浏览…", Margin = new Thickness(8, 0, 0, 0), MinWidth = 76 }; Grid.SetColumn(browse, 1); pathRow.Children.Add(browse); root.Children.Add(pathRow);
        _freeSpace = Note("", 11, "MutedBrush", new Thickness(2, 4, 0, 0)); root.Children.Add(_freeSpace); _message = Note("", 12, "DangerBrush", new Thickness(2, 6, 0, 0)); root.Children.Add(_message);

        root.Children.Add(Section("转换之后")); _switch = new CheckBox { Content = "成功后让这台虚拟机改用新磁盘（原文件始终保留）", IsChecked = true, Margin = new Thickness(0, 0, 0, 2) }; root.Children.Add(_switch); root.Children.Add(Note("取消勾选时只生成并校验新文件；虚拟机仍使用重新挂回的原磁盘。无论哪种方式，都不会删除或覆盖原文件。", 11, "MutedBrush", new Thickness(22, 0, 0, 10)));

        var warn = new Border { Background = Resource("WarningSoftBrush"), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 2, 0, 4) }; warn.Child = new TextBlock { Text = "转换可能很慢，期间虚拟机必须保持关机。Hyper-V 要求先暂时从虚拟机配置解除源盘挂载；若应用或宿主异常中断，下次启动会依据恢复记录将原磁盘挂回。请勿强制关机、重启或终止 Hyper-V。", FontSize = 12, Foreground = Resource("TextBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 19 }; root.Children.Add(warn);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 16, 0, 0) }; var cancel = new Button { Content = "取消", MinWidth = 84, IsCancel = true }; buttons.Children.Add(cancel); _confirm = new Button { Content = "开始转换", MinWidth = 108, Margin = new Thickness(8, 0, 0, 0), Style = (Style)Application.Current.FindResource("AccentButton"), IsDefault = true }; buttons.Children.Add(_confirm); root.Children.Add(buttons); Content = root;

        foreach (var rb in new[] { _vhdx, _vhd }) rb.Checked += (_, _) => OptionChanged();
        foreach (var rb in new[] { _dynamic, _fixed }) rb.Checked += (_, _) => OptionChanged();
        _path.TextChanged += (_, _) => { if (!_setting) { UpdateEstimateAndFreeSpace(); Validate(); } };
        browse.Click += (_, _) => Browse(); _confirm.Click += (_, _) => { if (!Validate()) return; TargetPath = _path.Text.Trim(); TargetType = SelectedType; SwitchToConverted = _switch.IsChecked == true; DialogResult = true; };
        _setting = true; _path.Text = SuggestPath(); _setting = false; UpdateEstimateAndFreeSpace(); Validate();
    }

    static Brush Resource(string key) => (Brush)Application.Current.FindResource(key);
    static TextBlock Note(string text, double size, string brush, Thickness margin) => new() { Text = text, FontSize = size, Foreground = Resource(brush), TextWrapping = TextWrapping.Wrap, Margin = margin };
    static Border Card() => new() { Background = Resource("SurfaceAltBrush"), BorderBrush = Resource("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 12) };
    static TextBlock Section(string text) => new() { Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 4, 0, 6) };
    static RadioButton Option(string text, bool selected) => new() { Content = text, IsChecked = selected, Foreground = Resource("TextBrush"), Margin = new Thickness(0, 0, 22, 4), VerticalContentAlignment = VerticalAlignment.Center };
    string SuggestPath()
    {
        var dir = _sourceDir; if (string.IsNullOrWhiteSpace(dir)) dir = @"D:\Hyper-V"; var ext = SelectedFormat == "VHD" ? ".vhd" : ".vhdx";
        var suffix = SelectedType == "Fixed" ? "-fixed" : (SourceFormat == "VHD" ? "-converted" : "-dynamic"); if (SelectedType == "Dynamic" && SourceFormat == "VHDX" && !SourceDynamic) suffix = "-dynamic";
        return Path.Combine(dir, Path.GetFileNameWithoutExtension(_disk.Path) + suffix + ext);
    }
    void OptionChanged() { if (_setting) return; _setting = true; _path.Text = SuggestPath(); _setting = false; UpdateEstimateAndFreeSpace(); Validate(); }
    void Browse()
    {
        var format = SelectedFormat; var dialog = new SaveFileDialog { Title = "选择转换后的新磁盘文件", Filter = format == "VHD" ? "旧式虚拟硬盘 (*.vhd)|*.vhd" : "VHDX 虚拟硬盘 (*.vhdx)|*.vhdx", DefaultExt = format == "VHD" ? ".vhd" : ".vhdx", AddExtension = true, OverwritePrompt = false, FileName = Path.GetFileName(_path.Text) };
        if (!string.IsNullOrWhiteSpace(_sourceDir) && Directory.Exists(_sourceDir)) dialog.InitialDirectory = _sourceDir; if (dialog.ShowDialog(this) != true) return; var chosen = dialog.FileName; _setting = true; if (format == "VHDX" && chosen.EndsWith(".vhd", StringComparison.OrdinalIgnoreCase)) { _vhd.IsChecked = true; } _path.Text = chosen; _setting = false; UpdateEstimateAndFreeSpace(); Validate();
    }
    long RequiredBytes(out bool known)
    {
        known = false; var virtualSize = _disk.VirtualSizeBytes ?? 0; var actual = _disk.FileSizeBytes ?? 0; if (SelectedType == "Fixed") { if (virtualSize > 0) { known = true; return virtualSize + 64L * 1024 * 1024; } return 0; } if (actual > 0) { known = true; return actual + 64L * 1024 * 1024; } return 0;
    }
    void UpdateEstimateAndFreeSpace()
    {
        var need = RequiredBytes(out var known); var kind = SelectedType == "Fixed" ? "固定大小目标会按虚拟容量预占空间" : "动态扩展目标按源盘当前宿主大小加 64 MiB 预留估算";
        _estimate.Text = known ? kind + "：至少预留 " + MainViewModel.FormatBytes(need) + "。实际写入量由 Hyper-V 决定。" : kind + "；源磁盘容量信息不足，执行时核对。";
        if (_demo) { _freeSpace.Text = "演示模式：不读取真实磁盘或卷空间，也不会写入文件。"; _freeSpace.ToolTip = null; return; }
        try { var root = Path.GetPathRoot(_path.Text.Trim()); if (string.IsNullOrWhiteSpace(root)) throw new IOException("缺少盘符"); var drive = new DriveInfo(root); if (!drive.IsReady) throw new IOException("卷未就绪"); _freeSpace.Text = "目标卷 " + drive.Name.TrimEnd('\\') + " 当前可用 " + MainViewModel.FormatBytes(drive.AvailableFreeSpace) + "（空间会随其他程序读写变化）。"; _freeSpace.ToolTip = known ? "本次转换的预检下限：" + need + " 字节。" : null; } catch { _freeSpace.Text = _demo ? "演示模式不检查真实卷空间。" : "无法读取目标卷可用空间；执行时由 Hyper-V 核对。"; _freeSpace.ToolTip = null; }
    }
    public void SaveDiagnosticScreenshot(string path)
    {
        ((FrameworkElement)Content).UpdateLayout(); int w = Math.Max(1, (int)Math.Ceiling(ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(ActualHeight)); var visual = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); visual.Render(this); var backdrop = new DrawingVisual(); using (var dc = backdrop.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h)); dc.DrawImage(visual, new Rect(0, 0, w, h)); } var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(backdrop); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb)); var dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); using var fs = File.Create(path); enc.Save(fs);
    }

    bool Validate()
    {
        string? error = null; var target = _path.Text.Trim(); var format = SelectedFormat; var type = SelectedType; var expected = format == "VHD" ? ".vhd" : ".vhdx";
        if (string.IsNullOrWhiteSpace(target)) error = "请输入目标文件路径。";
        else if (!InputRules.IsLocalAbsolutePath(target)) error = "目标必须是带盘符的本机绝对路径，不能是 UNC 或包含 ..。";
        else { try { target = Path.GetFullPath(target); } catch { error = "目标路径格式无效。"; } }
        if (error is null && Path.GetExtension(target).ToLowerInvariant() != expected) error = "目标扩展名必须与所选格式一致（" + expected + "）。";
        if (error is null && string.Equals(target, Path.GetFullPath(_disk.Path), StringComparison.OrdinalIgnoreCase)) error = "目标路径不能与源磁盘相同。";
        if (error is null && format == SourceFormat && type.Equals(_disk.VhdType, StringComparison.OrdinalIgnoreCase)) error = "目标格式和类型与源磁盘相同，无需转换。";
        if (error is null && format == "VHD" && _disk.VirtualSizeBytes is long vs && vs > 2040L * 1024 * 1024 * 1024) error = "旧式 VHD 容量上限为 2040 GB，源磁盘超出限制，请选择 VHDX。";
        if (error is null && (File.Exists(target) || Directory.Exists(target))) error = "目标路径已存在；转换不会覆盖任何已有文件。";
        if (error is null && !_demo) { var parent = Path.GetDirectoryName(target); if (string.IsNullOrWhiteSpace(parent) || !Directory.Exists(parent)) error = "目标磁盘所在目录不存在，请先选择已有文件夹。"; }
        if (error is null && !_demo) { var need = RequiredBytes(out var known); if (known) { try { var drive = new DriveInfo(Path.GetPathRoot(target)!); if (drive.IsReady && drive.AvailableFreeSpace < need) error = "目标卷可用空间不足：至少需要预留 " + MainViewModel.FormatBytes(need) + "，当前可用 " + MainViewModel.FormatBytes(drive.AvailableFreeSpace) + "。"; } catch { } } }
        _message.Text = error ?? ""; _message.Visibility = error is null ? Visibility.Collapsed : Visibility.Visible; _confirm.IsEnabled = error is null; return error is null;
    }
}

public static class Dialogs
{
    public static void StyleWindow(Window w)
    {
        w.Background = (Brush)Application.Current.FindResource("SurfaceBrush"); w.Foreground = (Brush)Application.Current.FindResource("TextBrush"); w.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
    }
    public static bool Confirm(Window owner, string title, string heading, string message, bool destructive = false) => new ConfirmDialog(owner, title, heading, message, destructive).ShowDialog() == true;
}

