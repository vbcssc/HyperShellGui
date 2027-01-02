// -----------------------------------------------------------------------------
// Project : HyperShellGui
// File    : src/HyperShell.Contracts/Models.cs
// Target  : .NET 8 (net8.0)
// Notes   : Pure POCO contract models. No WPF / PowerShell / third-party deps.
//           All models expose mutable get/set properties so that
//           System.Text.Json can serialize and deserialize them without
//           custom converters or constructor binding.
//
//           VmSummary is intentionally NOT sealed: VmDetail derives from it.
//           Every other model is sealed.
// -----------------------------------------------------------------------------

using System;
using System.Collections.Generic;

namespace HyperShell.Contracts;

/// <summary>
/// Normalized power state of a virtual machine.
/// </summary>
public enum VmPowerState
{
    Unknown,
    Off,
    Running,
    Paused,
    Saved,
    Starting,
    Stopping,
    Saving,
    SavedCritical,
    PausedCritical,
    Other
}

/// <summary>
/// Lightweight VM projection used by list / grid views.
/// Not sealed because <see cref="VmDetail"/> extends it.
/// </summary>
public class VmSummary
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public VmPowerState State { get; set; }

    public string RawState { get; set; } = "";

    public int Generation { get; set; }

    public long MemoryAssignedBytes { get; set; }

    public long MemoryDemandBytes { get; set; }

    public int ProcessorCount { get; set; }

    public string Uptime { get; set; } = "";

    public string? Notes { get; set; }

    public string? Status { get; set; }

    public string? Heartbeat { get; set; }
}

/// <summary>
/// Full VM projection used by the detail pane.
/// </summary>
public sealed class VmDetail : VmSummary
{
    public string HostName { get; set; } = "";

    public string Version { get; set; } = "";

    public string? ProcessorDescription { get; set; }

    public VmMemoryInfo Memory { get; set; } = new();

    public List<VmAdapterInfo> Adapters { get; set; } = new();

    public List<VmDiskInfo> Disks { get; set; } = new();

    public List<VmDvdInfo> Dvds { get; set; } = new();

    public List<VmIntegrationInfo> IntegrationServices { get; set; } = new();

    public List<string> BootOrder { get; set; } = new();
}

/// <summary>
/// Static and dynamic memory configuration / consumption of a VM.
/// </summary>
public sealed class VmMemoryInfo
{
    public bool DynamicEnabled { get; set; }

    public long StartupBytes { get; set; }

    public long MinimumBytes { get; set; }

    public long MaximumBytes { get; set; }

    public long AssignedBytes { get; set; }

    public long DemandBytes { get; set; }

    public int BufferPercent { get; set; }
}

/// <summary>
/// Virtual network adapter attached to a VM.
/// </summary>
public sealed class VmAdapterInfo
{
    public string Id { get; set; } = "";

    public string Name { get; set; } = "";

    public string SwitchName { get; set; } = "";

    public string MacAddress { get; set; } = "";

    public bool Connected { get; set; }

    public bool IsLegacy { get; set; }
}

/// <summary>
/// Virtual hard disk attached to a VM controller.
/// </summary>
public sealed class VmDiskInfo
{
    public string Path { get; set; } = "";

    public string ControllerType { get; set; } = "";

    public int ControllerNumber { get; set; }

    public int ControllerLocation { get; set; }

    public string VhdFormat { get; set; } = "";
    public long? VirtualSizeBytes { get; set; }

    public string VhdType { get; set; } = "";

    public long? FileSizeBytes { get; set; }

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConvertEligible => (string.Equals(VhdFormat, "VHDX", StringComparison.OrdinalIgnoreCase) || string.Equals(VhdFormat, "VHD", StringComparison.OrdinalIgnoreCase)) && (string.Equals(VhdType, "Dynamic", StringComparison.OrdinalIgnoreCase) || string.Equals(VhdType, "Fixed", StringComparison.OrdinalIgnoreCase));

    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsReclaimEligible => string.Equals(VhdFormat, "VHDX", StringComparison.OrdinalIgnoreCase) && string.Equals(VhdType, "Dynamic", StringComparison.OrdinalIgnoreCase);

