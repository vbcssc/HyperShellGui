namespace HyperShell.Contracts;

public sealed class VmListResult { public List<VmSummary> Vms { get; set; } = new(); }
public sealed class SnapshotListResult { public List<SnapshotInfo> Snapshots { get; set; } = new(); }
public sealed class SwitchListResult { public List<SwitchInfo> Switches { get; set; } = new(); }
public sealed class MetricsResult { public List<VmMetricSample> Samples { get; set; } = new(); }
public sealed class MessageResult { public string Message { get; set; } = ""; public Guid? VmId { get; set; } public Guid? NewVmId { get; set; } public string? ExportFolder { get; set; } public List<string> DeletedDisks { get; set; } = new(); public List<string> SkippedSharedDisks { get; set; } = new(); public string? MovedTo { get; set; } public List<string> MovedDisks { get; set; } = new(); }

