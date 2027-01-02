using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class DiskConvertContractTests
{
    static RequestEnvelope Req(OperationId op, object? args = null, string? vmId = null)
    {
        Dictionary<string, JsonElement>? typed = args is null ? null : JsonSerializer.SerializeToElement(args, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        return new RequestEnvelope { RequestId = "convert-test", Operation = op, VmId = vmId ?? Guid.NewGuid().ToString(), Arguments = typed };
    }

    [Fact]
    public void Convert_is_an_explicit_offline_disruptive_write_and_recovery_status_is_read_only()
    {
        var op = OperationCatalog.Get(OperationId.ConvertVmDisk);
        Assert.Equal("转换磁盘格式", op.Title);
        Assert.Equal(OpKind.Write, op.Kind); Assert.Equal(RiskLevel.Disruptive, op.Risk); Assert.Equal(new[] { "Off" }, op.AllowedVmStates);
        var recovery = OperationCatalog.Get(OperationId.GetDiskConversionRecovery);
        Assert.Equal(OpKind.Read, recovery.Kind); Assert.Empty(recovery.AllowedVmStates);
    }

    [Theory]
    [InlineData("C:\\Lab\\root.vhdx", "C:\\Lab\\root-converted.vhdx", "Dynamic", true)]
    [InlineData("C:\\Lab\\legacy.vhd", "D:\\Archive\\modern fixed.vhdx", "Fixed", true)]
    [InlineData("C:\\Lab\\modern.vhdx", "C:\\Lab\\legacy.vhd", "Dynamic", false)]
    public void Validator_accepts_native_source_and_new_destination_with_typed_arguments(string source, string destination, string type, bool switchToConverted)
    {
        var good = Req(OperationId.ConvertVmDisk, new { path = source, destinationPath = destination, vhdType = type, switchToConverted });
        Assert.True(RequestValidator.TryValidate(good, out var error), error);
    }

    [Fact]
    public void Validator_rejects_other_formats_bad_types_missing_switch_extra_arguments_and_unsafe_paths()
    {
        static bool Valid(object args) => RequestValidator.TryValidate(Req(OperationId.ConvertVmDisk, args), out _);
        Assert.False(Valid(new { path = @"C:\Lab\disk.vmdk", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Dynamic", switchToConverted = true }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vdi", vhdType = "Dynamic", switchToConverted = true }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.avhdx", vhdType = "Dynamic", switchToConverted = true }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "dynamic", switchToConverted = true }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Differencing", switchToConverted = true }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Dynamic" }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Dynamic", switchToConverted = "yes" }));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ConvertVmDisk, new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Dynamic", switchToConverted = true, deleteSource = true }), out var extra)); Assert.Contains("不接受", extra);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ConvertVmDisk, new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Dynamic", switchToConverted = true, script = "Remove-Item C:\\ -Recurse" }), out _));
        Assert.False(Valid(new { path = @"\\server\share\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Dynamic", switchToConverted = true }));
        Assert.False(Valid(new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\..\out.vhdx", vhdType = "Dynamic", switchToConverted = true }));
        var noVm = Req(OperationId.ConvertVmDisk, new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Fixed", switchToConverted = false }); noVm.VmId = null; Assert.False(RequestValidator.TryValidate(noVm, out var vmError)); Assert.Contains("GUID", vmError);
    }

    [Fact]
    public void Recovery_status_query_is_host_level_and_rejects_arguments()
    {
        var query = Req(OperationId.GetDiskConversionRecovery); query.VmId = null; Assert.True(RequestValidator.TryValidate(query, out var error), error);
        var withArgs = Req(OperationId.GetDiskConversionRecovery, new { path = @"C:\Lab\disk.vhdx" }); withArgs.VmId = null; Assert.False(RequestValidator.TryValidate(withArgs, out var argError)); Assert.Contains("不接受", argError);
    }

    [Fact]
    public void Preview_is_offline_convert_to_new_destination_with_quoted_paths_and_never_deletes_source()
    {
        var id = Guid.NewGuid().ToString(); var args = Req(OperationId.ConvertVmDisk, new { path = @"D:\Lab VMs\Data's disk.vhd", destinationPath = @"E:\Out\New's disk.vhdx", vhdType = "Fixed", switchToConverted = true }).Arguments;
        var text = PreviewBuilder.Build(OperationId.ConvertVmDisk, id, args);
        Assert.Contains("$vm = Get-VM -Id '" + id + "'", text);
        Assert.Contains("Convert-VHD -Path 'D:\\Lab VMs\\Data''s disk.vhd' -DestinationPath 'E:\\Out\\New''s disk.vhdx' -VHDType Fixed", text);
        Assert.Contains("保留源盘，不使用删除源参数", text); Assert.DoesNotContain("-DeleteSource", text, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Remove-Item", text, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain(" -DeleteSource", text, StringComparison.OrdinalIgnoreCase); Assert.DoesNotContain("Format-Volume", text, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("VHDX", "Dynamic", true)] [InlineData("VHDX", "Fixed", true)] [InlineData("VHD", "Dynamic", true)] [InlineData("VHD", "Fixed", true)]
    [InlineData("VHDX", "Differencing", false)] [InlineData("VHD", "Differencing", false)] [InlineData("VHDX", "", false)] [InlineData("", "Fixed", false)]
    public void Only_standalone_fixed_or_dynamic_vhd_and_vhdx_are_convert_eligible(string format, string type, bool eligible)
    {
        var disk = new VmDiskInfo { Path = @"D:\Lab\data.vhdx", VhdFormat = format, VhdType = type, VirtualSizeBytes = 68304099738L, FileSizeBytes = 26500000000L };
        Assert.Equal(eligible, disk.IsConvertEligible);
    }

    [Fact]
    public void Conversion_metadata_accounting_and_recovery_status_round_trip_without_serializing_UI_helpers()
    {
        var disk = new VmDiskInfo { Path = @"D:\Lab\legacy.vhd", VhdFormat = "VHD", VhdType = "Fixed", VirtualSizeBytes = 68719476736L, FileSizeBytes = 28700000000L };
        var diskJson = JsonSerializer.Serialize(disk, JsonDefaults.Options); Assert.DoesNotContain("isConvertEligible", diskJson); Assert.DoesNotContain("vhdTypeText", diskJson);
        var back = JsonSerializer.Deserialize<VmDiskInfo>(diskJson, JsonDefaults.Options)!; Assert.Equal(68719476736L, back.VirtualSizeBytes); Assert.Equal(28700000000L, back.FileSizeBytes); Assert.True(back.IsConvertEligible);
        var result = new MessageResult { Message = "ok", VmId = Guid.NewGuid(), SourceDiskPath = disk.Path, NewDiskPath = @"D:\Lab\legacy-converted.vhdx", TargetVhdType = "Dynamic", TargetVhdFormat = "VHDX", SourceFileBytes = 123L, DestinationFileBytes = 456L, VirtualSizeBytes = 789L, SwitchedToConverted = true, OriginalRetained = true };
        var roundTrip = JsonSerializer.Deserialize<MessageResult>(JsonSerializer.Serialize(result, JsonDefaults.Options), JsonDefaults.Options)!;
        Assert.Equal(result.SourceDiskPath, roundTrip.SourceDiskPath); Assert.Equal(result.NewDiskPath, roundTrip.NewDiskPath); Assert.Equal("Dynamic", roundTrip.TargetVhdType); Assert.Equal("VHDX", roundTrip.TargetVhdFormat); Assert.Equal(123L, roundTrip.SourceFileBytes); Assert.Equal(456L, roundTrip.DestinationFileBytes); Assert.Equal(789L, roundTrip.VirtualSizeBytes); Assert.True(roundTrip.SwitchedToConverted); Assert.True(roundTrip.OriginalRetained);
        var notice = new DiskConversionRecoveryResult { Status = "recovered", Message = "restored", VmId = result.VmId, VmName = "HSG-Test-Convert", SourcePath = disk.Path, DestinationPath = result.NewDiskPath, DestinationExists = true, StartedAt = DateTimeOffset.Parse("2027-01-01T12:34:56Z") };
        var noticeBack = JsonSerializer.Deserialize<DiskConversionRecoveryResult>(JsonSerializer.Serialize(notice, JsonDefaults.Options), JsonDefaults.Options)!; Assert.Equal("recovered", noticeBack.Status); Assert.True(noticeBack.DestinationExists); Assert.Equal(notice.StartedAt, noticeBack.StartedAt);
    }
}
