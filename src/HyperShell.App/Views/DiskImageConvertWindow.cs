using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using HyperShell.App.ViewModels;
using HyperShell.Contracts;
using Microsoft.Win32;

namespace HyperShell.App.Views;

public sealed class DiskImageConvertWindow : Window
{
    sealed class TargetFormatOption
    {
        public string Tag { get; }
        public string Label { get; }
        public string Extension { get; }
        public string Filter { get; }

        public TargetFormatOption(string tag, string label, string extension, string filter)
        {
            Tag = tag; Label = label; Extension = extension; Filter = filter;
        }
        public override string ToString() => Label;
    }

    static readonly TargetFormatOption[] Formats =
    {
        new("vhdx", "VHDX · Hyper-V（推荐）", ".vhdx", "VHDX 虚拟硬盘 (*.vhdx)|*.vhdx"),
        new("vmdk", "VMDK · VMware", ".vmdk", "VMware 虚拟磁盘 (*.vmdk)|*.vmdk"),
        new("vdi", "VDI · VirtualBox", ".vdi", "VirtualBox 虚拟硬盘 (*.vdi)|*.vdi"),
        new("qcow2", "QCOW2 · QEMU/Linux", ".qcow2", "QEMU QCOW2 映像 (*.qcow2)|*.qcow2"),
        new("vhd", "VHD · 旧式兼容", ".vhd", "旧式 VHD 虚拟硬盘 (*.vhd)|*.vhd"),
        new("raw", "raw · 原始映像", ".raw", "原始磁盘映像 (*.raw)|*.raw"),
    };

    static readonly string SourceFilter =
        "支持的磁盘映像 (*.vhd;*.vhdx;*.vdi;*.vmdk;*.qcow2;*.raw;*.img)|"
        + "*.vhd;*.vhdx;*.vdi;*.vmdk;*.qcow2;*.raw;*.img;"
        + "*.VHD;*.VHDX;*.VDI;*.VMDK;*.QCOW2;*.RAW;*.IMG";

    readonly MainViewModel _vm;
    readonly TextBox _source = new();
    readonly Button _browseSource = new();
    readonly Button _detect = new();
    readonly TextBlock _sourceStatus = new();
    readonly ComboBox _formatBox = new();
    readonly TextBox _target = new();
    readonly Button _browseTarget = new();
    readonly TextBlock _targetHint = new();
    readonly CheckBox _verify = new();
    readonly TextBlock _verifyHint = new();
    readonly CheckBox _confirmOffline = new();
    readonly TextBlock _engineTitle = new();
    readonly TextBlock _engineBadge = new();
    readonly TextBlock _engineMessage = new();
    readonly TextBlock _validation = new();
    readonly Button _cancelButton = new();
    readonly Button _startButton = new();

    ImageConverterStatus? _status;
    ImageFileInfo? _info;
    string _inspectedSourcePath = "";
    string _engineError = "";
    Task? _statusTask;
    bool _statusLoading;
    bool _engineAttempted;
    bool _engineAvailable;
    bool _detecting;
    bool _converting;
    bool _settingTarget;
    bool _targetUserEdited;
    string _lastSuggested = "";
    int _inspectVersion;

