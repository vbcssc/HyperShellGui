using HyperShell.Contracts;

namespace HyperShell.App.ViewModels;

public sealed class UsbDeviceItemViewModel : BindableBase
{
    readonly bool _enabled, _guestReady, _attachedToConfiguredGuest;
    bool _interactionAvailable = true;

    public UsbDeviceItemViewModel(VmUsbDeviceInfo device, VmUsbForwardingStatus status)
    {
        Device = device; _enabled = status.Enabled && status.GuestReady; _guestReady = status.GuestReady; _attachedToConfiguredGuest = device.Attached && !string.IsNullOrEmpty(status.SshHost) && device.ClientIPAddress == status.SshHost;
    }

    public VmUsbDeviceInfo Device { get; }
    public string Description => Device.Description;
    public string IdentityText => (string.IsNullOrEmpty(Device.VidPid) ? "" : Device.VidPid + " · ") + "总线 " + Device.BusId + (Device.Present ? "" : " · 设备当前不在线");
    public bool OwnedByThisVm => Device.OwnedByThisVm;
    public bool InteractionAvailable { get => _interactionAvailable; set { if (SetProperty(ref _interactionAvailable, value)) { Raise(nameof(CanClickForward)); Raise(nameof(CanClickRelease)); } } }
    public string StatusText
    {
        get
        {
            if (!Device.Present) return "已分配给当前虚拟机，但设备当前离线或已重新枚举";
            if (Device.OwnedByThisVm)
            {
                if (Device.ActiveOnThisVm) return "已转发到此虚拟机 · 客户机端口 " + Device.GuestPort;
                if (Device.Attached) return "旧连接仍附着在宿主，需要重新连接以恢复";
                if (Device.Shared) return "已分配给此虚拟机，但客户机尚未挂接";
                return "绑定状态已变化，可重新连接";
            }
            if (Device.Attached && _attachedToConfiguredGuest) return "已附着到配置的客户机地址，尚未纳入转发记录";
            if (Device.Attached) return "已被其他客户端占用" + (string.IsNullOrEmpty(Device.ClientIPAddress) ? "" : " · " + Device.ClientIPAddress);
            if (Device.OwnedByOtherVm) return "已分配给其他虚拟机";
            if (Device.Shared) return Device.ClientIPAddress is null ? "已由 usbipd 手工共享，尚未分配给虚拟机" : "已被客户端占用";
            return "当前由 Windows 宿主独占";
        }
    }

    bool CanForwardRaw => _enabled && Device.Present && !Device.ActiveOnThisVm && !Device.OwnedByOtherVm && (!Device.Attached || _attachedToConfiguredGuest);
    public bool CanClickForward => CanForwardRaw && _interactionAvailable;
    public string ForwardText
    {
        get
        {
            if (Device.ActiveOnThisVm) return "已转发";
            if (!Device.Present) return "不可用";
            if (Device.Attached) return Device.OwnedByThisVm ? "重新连接" : "纳管已有挂接";
            if (Device.OwnedByOtherVm) return "已分配给其他虚拟机";
            if (!Device.OwnedByThisVm && Device.Shared) return "转发到此虚拟机";
            if (Device.OwnedByThisVm) return Device.Shared ? "重新连接" : "重新绑定并转发";
            return "转发到此虚拟机";
        }
    }

    public bool CanClickRelease => Device.OwnedByThisVm && _interactionAvailable;
    public void RefreshPresentation() { Raise(nameof(StatusText)); Raise(nameof(IdentityText)); Raise(nameof(ForwardText)); Raise(nameof(CanClickForward)); Raise(nameof(CanClickRelease)); }
}

