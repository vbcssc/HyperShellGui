using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class ContractTests
{
    static Dictionary<string, JsonElement> Args(object value) => JsonSerializer.SerializeToElement(value, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    static RequestEnvelope Req(OperationId op, object? args = null, string? vmId = null) => new() { RequestId = "test-1", Operation = op, VmId = vmId ?? Guid.NewGuid().ToString(), Arguments = args is null ? null : Args(args) };

    [Fact] public void Catalog_covers_every_operation_exactly_once()
    {
        var values = Enum.GetValues<OperationId>(); Assert.Equal(values.Length, OperationCatalog.All.Count); foreach (var id in values) { var d = OperationCatalog.Get(id); Assert.False(string.IsNullOrWhiteSpace(d.Title)); Assert.Equal(id, d.Id); }
    }

    [Fact] public void Catalog_marks_lifecycle_and_dangerous_actions_accurately()
    {
        Assert.Equal(RiskLevel.Disruptive, OperationCatalog.Get(OperationId.TurnOffVm).Risk); Assert.Equal(RiskLevel.Disruptive, OperationCatalog.Get(OperationId.ResetVm).Risk); Assert.Equal("重启电源", OperationCatalog.Get(OperationId.ResetVm).Title); Assert.Equal(RiskLevel.Destructive, OperationCatalog.Get(OperationId.DeleteVm).Risk);
        Assert.Equal(RiskLevel.Normal, OperationCatalog.Get(OperationId.StartVm).Risk); Assert.Contains("Off", OperationCatalog.Get(OperationId.StartVm).AllowedVmStates); Assert.Contains("Saved", OperationCatalog.Get(OperationId.StartVm).AllowedVmStates);
        Assert.Equal(new[] { "Off" }, OperationCatalog.Get(OperationId.SetVmMemory).AllowedVmStates); Assert.Equal(OpKind.Read, OperationCatalog.Get(OperationId.GetMetrics).Kind);
    }

    [Fact] public void Raw_delete_and_file_read_operations_are_not_exposed()
    { Assert.DoesNotContain("DeleteOwnedDisks", Enum.GetNames<OperationId>()); Assert.DoesNotContain("ReadFileAsBase64", Enum.GetNames<OperationId>()); }

    [Theory]
    [InlineData(@"C:\Hyper-V\a.vhdx", true)] [InlineData("d:/vm/disk.vhd", true)] [InlineData("C:relative.vhdx", false)] [InlineData(@"\\server\share\a.vhdx", false)]
    [InlineData(@"C:\Hyper-V\..\Windows\a.vhdx", false)] [InlineData("C:\\bad\0name", false)] [InlineData("", false)] [InlineData("C:\\ok\n.txt", false)]
    public void Local_path_rules_are_strict(string path, bool ok) => Assert.Equal(ok, InputRules.IsLocalAbsolutePath(path));

    [Theory]
    [InlineData("Win11-Dev", true)] [InlineData("name", true)] [InlineData(" leading", false)] [InlineData("trailing ", false)] [InlineData("", false)] [InlineData("a\tb", false)] [InlineData("a\nb", false)]
    public void Safe_name_rejects_trim_and_control(string s, bool ok) => Assert.Equal(ok, InputRules.IsSafeName(s));

    [Fact] public void Validator_rejects_bad_envelope_fields()
    {
        Assert.False(RequestValidator.TryValidate(new RequestEnvelope { RequestId = "", Operation = OperationId.ListVms }, out _));
        Assert.False(RequestValidator.TryValidate(new RequestEnvelope { RequestId = "x", ProtocolVersion = "2.0", Operation = OperationId.ListVms }, out _));
        Assert.False(RequestValidator.TryValidate(new RequestEnvelope { RequestId = "x", Operation = OperationId.StartVm, VmId = "not-guid" }, out _));
        Assert.False(RequestValidator.TryValidate(new RequestEnvelope { RequestId = "x", Operation = (OperationId)9999 }, out _));
        Assert.True(RequestValidator.TryValidate(new RequestEnvelope { RequestId = "x", Operation = OperationId.ListVms }, out _));
    }

    [Fact] public void Validator_rejects_raw_script_or_unexpected_keys()
    {
        var r = Req(OperationId.StartVm, new { script = "Remove-Item C:\\ -Recurse" }); Assert.False(RequestValidator.TryValidate(r, out var error)); Assert.Contains("不接受", error);
    }

    [Fact] public void Validator_accepts_and_rejects_memory_bounds()
    {
        Assert.True(RequestValidator.TryValidate(Req(OperationId.SetVmMemory, new { dynamic = true, startupMB = 1024, minimumMB = 512, maximumMB = 2048, buffer = 20 }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.SetVmMemory, new { dynamic = true, startupMB = 4096, minimumMB = 512, maximumMB = 2048, buffer = 20 }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.SetVmMemory, new { dynamic = true, startupMB = 0, minimumMB = 512, maximumMB = 2048, buffer = 20 }), out _));
    }

    [Fact] public void Validator_checks_paths_extensions_and_confirmation_payload()
    {
        Assert.True(RequestValidator.TryValidate(Req(OperationId.AddVmDisk, new { path = @"C:\VMs\data.vhdx" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.AddVmDisk, new { path = @"C:\VMs\data.iso" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.AddVmDisk, new { path = @"\\evil\share\data.vhdx" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.DeleteVm, new { deleteOwnedDisks = false }), out _));
        Assert.True(RequestValidator.TryValidate(Req(OperationId.DeleteVm, new { deleteOwnedDisks = false, confirmationName = "Win11-Dev" }), out _));
    }

    [Fact] public void Validator_requires_external_switch_adapter_but_not_for_private()
    {
        Assert.False(RequestValidator.TryValidate(Req(OperationId.CreateSwitch, new { name = "HSG-Test-Switch", switchType = "External" }, null), out _));
        Assert.True(RequestValidator.TryValidate(Req(OperationId.CreateSwitch, new { name = "HSG-Test-Switch", switchType = "External", netAdapterName = "Not-A-Real-Adapter", allowManagementOS = false }, null), out _));
        Assert.True(RequestValidator.TryValidate(Req(OperationId.CreateSwitch, new { name = "HSG-Test-Switch", switchType = "Private" }, null), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.CreateSwitch, new { name = "HSG-Test-Switch", switchType = "NAT" }, null), out _));
    }

    [Theory]
    [InlineData("Lab clone 01", true)] [InlineData("Win11 [测试] (副本)", true)] [InlineData("计划.修订", true)]
    [InlineData(@"..\escape", false)] [InlineData(@"sub/escape", false)] [InlineData(@"sub\escape", false)] [InlineData("..", false)] [InlineData("bad.", false)]
    [InlineData("CON", false)] [InlineData("nul.txt", false)] [InlineData("COM9", false)] [InlineData("bad*wild", false)] [InlineData("bad:drive", false)] [InlineData("bad\0nul", false)] [InlineData("", false)]
    public void Directory_safe_names_reject_traversal_device_names_and_wildcards(string name, bool ok) => Assert.Equal(ok, InputRules.IsSafeFileName(name));

    [Fact] public void Validator_rejects_traversal_in_names_used_as_new_directories()
    {
        var guid = Guid.NewGuid().ToString();
        var cloneBad = Req(OperationId.CloneVm, new { newName = @"..\..\Outside", destinationRoot = @"C:\Lab\Clones" }, guid);
        var cloneGood = Req(OperationId.CloneVm, new { newName = "Lab clone [1]", destinationRoot = @"C:\Lab\Clones" }, guid);
        var importBad = Req(OperationId.ImportVm, new { sourceFolder = @"C:\Lab\Export", newName = "sub/escape", destinationRoot = @"C:\Lab\Imported" }, null);
        var importGood = Req(OperationId.ImportVm, new { sourceFolder = @"C:\Lab\Export", newName = "Lab import 02", destinationRoot = @"C:\Lab\Imported" }, null);
        var createBad = Req(OperationId.CreateVm, new { name = "CON", generation = 2, cpu = 1, memoryMB = 1024, diskMode = "none" }, null);
        var createGood = Req(OperationId.CreateVm, new { name = "空白 [测试] 01", generation = 2, cpu = 1, memoryMB = 1024, diskMode = "none" }, null);
        Assert.False(RequestValidator.TryValidate(cloneBad, out _)); Assert.True(RequestValidator.TryValidate(cloneGood, out _));
        Assert.False(RequestValidator.TryValidate(importBad, out _)); Assert.True(RequestValidator.TryValidate(importGood, out _));
        Assert.False(RequestValidator.TryValidate(createBad, out _)); Assert.True(RequestValidator.TryValidate(createGood, out _));
    }

    [Fact] public void Validator_accepts_boot_labels_returned_by_the_host_but_not_controls()
    {
        var guid = Guid.NewGuid().ToString();
        var labels = new[] { "EFI Hard Drive · SCSI 0:0 〔1〕", "EFI Network · NIC-1 〔2〕", new string('x', 180) };
        Assert.True(RequestValidator.TryValidate(Req(OperationId.SetBootOrder, new { devices = labels }, guid), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.SetBootOrder, new { devices = new[] { "bad\nlabel" } }, guid), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.SetBootOrder, new { devices = Array.Empty<string>() }, guid), out _));
    }

}

