using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Microsoft.Win32;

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

public static class Dialogs
{
    public static void StyleWindow(Window w)
    {
        w.Background = (Brush)Application.Current.FindResource("SurfaceBrush"); w.Foreground = (Brush)Application.Current.FindResource("TextBrush"); w.FontFamily = new FontFamily("Segoe UI, Microsoft YaHei UI");
    }
    public static bool Confirm(Window owner, string title, string heading, string message, bool destructive = false) => new ConfirmDialog(owner, title, heading, message, destructive).ShowDialog() == true;
}

