using System.Text.Json;

namespace HyperShell.Contracts;

public static class RequestValidator
{
    static readonly Dictionary<OperationId, string[]> AllowedKeys = new()
    {
        [OperationId.GetVmDetail] = Array.Empty<string>(), [OperationId.ListSnapshots] = Array.Empty<string>(),
        [OperationId.SetVmNotes] = new[] { "notes" }, [OperationId.RenameVm] = new[] { "name" },
        [OperationId.CreateVm] = new[] { "name", "path", "generation", "cpu", "memoryMB", "diskMode", "diskPath", "diskSizeGB", "switchName", "isoPath", "startAfterCreate" },
        [OperationId.SetVmCpu] = new[] { "count" },
        [OperationId.SetVmMemory] = new[] { "dynamic", "startupMB", "minimumMB", "maximumMB", "buffer" },
        [OperationId.AddVmNic] = new[] { "switchName" }, [OperationId.RemoveVmNic] = new[] { "adapterName" },
        [OperationId.ConnectVmNic] = new[] { "adapterName", "switchName" }, [OperationId.DisconnectVmNic] = new[] { "adapterName" },
        [OperationId.AddVmDisk] = new[] { "path" }, [OperationId.CreateAndAttachVmDisk] = new[] { "path", "sizeGB", "dynamic" },
        [OperationId.RemoveVmDisk] = new[] { "path" }, [OperationId.ReclaimVmDiskSpace] = new[] { "path" }, [OperationId.ConvertVmDisk] = new[] { "path", "destinationPath", "vhdType", "switchToConverted" }, [OperationId.GetDiskConversionRecovery] = Array.Empty<string>(), [OperationId.SetVmDvd] = new[] { "path" }, [OperationId.AddVmDvd] = new[] { "path" },
        [OperationId.RemoveVmDvd] = new[] { "controllerNumber", "controllerLocation" }, [OperationId.SetBootOrder] = new[] { "devices" },
        [OperationId.CreateCheckpoint] = new[] { "name" }, [OperationId.RestoreCheckpoint] = new[] { "snapshotId" },
        [OperationId.DeleteCheckpoint] = new[] { "snapshotId", "includeChildren" },
        [OperationId.SetHostPaths] = new[] { "vmPath", "vhdPath" }, [OperationId.SetEnhancedSessionMode] = new[] { "enabled" },
        [OperationId.CreateSwitch] = new[] { "name", "switchType", "netAdapterName", "allowManagementOS", "notes" },
        [OperationId.UpdateSwitch] = new[] { "switchName", "notes", "allowManagementOS", "netAdapterName" },
        [OperationId.DeleteSwitch] = new[] { "switchName" }, [OperationId.ExportVm] = new[] { "destinationRoot" },
        [OperationId.ImportVm] = new[] { "sourceFolder", "newName", "destinationRoot" }, [OperationId.CloneVm] = new[] { "newName", "destinationRoot" },
        [OperationId.DeleteVm] = new[] { "deleteOwnedDisks", "confirmationName" },
        [OperationId.GetVmUsbForwarding] = Array.Empty<string>(), [OperationId.DisableVmUsbForwarding] = Array.Empty<string>(),
        [OperationId.EnableVmUsbForwarding] = new[] { "sshHost", "sshPort", "sshUser", "keyPath" }, [OperationId.AttachVmUsbDevice] = new[] { "busId" }, [OperationId.ReleaseVmUsbDevice] = new[] { "persistedGuid" },
        [OperationId.GetVmFileLocations] = Array.Empty<string>(), [OperationId.MoveVm] = new[] { "destinationPath" },
        [OperationId.GetImageConverterStatus] = Array.Empty<string>(), [OperationId.InspectImageFile] = new[] { "sourcePath" },
        [OperationId.ConvertImageFile] = new[] { "sourcePath", "destinationPath", "targetFormat", "verify" },
    };

    static readonly HashSet<OperationId> HostLevel = new()
    {
        OperationId.ListVms, OperationId.GetHostInfo, OperationId.GetMetrics, OperationId.ListSwitches,
        OperationId.CreateVm, OperationId.SetHostPaths, OperationId.SetEnhancedSessionMode,
        OperationId.CreateSwitch, OperationId.UpdateSwitch, OperationId.DeleteSwitch, OperationId.ImportVm, OperationId.OpenConsole, OperationId.GetDiskConversionRecovery,
        OperationId.GetImageConverterStatus, OperationId.InspectImageFile, OperationId.ConvertImageFile,
    };

