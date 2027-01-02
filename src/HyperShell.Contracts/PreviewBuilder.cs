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
        var stateDependent = op is not (OperationId.CreateVm or OperationId.SetHostPaths or OperationId.SetEnhancedSessionMode or OperationId.CreateSwitch or OperationId.UpdateSwitch or OperationId.DeleteSwitch or OperationId.ImportVm or OperationId.GetImageConverterStatus or OperationId.InspectImageFile or OperationId.ConvertImageFile);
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
            OperationId.ReclaimVmDiskSpace => prefix + "Mount-VHD -Path " + S(a, "path") + " -ReadOnly; Optimize-VHD -Path " + S(a, "path") + " -Mode Full; Dismount-VHD -Path " + S(a, "path"),
            OperationId.ConvertVmDisk => prefix + "# 先记录原盘控制器位置并解除挂载；保留源盘，不使用删除源参数\nConvert-VHD -Path " + S(a, "path") + " -DestinationPath " + S(a, "destinationPath") + " -VHDType " + (ArgReader.String(a, "vhdType") == "Fixed" ? "Fixed" : "Dynamic") + "; # 校验新盘后挂回原控制器位置或恢复原盘",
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
            OperationId.GetImageConverterStatus => "# 只读预览：读取映像转换引擎状态（校验引擎文件哈希并运行 qemu-img --version），不修改任何文件，不调用 Hyper-V，不接触任何虚拟机",
            OperationId.InspectImageFile => "# 只读预览：检测独立磁盘映像 " + PsQuote(ArgReader.String(a, "sourcePath")) + "（qemu-img info --output=json），只读取元数据，不修改文件，不调用 Hyper-V，不接触任何虚拟机",
            OperationId.ConvertImageFile => ImageConvertPreview(a),
            _ => "# 只读操作：" + OperationCatalog.Get(op).Title,
        };
    }

    // host-level 独立文件转换预览：只描述外部 qemu-img 引擎的步骤，不涉及任何虚拟机。
    static string ImageConvertPreview(IReadOnlyDictionary<string, System.Text.Json.JsonElement>? a)
    {
        var targetFormat = ArgReader.String(a, "targetFormat") ?? "";
        var qemuTarget = ImageConversionFormats.ToQemuFormat(targetFormat);
        var source = PsQuote(ArgReader.String(a, "sourcePath"));
        var destination = PsQuote(ArgReader.String(a, "destinationPath"));
        var sb = new StringBuilder();
        sb.Append("# 只读预览：先校验引擎哈希并检测源格式，再使用 qemu-img 的固定参数把独立映像转换为 target ").Append(targetFormat).Append("（qemu-img 名称 ").Append(qemuTarget).AppendLine("）；不传递用户自定义引擎选项");
        sb.Append("qemu-img info --output=json ").Append(source).AppendLine("  # 只读检测实际源格式、虚拟容量、父盘与加密属性");
        sb.Append("qemu-img convert -f <检测到的源格式> -O ").Append(PsQuote(qemuTarget)).Append(' ').Append(source).AppendLine(" <目标同目录的 .hsg-img-GUID.partial 暂存文件>");
        sb.Append("# 源文件保留且保持不变；不调用 Hyper-V，不修改任何虚拟机；暂存与最终路径固定，不覆盖已有目标");
        if (ArgReader.Bool(a, "verify") == true) {
            sb.Append("qemu-img compare -f <检测到的源格式> -F ").Append(PsQuote(qemuTarget)).Append(' ').Append(source).AppendLine(" <同一暂存文件>  # verify=true：用 qemu-img compare 对源与暂存做完整内容比较");
            sb.Append("# compare 返回 0 后，才把暂存文件以不覆盖方式重命名为 ").Append(destination);
        } else sb.Append("# verify=false：跳过完整内容比较，只确认 convert 成功、暂存为普通文件并记录实际大小；之后不覆盖地重命名为 ").Append(destination).Append("；未进行完整内容比较");
        return sb.ToString();
    }
}