    [System.Text.Json.Serialization.JsonIgnore]
    public string VhdTypeText => string.Equals(VhdFormat, "VHDX", StringComparison.OrdinalIgnoreCase) || string.Equals(VhdFormat, "VHD", StringComparison.OrdinalIgnoreCase)
        ? (string.Equals(VhdType, "Dynamic", StringComparison.OrdinalIgnoreCase) ? "动态扩展" : string.Equals(VhdType, "Fixed", StringComparison.OrdinalIgnoreCase) ? "固定大小" : string.Equals(VhdType, "Differencing", StringComparison.OrdinalIgnoreCase) ? "差异磁盘" : "未知类型") + " " + VhdFormat.ToUpperInvariant()
        : "";
}

/// <summary>
/// Virtual DVD drive attached to a VM controller.
/// </summary>
public sealed class VmDvdInfo
{
    public string ControllerType { get; set; } = "";

    public int ControllerNumber { get; set; }

    public int ControllerLocation { get; set; }

    public string? Path { get; set; }
}

/// <summary>
/// Integration service / component state reported by the guest.
/// </summary>
public sealed class VmIntegrationInfo
{
    public string Name { get; set; } = "";

    public bool Enabled { get; set; }

    public bool Running { get; set; }

    public bool Healthy { get; set; }
}

/// <summary>
/// Aggregated Hyper-V host information.
/// </summary>
public sealed class HostInfo
{
    public string HostName { get; set; } = "";

    public string? HyperVVersion { get; set; }

    public int LogicalProcessorCount { get; set; }

    public long TotalMemoryBytes { get; set; }

    public long AvailableMemoryBytes { get; set; }

    public int TotalVms { get; set; }

    public int RunningVms { get; set; }

    public int PausedVms { get; set; }

    public int SavedVms { get; set; }

    public int OffVms { get; set; }

    public string? VirtualMachinePath { get; set; }

    public string? VirtualHardDiskPath { get; set; }

    public bool EnhancedSessionModeEnabled { get; set; }
}

/// <summary>
/// Checkpoint / snapshot metadata.
/// </summary>
public sealed class SnapshotInfo
{
    public Guid Id { get; set; }

    public Guid VmId { get; set; }

    public string Name { get; set; } = "";

    public string SnapshotType { get; set; } = "";

    public string CreatedAt { get; set; } = "";

    public string? ParentId { get; set; }

    public string? Notes { get; set; }
}

/// <summary>
/// Virtual switch metadata.
/// </summary>
public sealed class SwitchInfo
{
    public Guid Id { get; set; }

    public string Name { get; set; } = "";

    public string SwitchType { get; set; } = "";

    public string Notes { get; set; } = "";

    public string? NetAdapterInterfaceDescription { get; set; }

    public bool AllowManagementOS { get; set; }

    public int ConnectedVmCount { get; set; }
}

/// <summary>
/// One point-in-time performance measurement. Nullable values mean
/// "not available / not collected" for this sample.
/// </summary>
public sealed class MetricSample
{
    public DateTimeOffset Timestamp { get; set; }

    public double? CpuPercent { get; set; }

    public long? AssignedMemoryBytes { get; set; }

    public long? DemandMemoryBytes { get; set; }

    public double? DiskReadBytesPerSec { get; set; }

    public double? DiskWriteBytesPerSec { get; set; }

    public double? NetworkBytesPerSec { get; set; }

    public string? Heartbeat { get; set; }
}

/// <summary>
/// A metric sample bound to a specific VM.
/// </summary>
public sealed class VmMetricSample
{
    public Guid VmId { get; set; }

    public MetricSample Sample { get; set; } = new();
}