    public static bool TryValidate(RequestEnvelope request, out string error)
    {
        if (string.IsNullOrWhiteSpace(request.RequestId) || request.RequestId.Length > 80) { error = "请求 ID 无效"; return false; }
        if (request.ProtocolVersion != JsonDefaults.ProtocolVersion) { error = "协议版本不匹配"; return false; }
        if (!Enum.IsDefined(request.Operation)) { error = "未知操作"; return false; }
        var op = request.Operation;
        if (!HostLevel.Contains(op) && !Guid.TryParse(request.VmId, out _)) { error = "此操作需要有效的虚拟机 GUID"; return false; }
        var args = request.Arguments;
        if (args is not null)
        {
            var allowed = AllowedKeys.TryGetValue(op, out var declared) ? declared : Array.Empty<string>();
            var extra = args.Keys.FirstOrDefault(k => !allowed.Contains(k, StringComparer.Ordinal));
            if (extra is not null) { error = $"操作不接受参数 {extra}"; return false; }
        }
        return ValidateArguments(op, args, out error);
    }

    static bool Fail(out string error, string message) { error = message; return false; }
    static bool Name(IReadOnlyDictionary<string, JsonElement>? a, string key, out string error, int max = 100)
    { error = ""; return InputRules.IsSafeName(ArgReader.String(a, key), max) || Fail(out error, $"参数 {key} 必须是 1–{max} 个字符的名称，不含首尾空白或控制字符"); }
    static bool FileName(IReadOnlyDictionary<string, JsonElement>? a, string key, out string error, int max = 100)
    { error = ""; return InputRules.IsSafeFileName(ArgReader.String(a, key), max) || Fail(out error, $"参数 {key} 必须是可安全作为目录名的新名称（{max} 字符以内，不含路径分隔符、通配符、保留设备名或结尾句点）"); }
    static bool Path(IReadOnlyDictionary<string, JsonElement>? a, string key, out string error, params string[]? extensions)
    { error = ""; var p = ArgReader.String(a, key); if (!InputRules.IsLocalAbsolutePath(p)) return Fail(out error, $"参数 {key} 必须是本机绝对路径，不能是 UNC 或包含 .."); if (extensions is { Length: > 0 } && !extensions.Contains(System.IO.Path.GetExtension(p!), StringComparer.OrdinalIgnoreCase)) return Fail(out error, $"参数 {key} 的扩展名必须是 {string.Join(" 或 ", extensions)}"); return true; }
    static bool PositiveInt(IReadOnlyDictionary<string, JsonElement>? a, string key, int min, int max, out string error) { error = ""; var v = ArgReader.Int(a, key); return v is int n && n >= min && n <= max || Fail(out error, $"参数 {key} 必须在 {min}–{max} 之间"); }
    static bool PositiveLong(IReadOnlyDictionary<string, JsonElement>? a, string key, long min, long max, out string error) { error = ""; var v = ArgReader.Long(a, key); return v is long n && n >= min && n <= max || Fail(out error, $"参数 {key} 必须在 {min}–{max} 之间"); }

