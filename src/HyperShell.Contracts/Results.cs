namespace HyperShell.Contracts;

public sealed class VmListResult { public List<VmSummary> Vms { get; set; } = new(); }
public sealed class SnapshotListResult { public List<SnapshotInfo> Snapshots { get; set; } = new(); }
public sealed class SwitchListResult { public List<SwitchInfo> Switches { get; set; } = new(); }
public sealed class MetricsResult { public List<VmMetricSample> Samples { get; set; } = new(); }
public sealed class MessageResult { public string Message { get; set; } = ""; public Guid? VmId { get; set; } public Guid? NewVmId { get; set; } public string? ExportFolder { get; set; } public List<string> DeletedDisks { get; set; } = new(); public List<string> SkippedSharedDisks { get; set; } = new(); public string? MovedTo { get; set; } public List<string> MovedDisks { get; set; } = new(); public string? DiskPath { get; set; } public long? BeforeBytes { get; set; } public long? AfterBytes { get; set; } public long? FreedBytes { get; set; } public string? SourceDiskPath { get; set; } public string? NewDiskPath { get; set; } public string? TargetVhdType { get; set; } public string? TargetVhdFormat { get; set; } public long? SourceFileBytes { get; set; } public long? DestinationFileBytes { get; set; } public long? VirtualSizeBytes { get; set; } public bool? SwitchedToConverted { get; set; } public bool? OriginalRetained { get; set; } }

public sealed class DiskConversionRecoveryResult { public string Status { get; set; } = "none"; public string Message { get; set; } = ""; public Guid? VmId { get; set; } public string? VmName { get; set; } public string? SourcePath { get; set; } public string? DestinationPath { get; set; } public bool DestinationExists { get; set; } public DateTimeOffset? StartedAt { get; set; } }

