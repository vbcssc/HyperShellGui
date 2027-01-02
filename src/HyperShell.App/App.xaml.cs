using System.Windows;
using HyperShell.App.Services;
using HyperShell.App.Views;

namespace HyperShell.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        var demo = e.Args.Any(a => string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase));
        IBackendClient backend = demo ? new DemoBackend() : new ElevatedWorkerClient();
        var shotIndex = Array.FindIndex(e.Args, a => string.Equals(a, "--screenshot", StringComparison.OrdinalIgnoreCase));
        var shotPath = shotIndex >= 0 && shotIndex + 1 < e.Args.Length ? e.Args[shotIndex + 1] : null;
        string? DiagValue(string name) { var i = Array.FindIndex(e.Args, a => string.Equals(a, name, StringComparison.OrdinalIgnoreCase)); return i >= 0 && i + 1 < e.Args.Length ? e.Args[i + 1] : null; }
        var settingsShotPath = DiagValue("--settings-shot"); var settingsSection = DiagValue("--settings-section") ?? "general"; var menuShotPath = DiagValue("--menu-shot"); var moveShotPath = DiagValue("--move-shot"); var convertShotPath = DiagValue("--convert-shot"); var imageConvertShotPath = DiagValue("--image-convert-shot");
        var trayTestPath = DiagValue("--tray-self-test");
        var hasDiagOptions = shotPath is not null || settingsShotPath is not null || menuShotPath is not null || moveShotPath is not null || convertShotPath is not null || imageConvertShotPath is not null || trayTestPath is not null || e.Args.Any(a => a.Equals("--select", StringComparison.OrdinalIgnoreCase) || a.Equals("--view", StringComparison.OrdinalIgnoreCase));
        var window = new MainWindow(backend, closeToTray: trayTestPath is not null || !hasDiagOptions); MainWindow = window; window.Show();
        if (trayTestPath is not null) { window.ContentRendered += async (_, _) => { await Task.Delay(2200); await window.RunTrayDiagnosticAsync(trayTestPath); }; return; }
        if (hasDiagOptions) window.ContentRendered += async (_, _) =>
        {
            await Task.Delay(2600); await window.ApplyDiagnosticOptionsAsync(e.Args);
            if (settingsShotPath is not null) { await Task.Delay(500); await window.CaptureSettingsDiagnosticAsync(settingsSection, settingsShotPath); }
            if (menuShotPath is not null) { await Task.Delay(400); await window.CaptureMenuDiagnosticAsync(menuShotPath); }
            if (moveShotPath is not null) { await Task.Delay(400); await window.CaptureMoveDiagnosticAsync(moveShotPath); }
            if (convertShotPath is not null) { await window.CaptureConvertDiagnosticAsync(convertShotPath); }
            if (imageConvertShotPath is not null) { await window.CaptureImageConvertDiagnosticAsync(imageConvertShotPath); }
            if (shotPath is null) { if (settingsShotPath is not null || menuShotPath is not null || moveShotPath is not null || convertShotPath is not null || imageConvertShotPath is not null) Shutdown(); return; }
            await Task.Delay(7600); window.SaveDiagnosticScreenshot(shotPath); Shutdown();
        };
    }
}