    public DiskImageConvertWindow(MainViewModel vm)
    {
        _vm = vm;
        Title = "独立磁盘映像转换";
        Width = 720;
        SizeToContent = SizeToContent.Height;
        MaxHeight = 900;
        ResizeMode = ResizeMode.NoResize;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Background = Res("WindowBrush");
        Foreground = Res("TextBrush");
        FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");

        var root = new StackPanel { Margin = new Thickness(24, 20, 24, 20) };
        root.Children.Add(new TextBlock { Text = "独立磁盘映像转换", FontSize = 20, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 4) });
        root.Children.Add(new TextBlock { Text = "将任意本机独立虚拟磁盘映像转为另一种格式。保留源文件；不修改、注册或挂载任何虚拟机。", FontSize = 12, Foreground = Res("MutedBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 18, Margin = new Thickness(0, 0, 0, 12) });

        // 引擎状态卡
        var engineGrid = new Grid();
        engineGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        engineGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        engineGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        engineGrid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _engineTitle.FontSize = 13;
        _engineTitle.FontWeight = FontWeights.SemiBold;
        _engineTitle.Foreground = Res("TextBrush");
        _engineTitle.TextTrimming = TextTrimming.CharacterEllipsis;
        _engineTitle.Text = "正在检测转换引擎…";
        Grid.SetRow(_engineTitle, 0); Grid.SetColumn(_engineTitle, 0);
        _engineBadge.FontSize = 12;
        _engineBadge.FontWeight = FontWeights.SemiBold;
        _engineBadge.Foreground = Res("MutedBrush");
        _engineBadge.Margin = new Thickness(12, 0, 0, 0);
        _engineBadge.VerticalAlignment = VerticalAlignment.Center;
        _engineBadge.Text = "读取中";
        Grid.SetRow(_engineBadge, 0); Grid.SetColumn(_engineBadge, 1);
        _engineMessage.FontSize = 12;
        _engineMessage.Foreground = Res("MutedBrush");
        _engineMessage.TextWrapping = TextWrapping.Wrap;
        _engineMessage.LineHeight = 17;
        _engineMessage.Margin = new Thickness(0, 4, 0, 0);
        _engineMessage.Text = "正在读取引擎名称、版本与能力信息。";
        Grid.SetRow(_engineMessage, 1); Grid.SetColumnSpan(_engineMessage, 2);
        engineGrid.Children.Add(_engineTitle); engineGrid.Children.Add(_engineBadge); engineGrid.Children.Add(_engineMessage);
        var engineCard = new Border { Background = Res("SurfaceBrush"), BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 0, 0, 12), Child = engineGrid };
        root.Children.Add(engineCard);

        // 来源
        root.Children.Add(SectionLabel("来源", new Thickness(2, 0, 0, 5)));
        _source.IsReadOnly = true;
        _source.Height = 32;
        _source.VerticalContentAlignment = VerticalAlignment.Center;
        _source.ToolTip = "只读：通过“浏览…”选择源磁盘映像文件";
        _browseSource.Content = "浏览…";
        _browseSource.MinWidth = 76;
        _browseSource.Height = 32;
        _browseSource.Margin = new Thickness(8, 0, 0, 0);
        _browseSource.ToolTip = "选择源磁盘映像文件并自动检测";
        _detect.Content = "检测源盘";
        _detect.MinWidth = 88;
        _detect.Height = 32;
        _detect.Margin = new Thickness(8, 0, 0, 0);
        _detect.ToolTip = "识别实际格式、虚拟容量与实际大小，并检查是否可转换";
        var sourceRow = new Grid();
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        sourceRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_source, 0); Grid.SetColumn(_browseSource, 1); Grid.SetColumn(_detect, 2);
        sourceRow.Children.Add(_source); sourceRow.Children.Add(_browseSource); sourceRow.Children.Add(_detect);
        root.Children.Add(sourceRow);
        _sourceStatus.FontSize = 12;
        _sourceStatus.TextWrapping = TextWrapping.Wrap;
        _sourceStatus.LineHeight = 17;
        _sourceStatus.Margin = new Thickness(2, 6, 0, 0);
        _sourceStatus.Foreground = Res("MutedBrush");
        _sourceStatus.Text = "尚未检测。选择文件后将自动检测，也可点击“检测源盘”。";
        root.Children.Add(_sourceStatus);

        // 目标卡
        var targetPanel = new StackPanel();
        targetPanel.Children.Add(SectionLabel("目标格式", new Thickness(0, 0, 0, 5)));
        _formatBox.Height = 32;
        _formatBox.Width = 310;
        _formatBox.HorizontalAlignment = HorizontalAlignment.Left;
        _formatBox.DisplayMemberPath = nameof(TargetFormatOption.Label);
        _formatBox.ItemsSource = Formats;
        _formatBox.SelectedIndex = 0;
        _formatBox.ToolTip = "选择目标磁盘映像格式";
        targetPanel.Children.Add(_formatBox);
        targetPanel.Children.Add(SectionLabel("目标文件", new Thickness(0, 10, 0, 5)));
        _target.Height = 32;
        _target.VerticalContentAlignment = VerticalAlignment.Center;
        _target.ToolTip = "可手动输入完整目标路径，或点击“另存为…”选择保存位置";
        _browseTarget.Content = "另存为…";
        _browseTarget.MinWidth = 88;
        _browseTarget.Height = 32;
        _browseTarget.Margin = new Thickness(8, 0, 0, 0);
        _browseTarget.ToolTip = "选择新目标文件的保存位置（不会覆盖已有文件）";
        var targetRow = new Grid();
        targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        targetRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(_target, 0); Grid.SetColumn(_browseTarget, 1);
        targetRow.Children.Add(_target); targetRow.Children.Add(_browseTarget);
        targetPanel.Children.Add(targetRow);
        var targetCard = new Border { Background = Res("SurfaceAltBrush"), BorderBrush = Res("BorderBrush"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 10, 0, 0), Child = targetPanel };
        root.Children.Add(targetCard);

        // 目标卡下方提示
        _targetHint.FontSize = 11.5;
        _targetHint.Foreground = Res("MutedBrush");
        _targetHint.TextWrapping = TextWrapping.Wrap;
        _targetHint.LineHeight = 17;
        _targetHint.Margin = new Thickness(2, 6, 0, 0);
        root.Children.Add(_targetHint);

        // 完整内容比较
        _verify.Content = "转换后执行完整内容比较（较慢，推荐）";
        _verify.IsChecked = true;
        _verify.FontSize = 12.5;
        _verify.Foreground = Res("TextBrush");
        _verify.Margin = new Thickness(0, 12, 0, 0);
        _verify.VerticalContentAlignment = VerticalAlignment.Center;
        root.Children.Add(_verify);
        _verifyHint.FontSize = 11.5;
        _verifyHint.Foreground = Res("MutedBrush");
        _verifyHint.TextWrapping = TextWrapping.Wrap;
        _verifyHint.LineHeight = 16;
        _verifyHint.Margin = new Thickness(22, 3, 0, 0);
        _verifyHint.Text = "正在读取引擎能力…";
        root.Children.Add(_verifyHint);

        // 离线确认
        _confirmOffline.IsChecked = false;
        _confirmOffline.Foreground = Res("TextBrush");
        _confirmOffline.Margin = new Thickness(0, 10, 0, 0);
        _confirmOffline.VerticalContentAlignment = VerticalAlignment.Top;
        _confirmOffline.Content = new TextBlock { Text = "我确认源虚拟机已完全关机，磁盘当前未挂载，且没有被 VirtualBox、VMware、Hyper-V 或其他程序写入。", TextWrapping = TextWrapping.Wrap, LineHeight = 17, FontSize = 12, Foreground = Res("TextBrush") };
        root.Children.Add(_confirmOffline);

        // 黄色警告卡
        var warningText = new TextBlock { Text = "转换只改写新的独立文件。不会修改任何 VM、创建新 VM、替换虚拟磁盘或删除源文件；输出不会自动挂到 Hyper-V。跨平台转换不保证来宾可直接启动，控制器、固件、驱动和启动配置可能需要另行调整。请先关机并备份。", FontSize = 12, Foreground = Res("TextBrush"), TextWrapping = TextWrapping.Wrap, LineHeight = 18 };
        var warningCard = new Border { Background = Res("WarningSoftBrush"), CornerRadius = new CornerRadius(7), Padding = new Thickness(12, 10, 12, 10), Margin = new Thickness(0, 10, 0, 0), Child = warningText };
        root.Children.Add(warningCard);

        // 状态/校验
        _validation.FontSize = 12;
        _validation.TextWrapping = TextWrapping.Wrap;
        _validation.LineHeight = 17;
        _validation.Margin = new Thickness(2, 8, 0, 0);
        _validation.Foreground = Res("MutedBrush");
        root.Children.Add(_validation);

        // 按钮
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        _cancelButton.Content = "取消";
        _cancelButton.MinWidth = 84;
        _cancelButton.IsCancel = true;
        buttons.Children.Add(_cancelButton);
        _startButton.Content = "开始转换";
        _startButton.MinWidth = 120;
        _startButton.Margin = new Thickness(8, 0, 0, 0);
        _startButton.Style = (Style)Application.Current.FindResource("AccentButton");
        _startButton.IsDefault = true;
        buttons.Children.Add(_startButton);
        root.Children.Add(buttons);

        Content = root;
        UpdateTargetHint();

        // 所有控件就绪后再挂事件
        Loaded += async (_, _) => { await EnsureEngineStatusAsync(); };
        Closing += (_, e) =>
        {
            if (!_converting) return;
            e.Cancel = true;
            MessageBox.Show(this, "转换正在进行，请等待结束，不要强制终止引擎。", "转换正在进行", MessageBoxButton.OK, MessageBoxImage.Warning);
        };
        _browseSource.Click += BrowseSource_Click;
        _detect.Click += Detect_Click;
        _source.TextChanged += (_, _) => OnSourceTextChanged();
        _formatBox.SelectionChanged += (_, _) => OnFormatChanged();
        _target.TextChanged += (_, _) => OnTargetTextChanged();
        _browseTarget.Click += (_, _) => BrowseTarget();
        _confirmOffline.Checked += (_, _) => UpdateValidation();
        _confirmOffline.Unchecked += (_, _) => UpdateValidation();
        _startButton.Click += StartButton_Click;
        _cancelButton.Click += (_, _) => Close();

        RefreshActions();
        UpdateValidation();
    }

