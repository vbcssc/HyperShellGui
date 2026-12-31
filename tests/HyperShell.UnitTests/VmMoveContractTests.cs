using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class VmMoveContractTests
{
    static RequestEnvelope Req(OperationId op, object? args = null, string? vmId = null)
    {
        Dictionary<string, JsonElement>? typed = args is null ? null : JsonSerializer.SerializeToElement(args, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        return new RequestEnvelope { RequestId = "move-test", Operation = op, VmId = vmId ?? Guid.NewGuid().ToString(), Arguments = typed };
    }

    [Fact]
    public void Move_and_location_operations_have_explicit_read_and_write_contracts()
    {
        var read = OperationCatalog.Get(OperationId.GetVmFileLocations); Assert.Equal(OpKind.Read, read.Kind); Assert.Equal(RiskLevel.ReadOnly, read.Risk); Assert.Contains("Running", read.AllowedVmStates); Assert.Contains("Off", read.AllowedVmStates);
        var move = OperationCatalog.Get(OperationId.MoveVm); Assert.Equal(OpKind.Write, move.Kind); Assert.Equal(RiskLevel.Disruptive, move.Risk); Assert.Equal(new[] { "Off" }, move.AllowedVmStates);
    }

    [Theory]
    [InlineData(@"D:\Virtual Machines\Windows10-Base", true)]
    [InlineData(@"D:\Virtual Machines\My VM.v2", true)]
    [InlineData(@"D:\Virtual Machines\O'Brien-lab", true)]
    [InlineData(@"D:/Virtual Machines/New", true)]
    [InlineData(@"D:\VMs\Lab-Debian\子目录", true)]
    [InlineData(@"D:\VMs\Trailing\", true)]
    [InlineData(@"D:\parent\..\escape", false)]
    [InlineData(@"..\escape", false)]
    [InlineData(@"\\server\share\VM", false)]
    [InlineData("D:relative", false)]
    [InlineData("", false)]
    [InlineData(@"D:\", false)]
    [InlineData(@"D:\VMs\CON", false)]
    [InlineData(@"D:\VMs\COM1.vhdx", false)]
    [InlineData(@"D:\VMs\bad:name", false)]
    [InlineData(@"D:\VMs\bad*name", false)]
    [InlineData(@"D:\VMs\nested\bad?name", false)]
    [InlineData(@"D:\VMs\trailing.", false)]
    [InlineData(@"D:\VMs\ leading", false)]
    [InlineData(@"D:\VMs\.\same", false)]
    public void Move_validator_accepts_one_complete_local_directory_and_rejects_unsafe_paths(string destinationPath, bool ok)
    {
        var req = Req(OperationId.MoveVm, new { destinationPath });
        var valid = RequestValidator.TryValidate(req, out var error);
        Assert.Equal(ok, valid);
        if (!ok) Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact]
    public void Move_requires_vm_guid_exact_fields_and_no_legacy_or_script_overrides()
    {
        var missingVm = Req(OperationId.MoveVm, new { destinationPath = @"D:\VMs\new" }); missingVm.VmId = null; Assert.False(RequestValidator.TryValidate(missingVm, out var vmError)); Assert.Contains("GUID", vmError);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.MoveVm, new { destinationPath = @"D:\VMs\new", overwrite = true }), out var extra)); Assert.Contains("不接受", extra);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.MoveVm, new { destinationRoot = @"D:\VMs", folderName = "new" }), out var legacy)); Assert.Contains("不接受", legacy);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.MoveVm, new { destinationPath = @"D:\VMs\new", script = "Remove-VM -Force" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.MoveVm), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.MoveVm, new { folderName = "new" }), out _));
    }

    [Fact]
    public void Reveal_location_read_takes_no_arguments_and_still_needs_a_vm()
    {
        var valid = Req(OperationId.GetVmFileLocations); Assert.True(RequestValidator.TryValidate(valid, out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.GetVmFileLocations, new { path = @"C:\Windows" }), out var error)); Assert.Contains("不接受", error);
        valid.VmId = Guid.NewGuid().ToString(); Assert.True(RequestValidator.TryValidate(valid, out _));
        valid.VmId = "not-a-guid"; Assert.False(RequestValidator.TryValidate(valid, out _));
    }

    [Fact]
    public void Move_preview_uses_the_complete_directory_as_one_native_argument_and_quotes_it()
    {
        var id = Guid.NewGuid().ToString(); var args = Req(OperationId.MoveVm, new { destinationPath = @"D:\Lab VMs\VM's copy\Lab-Debian" }).Arguments; var text = PreviewBuilder.Build(OperationId.MoveVm, id, args);
        Assert.Equal("$vm = Get-VM -Id '" + id + "'; Move-VMStorage -VM $vm -DestinationStoragePath 'D:\\Lab VMs\\VM''s copy\\Lab-Debian'", text);
        Assert.DoesNotContain("-DestinationHost", text); Assert.DoesNotContain("Retain", text); Assert.DoesNotContain("Remove-Item", text);
    }

    [Fact]
    public void Location_and_relocation_results_round_trip_typed_paths()
    {
        var id = Guid.NewGuid(); var loc = new VmFileLocations { VmId = id, Name = "Lab VM", StorageRoot = @"D:\Lab VMs\Lab VM", ConfigurationPath = @"D:\Lab VMs\Lab VM\Virtual Machines\ID.VMCX", ConfigurationDirectory = @"D:\Lab VMs\Lab VM\Virtual Machines", DiskPaths = { @"D:\Lab VMs\Lab VM\Virtual Hard Disks\system.vhdx" }, SnapshotCount = 0 };
        var back = JsonSerializer.Deserialize<VmFileLocations>(JsonSerializer.Serialize(loc, JsonDefaults.Options), JsonDefaults.Options)!; Assert.Equal(id, back.VmId); Assert.Equal(loc.ConfigurationPath, back.ConfigurationPath); Assert.Single(back.DiskPaths);
        var result = JsonSerializer.Deserialize<MessageResult>(JsonSerializer.Serialize(new MessageResult { Message = "ok", VmId = id, MovedTo = @"E:\New\Lab VM", MovedDisks = { @"E:\New\Lab VM\Virtual Hard Disks\system.vhdx" } }, JsonDefaults.Options), JsonDefaults.Options)!; Assert.Equal(result.VmId, id); Assert.Equal(@"E:\New\Lab VM", result.MovedTo); Assert.Single(result.MovedDisks);
    }
}
