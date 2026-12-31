using System.Drawing;
using System.Windows;
using Forms = System.Windows.Forms;

namespace HyperShell.App.Services;

public sealed class TrayIconHost : IDisposable
{
    readonly Forms.NotifyIcon _notifyIcon;
    readonly Forms.ContextMenuStrip _menu;
    readonly Icon _icon;
    bool _hintShown, _disposed;

    public event Action? RestoreRequested;
    public event Action? ExitRequested;

    public TrayIconHost()
    {
        var resource = Application.GetResourceStream(new Uri("pack://application:,,,/Assets/HyperShellGui.ico")) ?? throw new InvalidOperationException("缺少系统托盘图标资源。");
        using (var stream = resource.Stream) _icon = new Icon(stream, Forms.SystemInformation.SmallIconSize);
        _menu = new Forms.ContextMenuStrip { ShowImageMargin = false };
        var showItem = new Forms.ToolStripMenuItem("显示主窗口");
        showItem.Click += (_, _) => Dispatch(RestoreRequested);
        var exitItem = new Forms.ToolStripMenuItem("退出 HyperShellGui");
        exitItem.Click += (_, _) => Dispatch(ExitRequested);
        _menu.Items.Add(showItem);
        _menu.Items.Add(new Forms.ToolStripSeparator());
        _menu.Items.Add(exitItem);
        _notifyIcon = new Forms.NotifyIcon { Icon = _icon, Text = "HyperShellGui — Hyper-V 管理器", ContextMenuStrip = _menu, Visible = true };
        _notifyIcon.MouseClick += (_, e) => { if (e.Button == Forms.MouseButtons.Left) Dispatch(RestoreRequested); };
    }

    static void Dispatch(Action? action) => System.Windows.Application.Current?.Dispatcher.BeginInvoke(action);

    internal void InvokeShowItemForDiagnostics() => _menu.Items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "显示主窗口").PerformClick();
    internal void InvokeExitItemForDiagnostics() => _menu.Items.OfType<Forms.ToolStripMenuItem>().Single(i => i.Text == "退出 HyperShellGui").PerformClick();

    public void NotifyHiddenOnce()
    {
        if (_hintShown || _disposed) return;
        _hintShown = true;
        _notifyIcon.ShowBalloonTip(3500, "HyperShellGui 仍在运行", "主窗口已最小化到系统托盘。单击托盘图标恢复；右键选择“退出 HyperShellGui”可真正退出。", Forms.ToolTipIcon.Info);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _notifyIcon.Visible = false;
        _notifyIcon.Dispose();
        _menu.Dispose();
        _icon.Dispose();
    }
}