    public async Task PrepareDiagnosticAsync(string sourcePath, string targetPath, string? targetFormat = null)
    {
        if (!Dispatcher.CheckAccess())
        {
            Func<Task> action = () => PrepareDiagnosticAsync(sourcePath, targetPath, targetFormat);
            await Dispatcher.InvokeAsync(action).Task.Unwrap();
            return;
        }

        await EnsureEngineStatusAsync();
        _source.Text = sourcePath ?? "";
        await DetectAsync();

        TargetFormatOption? requestedFormat = null;
        if (!string.IsNullOrWhiteSpace(targetFormat))
        {
            var wanted = targetFormat.Trim();
            requestedFormat = Formats.FirstOrDefault(f => string.Equals(f.Tag, wanted, StringComparison.OrdinalIgnoreCase));
            if (requestedFormat is not null)
            {
                if (!ReferenceEquals(_formatBox.SelectedItem, requestedFormat))
                    _formatBox.SelectedItem = requestedFormat;
                else
                    UpdateTargetSuggestion();
            }
        }
        if (!string.IsNullOrWhiteSpace(targetPath))
            SetTargetText(targetPath, asSuggestion: false);
        else if (requestedFormat is not null)
            UpdateTargetSuggestion();
        _confirmOffline.IsChecked = true; // 仅诊断演示自动勾选；用户实际打开时默认为未确认。
        UpdateValidation();
    }

