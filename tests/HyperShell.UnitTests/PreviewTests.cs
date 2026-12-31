using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class PreviewTests
{
    static Dictionary<string, JsonElement> Args(object value) => JsonSerializer.SerializeToElement(value, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
    static readonly string Id = Guid.NewGuid().ToString();

    [Theory]
    [InlineData(OperationId.StartVm, "Start-VM -VM $vm")]
    [InlineData(OperationId.ShutdownVm, "Stop-VM -VM $vm")]
    [InlineData(OperationId.TurnOffVm, "Stop-VM -VM $vm -TurnOff -Force")]
    [InlineData(OperationId.SuspendVm, "Suspend-VM -VM $vm")]
    [InlineData(OperationId.ResumeVm, "Resume-VM -VM $vm")]
    [InlineData(OperationId.ResetVm, "Restart-VM -VM $vm -Force")]
    [InlineData(OperationId.SaveVm, "Save-VM -VM $vm")]
    [InlineData(OperationId.DiscardSavedState, "Remove-VMSavedState -VMName $vm.Name")]
    public void Lifecycle_commands_bind_by_GUID_and_never_restore_vm(OperationId op, string command)
    { var text = PreviewBuilder.Build(op, Id, null); Assert.Equal("$vm = Get-VM -Id " + PreviewBuilder.PsQuote(Id) + "; " + command, text); }

    [Fact] public void PsQuote_doubles_single_quotes_and_keeps_dollar_literal()
    { Assert.Equal("'it''s $false $(calc)'", PreviewBuilder.PsQuote("it's $false $(calc)")); }

    [Fact] public void Dangerous_confirmation_and_delete_commands_are_explicit()
    {
        var data = Args(new { deleteOwnedDisks = true, confirmationName = "win'11" });
        var text = PreviewBuilder.Build(OperationId.DeleteVm, Id, data); Assert.Contains("Remove-VM -VM $vm -Force", text); Assert.Contains("仅删除经引用扫描确认独占的磁盘文件", text); Assert.DoesNotContain("Remove-Item", text);
        var notes = PreviewBuilder.Build(OperationId.SetVmNotes, Id, Args(new { notes = "tom's $(evil)" })); Assert.Contains("-Notes 'tom''s $(evil)'", notes);
    }

    [Fact] public void Dynamic_memory_preview_includes_resize_bounds_and_buffer()
    {
        var dynamicText = PreviewBuilder.Build(OperationId.SetVmMemory, Id, Args(new { dynamic = true, startupMB = 1024, minimumMB = 512, maximumMB = 4096, buffer = 15 }));
        Assert.Contains("-DynamicMemoryEnabled $true -StartupBytes 1024MB -MinimumBytes 512MB -MaximumBytes 4096MB -Buffer 15", dynamicText);
        var staticText = PreviewBuilder.Build(OperationId.SetVmMemory, Id, Args(new { dynamic = false, startupMB = 1024, minimumMB = 512, maximumMB = 4096, buffer = 15 }));
        Assert.Contains("-DynamicMemoryEnabled $false -StartupBytes 1024MB", staticText); Assert.DoesNotContain("-MinimumBytes", staticText);
    }

    [Fact] public void New_disk_preview_uses_canonical_numeric_bytes_and_dynamic_flag()
    {
        var text = PreviewBuilder.Build(OperationId.CreateAndAttachVmDisk, Id, Args(new { path = @"C:\Lab\new.vhdx", sizeGB = 2.5, dynamic = true }));
        Assert.Contains("-SizeBytes ([uint64][Math]::Round(2.5 * 1GB)) -Dynamic", text); Assert.Contains("Add-VMHardDiskDrive -VM $vm -Path 'C:\\Lab\\new.vhdx'", text);
        var fixedText = PreviewBuilder.Build(OperationId.CreateAndAttachVmDisk, Id, Args(new { path = @"C:\Lab\fixed.vhdx", sizeGB = 4, dynamic = false })); Assert.Contains("-SizeBytes ([uint64][Math]::Round(4 * 1GB)) -Fixed", fixedText); Assert.DoesNotContain("-Dynamic", fixedText);
    }

    [Fact] public void Switch_previews_distinguish_external_private_and_checks_names()
    {
        var ext = PreviewBuilder.Build(OperationId.CreateSwitch, null, Args(new { name = "Lab's", switchType = "External", netAdapterName = "Ethernet 2", allowManagementOS = false }));
        Assert.Equal("New-VMSwitch -Name 'Lab''s' -NetAdapterName 'Ethernet 2' -AllowManagementOS $false", ext);
        var priv = PreviewBuilder.Build(OperationId.CreateSwitch, null, Args(new { name = "Internal Lab", switchType = "Private" })); Assert.Equal("New-VMSwitch -Name 'Internal Lab' -SwitchType Private", priv);
        Assert.Equal("$vm = Get-VM -Id " + PreviewBuilder.PsQuote(Id) + "; Restore-VMSnapshot -VMSnapshot (Get-VMSnapshot -VM $vm | Where-Object Id -eq '00000000-0000-0000-0000-000000000001') -Confirm:$false", PreviewBuilder.Build(OperationId.RestoreCheckpoint, Id, Args(new { snapshotId = "00000000-0000-0000-0000-000000000001" })));
    }
}

