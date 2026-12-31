using System.Globalization;
using System.Text;

namespace HyperShell.Contracts;

public static class PreviewBuilder
{
    public static string PsQuote(string? value) => "'" + (value ?? "").Replace("'", "''") + "'";
    static string Vm(string? vmId) => "$vm = Get-VM -Id " + PsQuote(vmId);
    static string S(IReadOnlyDictionary<string, System.Text.Json.JsonElement>? a, string k) => PsQuote(ArgReader.String(a, k));
    static string I(IReadOnlyDictionary<string, System.Text.Json.JsonElement>? a, string k, int fallback = 0) => (ArgReader.Int(a, k) ?? fallback).ToString(CultureInfo.InvariantCulture);
    static string B(IReadOnlyDictionary<string, System.Text.Json.JsonElement>? a, string k) => ArgReader.Bool(a, k) == true ? "$true" : "$false";

    public static string Build(OperationId op, string? vmId, IReadOnlyDictionary<string, System.Text.Json.JsonElement>? a)
    {
        a ??= new Dictionary<string, System.Text.Json.JsonElement>();
        var stateDependent = op is not (OperationId.CreateVm or OperationId.SetHostPaths or OperationId.SetEnhancedSessionMode or OperationId.CreateSwitch or OperationId.UpdateSwitch or OperationId.DeleteSwitch or OperationId.ImportVm);
        var prefix = stateDependent ? Vm(vmId) + "; " : "";
        return op switch
        {
            OperationId.StartVm => prefix + "Start-VM -VM $vm",
            OperationId.ShutdownVm => prefix + "Stop-VM -VM $vm",
            OperationId.TurnOffVm => prefix + "Stop-VM -VM $vm -TurnOff -Force",
            OperationId.SuspendVm => prefix + "Suspend-VM -VM $vm",
            OperationId.ResumeVm => prefix + "Resume-VM -VM $vm",
            OperationId.ResetVm => prefix + "Restart-VM -VM $vm -Force",
            OperationId.SaveVm => prefix + "Save-VM -VM $vm",
            OperationId.DiscardSavedState => prefix + "Remove-VMSavedState -VMName $vm.Name",
            OperationId.SetVmNotes => prefix + "Set-VM -VM $vm -Notes " + S(a, "notes"),
            OperationId.RenameVm => prefix + "Rename-VM -VM $vm -NewName " + S(a, "name"),
            OperationId.SetVmCpu => prefix + "Set-VMProcessor -VM $vm -Count " + I(a, "count"),
            OperationId.SetVmMemory => prefix + $"Set-VMMemory -VM $vm -DynamicMemoryEnabled {B(a, "dynamic")} -StartupBytes {I(a, "startupMB")}MB" + (ArgReader.Bool(a, "dynamic") == true ? $" -MinimumBytes {I(a, "minimumMB")}MB -MaximumBytes {I(a, "maximumMB")}MB -Buffer {I(a, "buffer")}" : ""),
            OperationId.AddVmNic => prefix + "Add-VMNetworkAdapter -VM $vm" + (string.IsNullOrEmpty(ArgReader.String(a, "switchName")) ? "" : " -SwitchName " + S(a, "switchName")),
            OperationId.RemoveVmNic => prefix + "Get-VMNetworkAdapter -VMName $vm.Name -Name " + S(a, "adapterName") + " | Remove-VMNetworkAdapter",
            OperationId.ConnectVmNic => prefix + "Get-VMNetworkAdapter -VMName $vm.Name -Name " + S(a, "adapterName") + " | Connect-VMNetworkAdapter -SwitchName " + S(a, "switchName"),
            OperationId.DisconnectVmNic => prefix + "Get-VMNetworkAdapter -VMName $vm.Name -Name " + S(a, "adapterName") + " | Disconnect-VMNetworkAdapter",
            OperationId.AddVmDisk => prefix + "Add-VMHardDiskDrive -VM $vm -Path " + S(a, "path"),
            OperationId.CreateAndAttachVmDisk => prefix + $"New-VHD -Path {S(a, "path")} -SizeBytes ([uint64][Math]::Round({(ArgReader.Double(a, "sizeGB") ?? 0).ToString("0.################", CultureInfo.InvariantCulture)} * 1GB)){(ArgReader.Bool(a, "dynamic") == true ? " -Dynamic" : " -Fixed")}; Add-VMHardDiskDrive -VM $vm -Path {S(a, "path")}",
            OperationId.RemoveVmDisk => prefix + "Get-VMHardDiskDrive -VM $vm | Where-Object Path -eq " + S(a, "path") + " | Remove-VMHardDiskDrive",
            OperationId.SetVmDvd => prefix + "Set-VMDvdDrive -VM $vm -Path " + (string.IsNullOrEmpty(ArgReader.String(a, "path")) ? "$null" : S(a, "path")),
            OperationId.AddVmDvd => prefix + "Add-VMDvdDrive -VM $vm" + (string.IsNullOrEmpty(ArgReader.String(a, "path")) ? "" : " -Path " + S(a, "path")),
            OperationId.RemoveVmDvd => prefix + "Get-VMDvdDrive -VM $vm -ControllerNumber " + I(a, "controllerNumber") + " -ControllerLocation " + I(a, "controllerLocation") + " | Remove-VMDvdDrive",
            OperationId.SetBootOrder => prefix + "# 第 1 代使用 Set-VMBios -StartupOrder，第 2 代使用 Set-VMFirmware -BootOrder；顺序：" + string.Join(" → ", ArgReader.StringArray(a, "devices") ?? Array.Empty<string>()),
            OperationId.CreateCheckpoint => prefix + "Checkpoint-VM -VM $vm -SnapshotName " + S(a, "name"),
            OperationId.RestoreCheckpoint => prefix + "Restore-VMSnapshot -VMSnapshot (Get-VMSnapshot -VM $vm | Where-Object Id -eq " + S(a, "snapshotId") + ") -Confirm:$false",
            OperationId.DeleteCheckpoint => prefix + "Remove-VMSnapshot -VMSnapshot (Get-VMSnapshot -VM $vm | Where-Object Id -eq " + S(a, "snapshotId") + ")" + (ArgReader.Bool(a, "includeChildren") == true ? " -IncludeAllChildSnapshots" : "") + " -Confirm:$false",
            OperationId.CreateVm => $"New-VM -Name {S(a, "name")} -Generation {I(a, "generation")} -MemoryStartupBytes {I(a, "memoryMB")}MB" + (string.IsNullOrEmpty(ArgReader.String(a, "path")) ? "" : " -Path " + S(a, "path")),
            OperationId.SetHostPaths => $"Set-VMHost -VirtualMachinePath {S(a, "vmPath")} -VirtualHardDiskPath {S(a, "vhdPath")}",
            OperationId.SetEnhancedSessionMode => $"Set-VMHost -EnableEnhancedSessionMode {B(a, "enabled")}",
            OperationId.CreateSwitch => ArgReader.String(a, "switchType") == "External" ? $"New-VMSwitch -Name {S(a, "name")} -NetAdapterName {S(a, "netAdapterName")} -AllowManagementOS {B(a, "allowManagementOS")}" : $"New-VMSwitch -Name {S(a, "name")} -SwitchType {ArgReader.String(a, "switchType")}",
            OperationId.UpdateSwitch => $"Set-VMSwitch -Name {S(a, "switchName")}" + (a.ContainsKey("notes") ? " -Notes " + S(a, "notes") : "") + (a.ContainsKey("allowManagementOS") ? " -AllowManagementOS " + B(a, "allowManagementOS") : "") + (string.IsNullOrEmpty(ArgReader.String(a, "netAdapterName")) ? "" : " -NetAdapterName " + S(a, "netAdapterName")),
            OperationId.DeleteSwitch => $"Remove-VMSwitch -Name {S(a, "switchName")} -Force",
            OperationId.ExportVm => prefix + "Export-VM -VM $vm -Path " + S(a, "destinationRoot"),
            OperationId.ImportVm => $"Import-VM -Path {S(a, "sourceFolder")} -Copy -GenerateNewId -VirtualMachinePath {S(a, "destinationRoot")}",
            OperationId.CloneVm => prefix + $"Export-VM -VM $vm -Path <暂存目录>; Import-VM -Path <暂存的导出配置> -Copy -GenerateNewId -VirtualMachinePath {S(a, "destinationRoot")}",
            OperationId.DeleteVm => prefix + "Remove-VM -VM $vm -Force" + (ArgReader.Bool(a, "deleteOwnedDisks") == true ? "; # 随后仅删除经引用扫描确认独占的磁盘文件" : "  # 默认保留磁盘"),
            OperationId.MoveVm => prefix + "Move-VMStorage -VM $vm -DestinationStoragePath " + PsQuote(ArgReader.String(a, "destinationPath") ?? ""),
            OperationId.OpenConsole => "vmconnect.exe localhost " + PsQuote(ArgReader.String(a, "name")),
            _ => "# 只读操作：" + OperationCatalog.Get(op).Title,
        };
    }
}