    public void SaveDiagnosticScreenshot(string path)
    {
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.Invoke(() => SaveDiagnosticScreenshot(path));
            return;
        }
        ((FrameworkElement)Content).UpdateLayout(); int w = Math.Max(1, (int)Math.Ceiling(ActualWidth)), h = Math.Max(1, (int)Math.Ceiling(ActualHeight)); var visual = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); visual.Render(this); var backdrop = new DrawingVisual(); using (var dc = backdrop.RenderOpen()) { dc.DrawRectangle(Brushes.White, null, new Rect(0, 0, w, h)); dc.DrawImage(visual, new Rect(0, 0, w, h)); } var rtb = new RenderTargetBitmap(w, h, 96, 96, PixelFormats.Pbgra32); rtb.Render(backdrop); var enc = new PngBitmapEncoder(); enc.Frames.Add(BitmapFrame.Create(rtb)); var dir = Path.GetDirectoryName(path); if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir); using var fs = File.Create(path); enc.Save(fs);
    }

    static Brush Res(string key) => (Brush)Application.Current.FindResource(key);

    static TextBlock SectionLabel(string text, Thickness margin) => new()
    {
        Text = text, FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Res("TextBrush"), Margin = margin
    };

    TargetFormatOption? SelectedFormatOption => _formatBox.SelectedItem as TargetFormatOption ?? (_formatBox.SelectedIndex >= 0 && _formatBox.SelectedIndex < Formats.Length ? Formats[_formatBox.SelectedIndex] : null);

    Task EnsureEngineStatusAsync()
    {
        _statusTask ??= LoadEngineStatusAsync();
        return _statusTask;
    }

    async Task LoadEngineStatusAsync()
    {
        _statusLoading = true;
        _engineAttempted = false;
        _engineAvailable = false;
        UpdateEngineCard();
        _verify.IsChecked = true;
        _verify.IsEnabled = false;
        _verifyHint.Text = "正在读取引擎能力…";
        _verifyHint.Foreground = Res("MutedBrush");
        RefreshActions();
        UpdateValidation();

        ImageConverterStatus? status = null;
        string error = "";
        try
        {
            status = await _vm.GetImageConverterStatusAsync();
        }
        catch (Exception ex)
        {
            error = ex.GetType().Name + "：" + ex.Message;
        }
        if (string.IsNullOrWhiteSpace(error) && status is null) error = "转换引擎没有返回状态信息。";

        _statusLoading = false;
        _status = status;
        _engineError = error;
        _engineAttempted = true;
        _engineAvailable = status?.Available == true;
        UpdateEngineCard();
        UpdateVerifyOption();
        RefreshActions();
        UpdateValidation();
    }

    void UpdateEngineCard()
    {
        if (_statusLoading)
        {
            _engineTitle.Text = "正在检测转换引擎…";
            _engineTitle.ToolTip = null;
            _engineBadge.Text = "读取中";
            _engineBadge.Foreground = Res("MutedBrush");
            _engineMessage.Text = "正在读取引擎名称、版本与能力信息。";
            _engineMessage.Foreground = Res("MutedBrush");
            _engineMessage.FontWeight = FontWeights.Normal;
            return;
        }
        if (_status is null)
        {
            _engineTitle.Text = "转换引擎不可用";
            _engineTitle.ToolTip = null;
            _engineBadge.Text = "不可用";
            _engineBadge.Foreground = Res("DangerBrush");
            _engineMessage.Text = "无法使用映像转换：" + EngineUnavailableReason();
            _engineMessage.Foreground = Res("DangerBrush");
            _engineMessage.FontWeight = FontWeights.SemiBold;
            return;
        }
        var name = string.IsNullOrWhiteSpace(_status.EngineName) ? "转换引擎" : _status.EngineName.Trim();
        var version = string.IsNullOrWhiteSpace(_status.EngineVersion) ? "版本未知" : _status.EngineVersion.Trim();
        _engineTitle.Text = name + " · " + version;
        _engineTitle.ToolTip = name + " " + version;
        if (_status.Available)
        {
            _engineBadge.Text = "可用";
            _engineBadge.Foreground = Res("SuccessBrush");
            _engineMessage.Text = string.IsNullOrWhiteSpace(_status.Message) ? "引擎可用，可检测源盘并转换。" : _status.Message.Trim();
            _engineMessage.Foreground = Res("MutedBrush");
            _engineMessage.FontWeight = FontWeights.Normal;
        }
        else
        {
            _engineBadge.Text = "不可用";
            _engineBadge.Foreground = Res("DangerBrush");
            _engineMessage.Text = string.IsNullOrWhiteSpace(_status.Message) ? "转换引擎不可用，无法检测或转换磁盘映像。" : _status.Message.Trim();
            _engineMessage.Foreground = Res("DangerBrush");
            _engineMessage.FontWeight = FontWeights.SemiBold;
        }
    }

    string EngineUnavailableReason()
    {
        if (_status is not null)
            return string.IsNullOrWhiteSpace(_status.Message) ? "转换引擎不可用。" : _status.Message.Trim();
        if (!string.IsNullOrWhiteSpace(_engineError)) return _engineError.Trim();
        return "未能读取转换引擎状态。";
    }

    void UpdateVerifyOption()
    {
        if (!_engineAvailable)
        {
            _verify.IsChecked = false;
            _verify.IsEnabled = false;
            _verifyHint.Text = "引擎不可用，无法执行转换，也无法进行内容比较。";
            _verifyHint.Foreground = Res("MutedBrush");
            return;
        }
        if (_status?.DeepVerificationAvailable == true)
        {
            _verify.IsChecked = true;
            _verify.IsEnabled = !_converting;
            _verifyHint.Text = "当前引擎支持完整内容比较：转换后核对源与目标的实际数据，耗时更长，但更能确认内容一致。";
            _verifyHint.Foreground = Res("MutedBrush");
        }
        else
        {
            _verify.IsChecked = false;
            _verify.IsEnabled = false;
            _verifyHint.Text = "当前引擎不支持完整内容比较：将跳过内容比较，只确认引擎退出码、暂存为普通文件并记录实际大小。";
            _verifyHint.Foreground = Res("MutedBrush");
        }
    }

    void RefreshActions()
    {
        var ready = _engineAttempted && _engineAvailable && !_converting;
        _source.IsEnabled = !_converting;
        _browseSource.IsEnabled = ready;
        _detect.IsEnabled = ready && !_detecting;
        _formatBox.IsEnabled = ready;
        _target.IsEnabled = ready;
        _browseTarget.IsEnabled = ready;
        _verify.IsEnabled = ready && _status?.DeepVerificationAvailable == true;
        _confirmOffline.IsEnabled = ready;
        _cancelButton.IsEnabled = !_converting;
        if (_converting)
        {
            _startButton.Content = "正在转换…";
            _startButton.IsEnabled = false;
        }
        else
        {
            _startButton.Content = "开始转换";
        }
    }

    void UpdateTargetHint()
    {
        var text = "分配提示：默认分配方式由所选格式和引擎决定；raw 输出文件长度通常为完整虚拟容量，其他格式的实际大小取决于已写数据、格式的默认分配与元数据，可能大于或小于虚拟容量。请为目标卷预留空间，本界面不预估精确输出大小。";
        if (_info is not null)
            text += " 当前源映像虚拟容量为 " + MainViewModel.FormatBytes(_info.VirtualSizeBytes) + "。";
        else
            text += " 检测源盘后会同时显示实际格式、虚拟容量与宿主文件大小。";
        _targetHint.Text = text;
    }

    void OnSourceTextChanged()
    {
        _inspectVersion++;
        _info = null;
        _inspectedSourcePath = "";
        _detecting = false;
        if (_converting) return;
        _sourceStatus.Foreground = Res("MutedBrush");
        _sourceStatus.Text = string.IsNullOrWhiteSpace(_source.Text)
            ? "请选择源磁盘映像文件。"
            : "已选择源文件，等待检测；如未自动开始，请点击“检测源盘”。";
        UpdateTargetSuggestion();
        UpdateTargetHint();
        RefreshActions();
        UpdateValidation();
    }

    async void BrowseSource_Click(object sender, RoutedEventArgs e)
    {
        if (_converting || !_engineAvailable) return;
        var dialog = new OpenFileDialog
        {
            Title = "选择要转换的源磁盘映像",
            Filter = SourceFilter,
            CheckFileExists = true,
            CheckPathExists = true,
            Multiselect = false
        };
        var current = _source.Text.Trim();
        if (current.Length > 0)
        {
            try
            {
                if (Path.IsPathFullyQualified(current))
                {
                    var full = Path.GetFullPath(current);
                    var dir = Path.GetDirectoryName(full);
                    if (!string.IsNullOrWhiteSpace(dir) && Directory.Exists(dir)) dialog.InitialDirectory = dir;
                    var fileName = Path.GetFileName(full);
                    if (!string.IsNullOrWhiteSpace(fileName)) dialog.FileName = fileName;
                }
            }
            catch { }
        }
        if (dialog.ShowDialog(this) != true) return;
        _source.Text = dialog.FileName;
        await DetectAsync();
    }

    async void Detect_Click(object sender, RoutedEventArgs e)
    {
        if (_converting || !_engineAvailable) return;
        await DetectAsync();
    }

    async Task DetectAsync()
    {
        var path = _source.Text.Trim();
        var version = ++_inspectVersion;
        _info = null;
        _inspectedSourcePath = "";
        if (string.IsNullOrWhiteSpace(path))
        {
            _detecting = false;
            _sourceStatus.Text = "请先选择源磁盘映像文件。";
            _sourceStatus.Foreground = Res("DangerBrush");
            RefreshActions();
            UpdateTargetHint();
            UpdateValidation();
            return;
        }
        if (!_engineAvailable)
        {
            _detecting = false;
            _sourceStatus.Text = "检测失败：" + EngineUnavailableReason();
            _sourceStatus.Foreground = Res("DangerBrush");
            RefreshActions();
            UpdateTargetHint();
            UpdateValidation();
            return;
        }

        _detecting = true;
        _sourceStatus.Text = "正在检测源映像…";
        _sourceStatus.Foreground = Res("MutedBrush");
        RefreshActions();
        UpdateValidation();
        try
        {
            var (info, error) = await _vm.InspectImageAsync(path);
            if (version != _inspectVersion) return;
            if (!string.IsNullOrWhiteSpace(error))
            {
                _info = null;
                _inspectedSourcePath = "";
                _sourceStatus.Text = "检测失败：" + error.Trim();
                _sourceStatus.Foreground = Res("DangerBrush");
            }
            else if (info is null)
            {
                _info = null;
                _inspectedSourcePath = "";
                _sourceStatus.Text = "检测失败：转换引擎没有返回源映像信息。";
                _sourceStatus.Foreground = Res("DangerBrush");
            }
            else
            {
                _info = info;
                _inspectedSourcePath = path;
                ShowInspectionResult(info);
            }
        }
        catch (Exception ex)
        {
            if (version != _inspectVersion) return;
            _info = null;
            _inspectedSourcePath = "";
            _sourceStatus.Text = "检测失败：" + ex.Message;
            _sourceStatus.Foreground = Res("DangerBrush");
        }
        finally
        {
            if (version == _inspectVersion)
            {
                _detecting = false;
                UpdateTargetHint();
                RefreshActions();
                UpdateValidation();
            }
        }
    }

    void ShowInspectionResult(ImageFileInfo info)
    {
        var format = string.IsNullOrWhiteSpace(info.Format) ? "未知" : info.Format.Trim().ToUpperInvariant();
        var summary = "检测结果：实际格式 " + format
            + " · 虚拟容量 " + MainViewModel.FormatBytes(info.VirtualSizeBytes)
            + " · 宿主文件实际大小 " + MainViewModel.FormatBytes(info.ActualSizeBytes);
        var reasons = new List<string>();
        if (!info.Eligible)
            reasons.Add(string.IsNullOrWhiteSpace(info.Reason) ? "源映像不满足转换条件。" : info.Reason.Trim());
        if (!info.Exists)
            reasons.Add("源文件不存在或无法访问。");
        if (info.HasBackingFile)
            reasons.Add("源映像包含父盘/后备文件依赖（差异盘或链接盘），不是独立映像。");
        if (info.Encrypted)
            reasons.Add("源映像已加密，无法转换。");
        if (reasons.Count > 0)
        {
            _sourceStatus.Text = summary + "\n不能开始转换：" + string.Join(" ", reasons.Distinct(StringComparer.Ordinal));
            _sourceStatus.Foreground = Res("DangerBrush");
        }
        else
        {
            _sourceStatus.Text = summary;
            _sourceStatus.Foreground = Res("TextBrush");
        }
    }

    static bool IsInfoConvertible(ImageFileInfo? info) => info is not null && info.Exists && info.Eligible && !info.HasBackingFile && !info.Encrypted;

    void OnFormatChanged()
    {
        if (_converting) return;
        UpdateTargetSuggestion();
        UpdateValidation();
    }

    void OnTargetTextChanged()
    {
        if (_settingTarget) return;
        _targetUserEdited = !string.Equals(_target.Text.Trim(), _lastSuggested, StringComparison.Ordinal);
        UpdateValidation();
    }

    void SetTargetText(string text, bool asSuggestion)
    {
        _settingTarget = true;
        try
        {
            _target.Text = text ?? "";
            if (asSuggestion)
            {
                _lastSuggested = _target.Text;
                _targetUserEdited = false;
            }
            else
            {
                _targetUserEdited = !string.Equals(_target.Text.Trim(), _lastSuggested, StringComparison.Ordinal);
            }
        }
        finally
        {
            _settingTarget = false;
        }
        UpdateValidation();
    }

    void UpdateTargetSuggestion()
    {
        var source = _source.Text.Trim();
        if (source.Length == 0) return;
        var fmt = SelectedFormatOption;
        if (fmt is null) return;
        var suggestion = SuggestTargetPath(source, fmt);
        if (string.IsNullOrWhiteSpace(suggestion)) return;
        if (!_targetUserEdited || string.Equals(_target.Text.Trim(), _lastSuggested, StringComparison.Ordinal))
            SetTargetText(suggestion, asSuggestion: true);
    }

    string SuggestTargetPath(string source, TargetFormatOption fmt)
    {
        string dir = "";
        string name = "";
        try
        {
            if (Path.IsPathFullyQualified(source))
            {
                var full = Path.GetFullPath(source);
                dir = Path.GetDirectoryName(full) ?? "";
                name = Path.GetFileNameWithoutExtension(full);
            }
            else
            {
                dir = Path.GetDirectoryName(source) ?? "";
                name = Path.GetFileNameWithoutExtension(source);
            }
        }
        catch
        {
            try { name = Path.GetFileNameWithoutExtension(source); } catch { name = ""; }
        }
        if (string.IsNullOrWhiteSpace(name)) name = "image";
        var fileName = name + "-converted" + fmt.Extension;
        if (string.IsNullOrWhiteSpace(dir))
        {
            try
            {
                var currentTarget = _target.Text.Trim();
                if (currentTarget.Length > 0 && TryGetLocalFullPath(currentTarget, out var currentFull))
                {
                    var currentDir = Path.GetDirectoryName(currentFull);
                    if (!string.IsNullOrWhiteSpace(currentDir)) dir = currentDir;
                }
            }
            catch { }
        }
        if (string.IsNullOrWhiteSpace(dir)) return fileName;
        try { return Path.Combine(dir, fileName); }
        catch { return dir.TrimEnd('\\', '/') + "\\" + fileName; }
    }

    void BrowseTarget()
    {
        if (_converting || !_engineAvailable) return;
        var fmt = SelectedFormatOption;
        if (fmt is null) return;
        var dialog = new SaveFileDialog
        {
            Title = "选择转换后的目标映像文件",
            Filter = fmt.Filter,
            DefaultExt = fmt.Extension,
            AddExtension = true,
            OverwritePrompt = false,
            CheckFileExists = false,
            CheckPathExists = true
        };
        try
        {
            string? dir = null;
            var currentTarget = _target.Text.Trim();
            if (currentTarget.Length > 0 && TryGetLocalFullPath(currentTarget, out var currentFull))
            {
                var targetDir = Path.GetDirectoryName(currentFull);
                if (!string.IsNullOrWhiteSpace(targetDir) && Directory.Exists(targetDir)) dir = targetDir;
            }
            if (dir is null)
            {
                var currentSource = _source.Text.Trim();
                if (currentSource.Length > 0 && Path.IsPathFullyQualified(currentSource))
                {
                    var sourceDir = Path.GetDirectoryName(Path.GetFullPath(currentSource));
                    if (!string.IsNullOrWhiteSpace(sourceDir) && Directory.Exists(sourceDir)) dir = sourceDir;
                }
            }
            if (dir is not null) dialog.InitialDirectory = dir;
            var initialName = SafeFileName(_target.Text.Trim()) ?? SafeFileName(_lastSuggested);
            if (initialName is null && !string.IsNullOrWhiteSpace(_source.Text))
                initialName = SafeFileName(SuggestTargetPath(_source.Text.Trim(), fmt));
            if (!string.IsNullOrWhiteSpace(initialName)) dialog.FileName = initialName;
        }
        catch { }
        if (dialog.ShowDialog(this) != true) return;
        SetTargetText(dialog.FileName, asSuggestion: false);
    }

    static string? SafeFileName(string? pathOrName)
    {
        if (string.IsNullOrWhiteSpace(pathOrName)) return null;
        try
        {
            var name = Path.GetFileName(pathOrName.Trim());
            if (string.IsNullOrWhiteSpace(name)) return null;
            if (name.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return null;
            return name;
        }
        catch
        {
            return null;
        }
    }

    static bool IsSamePath(string targetFull, string sourceRaw)
    {
        if (string.IsNullOrWhiteSpace(targetFull) || string.IsNullOrWhiteSpace(sourceRaw)) return false;
        var source = sourceRaw.Trim();
        var sourceFull = source;
        try { sourceFull = Path.GetFullPath(source); } catch { }
        var target = targetFull.TrimEnd('\\', '/');
        sourceFull = sourceFull.TrimEnd('\\', '/');
        return string.Equals(target, sourceFull, StringComparison.OrdinalIgnoreCase);
    }

    static bool TryGetLocalFullPath(string? raw, out string fullPath)
    {
        fullPath = "";
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var text = raw.Trim();
        try
        {
            if (text.IndexOf('\0') >= 0) return false;
            if (text.StartsWith(@"\\", StringComparison.Ordinal) || text.StartsWith("//", StringComparison.Ordinal)) return false;
            if (!Path.IsPathFullyQualified(text)) return false;
            if (text.IndexOfAny(Path.GetInvalidPathChars()) >= 0) return false;
            foreach (var segment in text.Split(new[] { '\\', '/' }, StringSplitOptions.None))
                if (segment == "..") return false;
            var full = Path.GetFullPath(text);
            var root = Path.GetPathRoot(full);
            if (string.IsNullOrEmpty(root) || root.Length != 3 || !char.IsLetter(root[0]) || root[1] != ':' || root[2] != '\\') return false;
            var remainder = full.Substring(root.Length);
            if (remainder.Length == 0) return false;
            foreach (var segment in remainder.Split(new[] { '\\' }, StringSplitOptions.RemoveEmptyEntries))
                if (segment.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return false;
            var fileName = Path.GetFileName(full);
            if (string.IsNullOrWhiteSpace(fileName)) return false;
            fullPath = full;
            return true;
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException or System.Security.SecurityException)
        {
            return false;
        }
    }

    string? GetBlockingMessage(out bool informational)
    {
        informational = false;
        if (!_engineAttempted)
        {
            informational = true;
            return _statusLoading ? "正在检测转换引擎，请稍候…" : "正在准备转换引擎…";
        }
        if (_status is null || !_engineAvailable)
            return "无法开始转换：" + EngineUnavailableReason();
        if (_detecting)
        {
            informational = true;
            return "正在检测源映像，请稍候…";
        }
        var source = _source.Text.Trim();
        if (source.Length == 0) return "请选择源磁盘映像文件。";
        if (_info is null) return "请先点击“检测源盘”，确认源映像的格式和可转换性。";
        if (!string.Equals(source, _inspectedSourcePath, StringComparison.OrdinalIgnoreCase)) return "源文件路径已变更，请重新点击“检测源盘”。";
        if (!_info.Exists) return "源文件不存在或无法访问，不能转换。";
        if (_info.HasBackingFile) return "源映像包含父盘/后备文件依赖（差异盘或链接盘），不是独立映像，不能转换。";
        if (_info.Encrypted) return "源映像已加密，不能转换。";
        if (!_info.Eligible)
            return string.IsNullOrWhiteSpace(_info.Reason) ? "源映像不满足转换条件，不能转换。" : "源映像不满足转换条件：" + _info.Reason.Trim();
        if (!IsInfoConvertible(_info)) return "源映像不满足转换条件，不能转换。";
        var fmt = SelectedFormatOption;
        if (fmt is null) return "请选择目标格式。";
        var targetText = _target.Text.Trim();
        if (targetText.Length == 0) return "请输入或选择目标文件路径。";
        if (!TryGetLocalFullPath(targetText, out var targetFull))
            return "目标必须是带盘符的本机绝对路径（例如 D:\\Images\\disk.vhdx），不能是相对路径、UNC、包含“..”或通配符。";
        if (!string.Equals(Path.GetExtension(targetFull), fmt.Extension, StringComparison.OrdinalIgnoreCase))
            return "目标扩展名必须与所选格式一致（" + fmt.Extension + "）。";
        if (IsSamePath(targetFull, source)) return "目标路径不能与源文件相同。";
        if (File.Exists(targetFull) || Directory.Exists(targetFull))
            return "目标文件已存在；转换不会覆盖任何已有文件，请换一个新文件名。";
        if (_confirmOffline.IsChecked != true)
            return "请先勾选确认：源虚拟机已完全关机，磁盘当前未挂载，且没有被其他程序写入。";
        return null;
    }

    void UpdateValidation()
    {
        if (_converting)
        {
            _validation.Text = "正在转换，请等待结束，不要强制终止引擎。";
            _validation.Foreground = Res("MutedBrush");
            _startButton.IsEnabled = false;
            return;
        }
        var message = GetBlockingMessage(out var informational);
        if (message is null)
        {
            _validation.Text = "检查通过：点击“开始转换”只会写入新的目标文件，不会修改或删除源文件。";
            _validation.Foreground = Res("MutedBrush");
            _startButton.IsEnabled = true;
        }
        else
        {
            _validation.Text = message;
            _validation.Foreground = informational ? Res("MutedBrush") : Res("DangerBrush");
            _startButton.IsEnabled = false;
        }
    }

    async void StartButton_Click(object sender, RoutedEventArgs e)
    {
        await StartConversionAsync();
    }

    async Task StartConversionAsync()
    {
        if (_converting) return;
        if (GetBlockingMessage(out _) is not null)
        {
            UpdateValidation();
            return;
        }
        var fmt = SelectedFormatOption;
        if (fmt is null || !TryGetLocalFullPath(_target.Text, out var targetFull))
        {
            UpdateValidation();
            return;
        }
        var source = _source.Text.Trim();
        var sourceArg = source;
        try
        {
            if (Path.IsPathFullyQualified(source)) sourceArg = Path.GetFullPath(source);
        }
        catch { }
        var verify = _verify.IsChecked == true && _status?.DeepVerificationAvailable == true;

        _converting = true;
        RefreshActions();
        UpdateValidation();

        ImageConversionResult? result = null;
        string? error = null;
        try
        {
            var (r, e) = await _vm.ConvertImageAsync(sourceArg, targetFull, fmt.Tag, verify);
            result = r;
            error = e;
        }
        catch (Exception ex)
        {
            result = null;
            error = ex.GetType().Name + "：" + ex.Message;
        }
        finally
        {
            _converting = false;
            RefreshActions();
            UpdateValidation();
        }

        if (result is null || !string.IsNullOrWhiteSpace(error))
        {
            var detail = string.IsNullOrWhiteSpace(error) ? "转换引擎没有返回结果。" : error!.Trim();
            Warn("映像转换未完成", "映像转换未完成。\n\n" + detail + "\n\n源文件不会由本应用删除。若消息提到暂存文件，该文件会保留供检查；不要立即重复转换。");
            return;
        }

        Info("映像转换完成", BuildSuccessMessage(result, sourceArg, targetFull, fmt, verify));
    }

    string BuildSuccessMessage(ImageConversionResult result, string sourceFallback, string targetFallback, TargetFormatOption fmt, bool verifyRequested)
    {
        var lines = new List<string>
        {
            string.IsNullOrWhiteSpace(result.Message) ? "转换已完成。" : result.Message.Trim(),
            "源文件完整路径：" + FullDisplayPath(result.SourcePath, sourceFallback),
            "目标文件完整路径：" + FullDisplayPath(result.DestinationPath, targetFallback)
        };
        var sourceFormat = string.IsNullOrWhiteSpace(result.SourceFormat) ? (_info?.Format ?? "") : result.SourceFormat;
        var targetFormat = string.IsNullOrWhiteSpace(result.TargetFormat) ? fmt.Tag : result.TargetFormat;
        lines.Add("源格式：" + (string.IsNullOrWhiteSpace(sourceFormat) ? "未知" : sourceFormat.Trim().ToUpperInvariant()));
        lines.Add("目标格式：" + (string.IsNullOrWhiteSpace(targetFormat) ? fmt.Tag.ToUpperInvariant() : targetFormat.Trim().ToUpperInvariant()));
        lines.Add("虚拟容量：" + MainViewModel.FormatBytes(result.VirtualSizeBytes));
        lines.Add("源文件实际大小：" + MainViewModel.FormatBytes(result.SourceActualBytes));
        lines.Add("目标文件实际大小：" + MainViewModel.FormatBytes(result.DestinationActualBytes));
        lines.Add("内容校验：" + (result.DeepVerified ? "已完成完整内容比较" : "未执行完整内容比较"));
        if (verifyRequested && !result.DeepVerified)
            lines.Add("注意：已请求完整内容比较，但引擎返回未执行完整比较；请自行核对输出文件。");
        lines.Add(result.SourceRetained
            ? "源文件保留：是。源文件未被本应用删除。"
            : "源文件保留：引擎未确认保留源文件；请立即检查源文件是否仍在原位置。");
        lines.Add("新文件不会自动挂到 Hyper-V，也不会替换任何虚拟机的虚拟磁盘。");
        return string.Join("\n", lines);
    }

    static string FullDisplayPath(string? candidate, string fallback)
    {
        if (!string.IsNullOrWhiteSpace(candidate))
        {
            var c = candidate.Trim();
            try
            {
                if (Path.IsPathFullyQualified(c)) return Path.GetFullPath(c);
            }
            catch { }
        }
        return fallback;
    }

    void Info(string title, string message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    void Warn(string title, string message) => MessageBox.Show(this, message, title, MessageBoxButton.OK, MessageBoxImage.Warning);
}
