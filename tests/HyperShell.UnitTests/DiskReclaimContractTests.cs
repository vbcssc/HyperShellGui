using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class DiskReclaimContractTests
{
    static RequestEnvelope Req(OperationId op, object? args = null, string? vmId = null)
    {
        Dictionary<string, JsonElement>? typed = args is null ? null : JsonSerializer.SerializeToElement(args, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        return new RequestEnvelope { RequestId = "reclaim-test", Operation = op, VmId = vmId ?? Guid.NewGuid().ToString(), Arguments = typed };
    }

    [Fact]
    public void Reclaim_is_an_explicit_offline_disk_write_with_no_deleted_files_or_formatted_disks()
    {
        var op = OperationCatalog.Get(OperationId.ReclaimVmDiskSpace);
        Assert.Equal("回收磁盘空间", op.Title);
        Assert.Equal(OpKind.Write, op.Kind);
        Assert.Equal(RiskLevel.Disruptive, op.Risk);
        Assert.Equal(new[] { "Off" }, op.AllowedVmStates);
    }

    [Fact]
    public void Validator_accepts_only_a_vhdx_path_for_the_selected_vm()
    {
        var good = Req(OperationId.ReclaimVmDiskSpace, new { path = @"C:\Lab VMs\Data's disk.vhdx" });
        Assert.True(RequestValidator.TryValidate(good, out var error), error);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReclaimVmDiskSpace, new { path = @"C:\Lab\legacy.vhd" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReclaimVmDiskSpace, new { path = @"C:\Lab\other.vhdx", mode = "Quick" }), out var extra)); Assert.Contains("不接受", extra);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReclaimVmDiskSpace, new { path = @"\\server\share\disk.vhdx" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReclaimVmDiskSpace, new { path = @"C:\Lab\..\disk.vhdx" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReclaimVmDiskSpace, new { path = @"C:\Lab\disk.vhdx", script = "Remove-Item C:\\ -Recurse" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReclaimVmDiskSpace), out _));
        var noVm = Req(OperationId.ReclaimVmDiskSpace, new { path = @"C:\Lab\disk.vhdx" }); noVm.VmId = null; Assert.False(RequestValidator.TryValidate(noVm, out var vmError)); Assert.Contains("GUID", vmError);
    }

    [Fact]
    public void Preview_is_read_only_mount_full_compact_and_dismount_with_quoted_literal_path()
    {
        var id = Guid.NewGuid().ToString();
        var args = Req(OperationId.ReclaimVmDiskSpace, new { path = @"D:\Lab VMs\Data's disk.vhdx" }).Arguments;
        var text = PreviewBuilder.Build(OperationId.ReclaimVmDiskSpace, id, args);
        var quoted = "'D:\\Lab VMs\\Data''s disk.vhdx'";
        Assert.Equal("$vm = Get-VM -Id '" + id + "'; Mount-VHD -Path " + quoted + " -ReadOnly; Optimize-VHD -Path " + quoted + " -Mode Full; Dismount-VHD -Path " + quoted, text);
        Assert.DoesNotContain("Remove-Item", text, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("New-VHD", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("VHDX", "Dynamic", true, "动态扩展 VHDX")]
    [InlineData("VHDX", "Fixed", false, "固定大小 VHDX")]
    [InlineData("VHDX", "Differencing", false, "差异磁盘 VHDX")]
    [InlineData("VHD", "Dynamic", false, "动态扩展 VHD")]
    [InlineData("", "", false, "")]
    public void Only_dynamic_vhdx_is_eligible_for_reclaim(string format, string type, bool eligible, string label)
    {
        var disk = new VmDiskInfo { Path = @"D:\Lab\data.vhdx", VhdFormat = format, VhdType = type, FileSizeBytes = 123456789 };
        Assert.Equal(eligible, disk.IsReclaimEligible);
        Assert.Equal(label, disk.VhdTypeText);
    }

    [Fact]
    public void Disk_metadata_and_reclaim_accounting_round_trip_without_exposing_UI_helpers()
    {
        var disk = new VmDiskInfo { Path = @"D:\Lab\data.vhdx", VhdFormat = "VHDX", VhdType = "Dynamic", FileSizeBytes = 2147483648 };
        var json = JsonSerializer.Serialize(disk, JsonDefaults.Options);
        Assert.DoesNotContain("isReclaimEligible", json); Assert.DoesNotContain("vhdTypeText", json);
        var back = JsonSerializer.Deserialize<VmDiskInfo>(json, JsonDefaults.Options)!;
        Assert.Equal("VHDX", back.VhdFormat); Assert.Equal("Dynamic", back.VhdType); Assert.Equal(2147483648, back.FileSizeBytes); Assert.True(back.IsReclaimEligible);
        var result = new MessageResult { Message = "ok", DiskPath = disk.Path, BeforeBytes = 2147483648, AfterBytes = 1073741824, FreedBytes = 1073741824 };
        var roundTrip = JsonSerializer.Deserialize<MessageResult>(JsonSerializer.Serialize(result, JsonDefaults.Options), JsonDefaults.Options)!;
        Assert.Equal(disk.Path, roundTrip.DiskPath); Assert.Equal(2147483648, roundTrip.BeforeBytes); Assert.Equal(1073741824, roundTrip.AfterBytes); Assert.Equal(1073741824, roundTrip.FreedBytes);
    }
}
