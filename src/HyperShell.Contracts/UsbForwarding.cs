namespace HyperShell.Contracts;

public sealed class VmUsbForwardingStatus
{
    public Guid VmId { get; set; }
    public bool Enabled { get; set; }
    public bool Configured { get; set; }
    public bool HostToolInstalled { get; set; }
    public string? HostToolVersion { get; set; }
    public string? HostMessage { get; set; }
    public bool GuestReady { get; set; }
    public string? GuestMessage { get; set; }
    public string? GuestPorts { get; set; }
    public string? SshHost { get; set; }
    public int SshPort { get; set; }
    public string? SshUser { get; set; }
    public string? KeyPath { get; set; }
    public string? SuggestedSshHost { get; set; }
    public List<VmUsbDeviceInfo> Devices { get; set; } = new();
}

public sealed class VmUsbDeviceInfo
{
    public string BusId { get; set; } = "";
    public string InstanceId { get; set; } = "";
    public string Description { get; set; } = "";
    public string VidPid { get; set; } = "";
    public string? PersistedGuid { get; set; }
    public string? ClientIPAddress { get; set; }
    public bool Present { get; set; }
    public bool Shared { get; set; }
    public bool Attached { get; set; }
    public bool OwnedByThisVm { get; set; }
    public bool OwnedByOtherVm { get; set; }
    public bool ActiveOnThisVm { get; set; }
    public string? GuestPort { get; set; }
}

