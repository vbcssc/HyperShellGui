namespace HyperShell.Contracts;

public sealed class VmFileLocations
{
    public Guid VmId { get; set; }
    public string Name { get; set; } = "";
    public string StorageRoot { get; set; } = "";
    public string ConfigurationPath { get; set; } = "";
    public string ConfigurationDirectory { get; set; } = "";
    public List<string> DiskPaths { get; set; } = new();
    public int SnapshotCount { get; set; }
}
