using HyperShell.Contracts;

namespace HyperShell.App.ViewModels;

public sealed class VmItemViewModel : BindableBase
{
    VmSummary _s;
    public VmItemViewModel(VmSummary s) { _s = s; }
    public Guid Id => _s.Id;
    public VmSummary Summary => _s;
    public string Name => _s.Name;
    public VmPowerState State => _s.State;
    public string StateText => State.ToString() switch
    {
        "Running" => "运行中", "Paused" or "PausedCritical" => "已暂停", "Saved" or "SavedCritical" => "已保存", "Off" => "已关机",
        "Starting" => "启动中…", "Stopping" => "停止中…", "Saving" => "保存中…", "Other" => "其他状态", _ => "未知",
    };
    public string StateGlyph => State switch { VmPowerState.Running => "●", VmPowerState.Paused or VmPowerState.PausedCritical => "Ⅱ", VmPowerState.Saved or VmPowerState.SavedCritical => "▣", VmPowerState.Off => "○", _ => "◌" };
    public string Subtitle => $"第 {_s.Generation} 代 · {_s.ProcessorCount} vCPU · {FormatBytes(_s.MemoryAssignedBytes > 0 ? _s.MemoryAssignedBytes : 0, _s.State == VmPowerState.Off)}";
    public string Notes => string.IsNullOrWhiteSpace(_s.Notes) ? "暂无备注" : _s.Notes!;
    public bool IsBusyState => State is VmPowerState.Starting or VmPowerState.Stopping or VmPowerState.Saving;
    public void Update(VmSummary incoming)
    {
        var oldState = _s.State; _s = incoming;
        if (oldState != incoming.State || true) RaiseAll(nameof(Summary), nameof(Name), nameof(State), nameof(StateText), nameof(StateGlyph), nameof(Subtitle), nameof(Notes), nameof(IsBusyState));
    }
    static string FormatBytes(long bytes, bool off) => off ? "—" : bytes >= 1073741824 ? $"{bytes / 1073741824.0:F1} GB" : $"{bytes / 1048576.0:F0} MB";
}