    static bool ValidateArguments(OperationId op, IReadOnlyDictionary<string, JsonElement>? a, out string error)
    {
        error = "";
        switch (op)
        {
            case OperationId.SetVmNotes: var notes = ArgReader.String(a, "notes"); if (notes is null || notes.Length > 20000 || notes.Contains('\0')) return Fail(out error, "备注不能为空引用、含空字节或超过 20000 字符"); return true;
            case OperationId.RenameVm: return Name(a, "name", out error);
            case OperationId.CreateCheckpoint: return Name(a, "name", out error);
            case OperationId.CloneVm: return FileName(a, "newName", out error) && Path(a, "destinationRoot", out error);
            case OperationId.ImportVm: return Path(a, "sourceFolder", out error) && FileName(a, "newName", out error) && Path(a, "destinationRoot", out error);
            case OperationId.ExportVm: return Path(a, "destinationRoot", out error);
            case OperationId.CreateVm:
                if (!FileName(a, "name", out error)) return false;
                var createPath = ArgReader.String(a, "path"); if (createPath is not null && !InputRules.IsLocalAbsolutePath(createPath)) return Fail(out error, "虚拟机存放路径无效");
                var gen = ArgReader.Int(a, "generation"); if (gen is not (1 or 2)) return Fail(out error, "代次必须为 1 或 2");
                if (!PositiveInt(a, "cpu", 1, 512, out error) || !PositiveLong(a, "memoryMB", 32, 8388608, out error)) return false;
                var dmode = ArgReader.String(a, "diskMode") ?? ""; if (!new[] { "newDynamic", "newFixed", "attach", "none" }.Contains(dmode)) return Fail(out error, "磁盘模式无效");
                if (dmode is "newDynamic" or "newFixed") { if (!Path(a, "diskPath", out error, ".vhdx", ".vhd")) return false; var gb = ArgReader.Double(a, "diskSizeGB"); if (gb is not > 0 and <= 65536) return Fail(out error, "磁盘大小必须大于 0 且不超过 65536 GB"); }
                if (dmode == "attach" && !Path(a, "diskPath", out error, ".vhdx", ".vhd")) return false;
                var sw = ArgReader.String(a, "switchName"); if (sw is not null && sw.Length > 0 && !InputRules.IsSafeName(sw, 128)) return Fail(out error, "交换机名称无效");
                var iso = ArgReader.String(a, "isoPath"); if (!string.IsNullOrEmpty(iso) && !InputRules.IsLocalAbsolutePath(iso)) return Fail(out error, "ISO 路径无效");
                return true;
            case OperationId.SetVmCpu: return PositiveInt(a, "count", 1, 512, out error);
            case OperationId.SetVmMemory:
                if (ArgReader.Bool(a, "dynamic") is null) return Fail(out error, "缺少 dynamic 参数");
                if (!PositiveLong(a, "minimumMB", 32, 8388608, out error) || !PositiveLong(a, "startupMB", 32, 8388608, out error) || !PositiveLong(a, "maximumMB", 32, 8388608, out error) || !PositiveInt(a, "buffer", 0, 10000, out error)) return false;
                if (!(ArgReader.Long(a, "minimumMB") <= ArgReader.Long(a, "startupMB") && ArgReader.Long(a, "startupMB") <= ArgReader.Long(a, "maximumMB"))) return Fail(out error, "内存必须满足 最小 ≤ 启动 ≤ 最大");
                return true;
            case OperationId.AddVmNic: var ns = ArgReader.String(a, "switchName"); return (ns is null || ns.Length == 0 || InputRules.IsSafeName(ns, 128)) || Fail(out error, "交换机名称无效");
            case OperationId.RemoveVmNic: case OperationId.DisconnectVmNic: return Name(a, "adapterName", out error, 256);
            case OperationId.ConnectVmNic: return Name(a, "adapterName", out error, 256) && Name(a, "switchName", out error, 128);
            case OperationId.AddVmDisk: return Path(a, "path", out error, ".vhdx", ".vhd");
            case OperationId.CreateAndAttachVmDisk:
                if (!Path(a, "path", out error, ".vhdx", ".vhd")) return false; var size = ArgReader.Double(a, "sizeGB"); if (size is not > 0 and <= 65536) return Fail(out error, "磁盘大小必须大于 0 且不超过 65536 GB"); if (ArgReader.Bool(a, "dynamic") is null) return Fail(out error, "缺少 dynamic 参数"); return true;
            case OperationId.RemoveVmDisk: return Path(a, "path", out error, ".vhdx", ".vhd");
            case OperationId.ReclaimVmDiskSpace: return Path(a, "path", out error, ".vhdx");
            case OperationId.ConvertVmDisk:
                if (!Path(a, "path", out error, ".vhd", ".vhdx") || !Path(a, "destinationPath", out error, ".vhd", ".vhdx")) return false;
                if (ArgReader.String(a, "vhdType") is not ("Dynamic" or "Fixed")) return Fail(out error, "参数 vhdType 必须是 Dynamic 或 Fixed");
                if (ArgReader.Bool(a, "switchToConverted") is null) return Fail(out error, "缺少 switchToConverted 参数");
                return true;
            case OperationId.SetVmDvd: case OperationId.AddVmDvd:
                var dvd = ArgReader.String(a, "path"); return (string.IsNullOrEmpty(dvd) || (InputRules.IsLocalAbsolutePath(dvd) && dvd!.EndsWith(".iso", StringComparison.OrdinalIgnoreCase))) || Fail(out error, "ISO 路径无效");
            case OperationId.RemoveVmDvd: return PositiveInt(a, "controllerNumber", 0, 63, out error) && PositiveInt(a, "controllerLocation", 0, 63, out error);
            case OperationId.SetBootOrder: var dev = ArgReader.StringArray(a, "devices"); return (dev is { Length: > 0 } && dev.Length <= 32 && dev.All(d => InputRules.IsSafeName(d, 256))) || Fail(out error, "启动设备列表无效");
            case OperationId.RestoreCheckpoint: case OperationId.DeleteCheckpoint:
                if (!Guid.TryParse(ArgReader.String(a, "snapshotId"), out _)) return Fail(out error, "检查点 ID 无效");
                if (op == OperationId.DeleteCheckpoint && ArgReader.Bool(a, "includeChildren") is null) return Fail(out error, "缺少 includeChildren 参数"); return true;
            case OperationId.SetHostPaths: return Path(a, "vmPath", out error) && Path(a, "vhdPath", out error);
            case OperationId.SetEnhancedSessionMode: return ArgReader.Bool(a, "enabled") is not null || Fail(out error, "缺少 enabled 参数");
            case OperationId.CreateSwitch:
                if (!Name(a, "name", out error, 128)) return false; var st = ArgReader.String(a, "switchType"); if (!new[] { "External", "Internal", "Private" }.Contains(st)) return Fail(out error, "交换机类型必须是 External、Internal 或 Private");
                var na = ArgReader.String(a, "netAdapterName"); if (st == "External" && !InputRules.IsSafeName(na, 256)) return Fail(out error, "外部交换机需要有效的物理网卡名称");
                var notes2 = ArgReader.String(a, "notes"); if (notes2 is { Length: > 1024 }) return Fail(out error, "交换机备注不能超过 1024 字符"); return true;
            case OperationId.UpdateSwitch:
                if (!Name(a, "switchName", out error, 128)) return false; var notes3 = ArgReader.String(a, "notes"); if (notes3 is { Length: > 1024 }) return Fail(out error, "交换机备注不能超过 1024 字符"); return true;
            case OperationId.DeleteSwitch: return Name(a, "switchName", out error, 128);
            case OperationId.DeleteVm: return (ArgReader.Bool(a, "deleteOwnedDisks") is not null && InputRules.IsSafeName(ArgReader.String(a, "confirmationName"), 100)) || Fail(out error, "删除虚拟机需要确认名称与 deleteOwnedDisks");
            case OperationId.EnableVmUsbForwarding:
                if (!InputRules.IsSshHost(ArgReader.String(a, "sshHost"))) return Fail(out error, "客户机地址必须是可用的 IPv4 地址");
                if (!PositiveInt(a, "sshPort", 1, 65535, out error)) return false;
                if (!InputRules.IsSshUser(ArgReader.String(a, "sshUser"))) return Fail(out error, "SSH 用户名格式无效");
                if (!InputRules.IsSshKeyPath(ArgReader.String(a, "keyPath"))) return Fail(out error, "SSH 私钥必须是本机绝对路径，且不含通配符或引号");
                return true;
            case OperationId.AttachVmUsbDevice: return InputRules.IsUsbBusId(ArgReader.String(a, "busId")) || Fail(out error, "USB 总线 ID 格式无效");
            case OperationId.ReleaseVmUsbDevice: return InputRules.IsUsbGuid(ArgReader.String(a, "persistedGuid")) || Fail(out error, "USB 持久化标识必须是 GUID");
            case OperationId.MoveVm: return InputRules.IsLocalDirectoryPath(ArgReader.String(a, "destinationPath")) || Fail(out error, "参数 destinationPath 必须是一个完整的本机目录路径，不能是 UNC、盘符根目录，也不能包含目录穿越、通配符或保留设备名");
            case OperationId.GetImageConverterStatus: return true;
            case OperationId.InspectImageFile: return Path(a, "sourcePath", out error, ImageConversionFormats.SourceExtensions);
            case OperationId.ConvertImageFile:
                if (!Path(a, "sourcePath", out error, ImageConversionFormats.SourceExtensions)) return false;
                var targetFormat = ArgReader.String(a, "targetFormat");
                if (!ImageConversionFormats.IsTargetFormat(targetFormat)) return Fail(out error, "参数 targetFormat 必须是 vhdx、vhd、vdi、vmdk、qcow2、raw 之一（只接受小写规范值）");
                if (!Path(a, "destinationPath", out error)) return false;
                if (!ImageConversionFormats.TargetExtensionMatches(targetFormat, ArgReader.String(a, "destinationPath"))) return Fail(out error, "参数 destinationPath 的扩展名必须与 targetFormat 精确对应：vhdx→.vhdx，vhd→.vhd，vdi→.vdi，vmdk→.vmdk，qcow2→.qcow2，raw→.raw 或 .img");
                if (ArgReader.Bool(a, "verify") is null) return Fail(out error, "缺少 verify 参数，或 verify 不是 JSON 布尔值 true/false");
                return true;
            default: return true;
        }
    }
}

