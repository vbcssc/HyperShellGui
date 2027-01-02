using System.Text.Json;
using System.Text.Json.Serialization;

namespace HyperShell.Contracts;

public enum RiskLevel { ReadOnly, Normal, Disruptive, Destructive }
public enum OpKind { Read, Write }

public enum OperationId
{
    ListVms, GetVmDetail, GetHostInfo, GetMetrics, ListSwitches, ListSnapshots,
    StartVm, ShutdownVm, TurnOffVm, SuspendVm, ResumeVm, ResetVm, SaveVm, DiscardSavedState,
    OpenConsole, SetVmNotes, RenameVm, CreateVm,
    SetVmCpu, SetVmMemory, AddVmNic, RemoveVmNic, ConnectVmNic, DisconnectVmNic,
    AddVmDisk, CreateAndAttachVmDisk, RemoveVmDisk, ReclaimVmDiskSpace, ConvertVmDisk, SetVmDvd, AddVmDvd, RemoveVmDvd, SetBootOrder,
    CreateCheckpoint, RestoreCheckpoint, DeleteCheckpoint,
    SetHostPaths, SetEnhancedSessionMode, CreateSwitch, UpdateSwitch, DeleteSwitch,
    ExportVm, ImportVm, CloneVm, DeleteVm,
    GetVmUsbForwarding, EnableVmUsbForwarding, DisableVmUsbForwarding, AttachVmUsbDevice, ReleaseVmUsbDevice,
    GetVmFileLocations, MoveVm, GetDiskConversionRecovery,
    GetImageConverterStatus, InspectImageFile, ConvertImageFile,
}

public sealed class RequestEnvelope
{
    public string RequestId { get; set; } = "";
    public string ProtocolVersion { get; set; } = JsonDefaults.ProtocolVersion;
    public OperationId Operation { get; set; }
    public string? VmId { get; set; }
    public Dictionary<string, JsonElement>? Arguments { get; set; }
}

public sealed class ResponseEnvelope
{
    public string RequestId { get; set; } = "";
    public bool Success { get; set; }
    public string? ErrorCode { get; set; }
    public string? ErrorMessage { get; set; }
    public string? TechnicalDetails { get; set; }
    public JsonElement? Data { get; set; }
    public bool OutcomeUnknown { get; set; }
}

public static class JsonDefaults
{
    public const string ProtocolVersion = "1.0";
    public static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        WriteIndented = false,
        Converters = { new JsonStringEnumConverter() },
    };
}

public sealed record OperationDescriptor(OperationId Id, string Title, OpKind Kind, RiskLevel Risk, string[] AllowedVmStates);

public static class OperationCatalog
{
    static readonly string[] None = Array.Empty<string>();
    static readonly string[] Off = { "Off" };
    static readonly string[] Running = { "Running" };
    static readonly string[] Paused = { "Paused" };
    static readonly string[] Saved = { "Saved", "SavedCritical" };
    static readonly string[] OffOrSaved = { "Off", "Saved", "SavedCritical" };
    static readonly string[] AnyState = Enum.GetNames<VmPowerState>();

    static string[] Flatten(object[] states) => states.SelectMany(x => x is string[] a ? a : new[] { x.ToString()! }).ToArray();
    static OperationDescriptor R(OperationId id, string title, params object[] states) => new(id, title, OpKind.Read, RiskLevel.ReadOnly, Flatten(states));
    static OperationDescriptor W(OperationId id, string title, RiskLevel risk, params object[] states) => new(id, title, OpKind.Write, risk, Flatten(states));

    static readonly Dictionary<OperationId, OperationDescriptor> Descriptors = new[]
    {
        R(OperationId.ListVms, "列出虚拟机"), R(OperationId.GetVmDetail, "读取虚拟机详情", AnyState), R(OperationId.GetHostInfo, "读取主机信息"),
        R(OperationId.GetMetrics, "读取实时指标"), R(OperationId.ListSwitches, "列出虚拟交换机"), R(OperationId.ListSnapshots, "列出检查点", AnyState),
        R(OperationId.OpenConsole, "在 UI 打开原生 VMConnect", AnyState),
        W(OperationId.StartVm, "启动", RiskLevel.Normal, Off, "Saved", "SavedCritical"),
        W(OperationId.ShutdownVm, "正常关机", RiskLevel.Normal, Running),
        W(OperationId.TurnOffVm, "强制断电", RiskLevel.Disruptive, Running, Paused, "PausedCritical"),
        W(OperationId.SuspendVm, "暂停", RiskLevel.Normal, Running),
        W(OperationId.ResumeVm, "继续", RiskLevel.Normal, Paused, "PausedCritical"),
        W(OperationId.ResetVm, "重启电源", RiskLevel.Disruptive, Running),
        W(OperationId.SaveVm, "保存状态", RiskLevel.Normal, Running, Paused),
        W(OperationId.DiscardSavedState, "丢弃已保存状态", RiskLevel.Disruptive, "Saved", "SavedCritical"),
        W(OperationId.SetVmNotes, "编辑备注", RiskLevel.Normal, AnyState),
        W(OperationId.RenameVm, "重命名虚拟机", RiskLevel.Disruptive, Off),
        W(OperationId.CreateVm, "新建空白虚拟机", RiskLevel.Normal),
        W(OperationId.SetVmCpu, "修改虚拟处理器", RiskLevel.Normal, Off),
        W(OperationId.SetVmMemory, "修改内存", RiskLevel.Normal, Off),
        W(OperationId.AddVmNic, "添加网络适配器", RiskLevel.Normal, Off),
        W(OperationId.RemoveVmNic, "移除网络适配器", RiskLevel.Disruptive, Off),
        W(OperationId.ConnectVmNic, "连接虚拟交换机", RiskLevel.Normal, Off),
        W(OperationId.DisconnectVmNic, "断开虚拟交换机", RiskLevel.Normal, Off),
        W(OperationId.AddVmDisk, "挂载已有磁盘", RiskLevel.Normal, Off),
        W(OperationId.CreateAndAttachVmDisk, "新建并挂载磁盘", RiskLevel.Normal, Off),
        W(OperationId.RemoveVmDisk, "移除磁盘挂载", RiskLevel.Disruptive, Off),
        W(OperationId.ReclaimVmDiskSpace, "回收磁盘空间", RiskLevel.Disruptive, Off),
        W(OperationId.ConvertVmDisk, "转换磁盘格式", RiskLevel.Disruptive, Off),
        W(OperationId.SetVmDvd, "挂载或更换 ISO", RiskLevel.Normal, Off),
        W(OperationId.AddVmDvd, "添加虚拟光驱", RiskLevel.Normal, Off),
        W(OperationId.RemoveVmDvd, "移除虚拟光驱", RiskLevel.Disruptive, Off),
        W(OperationId.SetBootOrder, "修改启动顺序", RiskLevel.Disruptive, Off),
        W(OperationId.CreateCheckpoint, "创建检查点", RiskLevel.Normal, Running, Paused, Off),
        W(OperationId.RestoreCheckpoint, "恢复检查点", RiskLevel.Disruptive, Off, Running, Paused, "Saved"),
        W(OperationId.DeleteCheckpoint, "删除检查点", RiskLevel.Disruptive, Off, Running, Paused, "Saved"),
        W(OperationId.SetHostPaths, "修改默认路径", RiskLevel.Disruptive),
        W(OperationId.SetEnhancedSessionMode, "修改增强会话模式", RiskLevel.Disruptive),
        W(OperationId.CreateSwitch, "创建虚拟交换机", RiskLevel.Normal),
        W(OperationId.UpdateSwitch, "编辑虚拟交换机", RiskLevel.Normal),
        W(OperationId.DeleteSwitch, "删除虚拟交换机", RiskLevel.Destructive),
        W(OperationId.ExportVm, "导出虚拟机", RiskLevel.Normal, Off),
        W(OperationId.ImportVm, "导入为新虚拟机", RiskLevel.Normal),
        W(OperationId.CloneVm, "完整克隆虚拟机", RiskLevel.Normal, Off),
        W(OperationId.DeleteVm, "删除虚拟机", RiskLevel.Destructive, Off),
        R(OperationId.GetVmUsbForwarding, "读取虚拟机 USB 转发状态", AnyState),
        W(OperationId.EnableVmUsbForwarding, "为虚拟机启用 USB 转发", RiskLevel.Normal, Running),
        W(OperationId.DisableVmUsbForwarding, "停用虚拟机 USB 转发", RiskLevel.Normal, AnyState),
        W(OperationId.AttachVmUsbDevice, "转发 USB 设备到虚拟机", RiskLevel.Disruptive, Running),
        W(OperationId.ReleaseVmUsbDevice, "停止转发 USB 设备", RiskLevel.Disruptive, AnyState),
        R(OperationId.GetVmFileLocations, "读取虚拟机文件位置", AnyState),
        R(OperationId.GetDiskConversionRecovery, "读取磁盘转换恢复状态"),
        W(OperationId.MoveVm, "移动虚拟机文件", RiskLevel.Disruptive, Off),
        R(OperationId.GetImageConverterStatus, "读取映像转换引擎状态"),
        R(OperationId.InspectImageFile, "检测独立磁盘映像"),
        W(OperationId.ConvertImageFile, "转换独立磁盘映像", RiskLevel.Normal),
    }.ToDictionary(d => d.Id);

    public static OperationDescriptor Get(OperationId id) => Descriptors.TryGetValue(id, out var d) ? d : throw new ArgumentOutOfRangeException(nameof(id));
    public static IReadOnlyDictionary<OperationId, OperationDescriptor> All => Descriptors;
}

public static class ArgReader
{
    public static string? String(IReadOnlyDictionary<string, JsonElement>? args, string key)
    {
        if (args is null || !args.TryGetValue(key, out var e) || e.ValueKind != JsonValueKind.String) return null;
        return e.GetString();
    }
    public static int? Int(IReadOnlyDictionary<string, JsonElement>? args, string key)
    {
        if (args is null || !args.TryGetValue(key, out var e)) return null;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt32(out var i)) return i;
        return null;
    }
    public static long? Long(IReadOnlyDictionary<string, JsonElement>? args, string key)
    {
        if (args is null || !args.TryGetValue(key, out var e)) return null;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetInt64(out var i)) return i;
        return null;
    }
    public static double? Double(IReadOnlyDictionary<string, JsonElement>? args, string key)
    {
        if (args is null || !args.TryGetValue(key, out var e)) return null;
        if (e.ValueKind == JsonValueKind.Number && e.TryGetDouble(out var d)) return d;
        return null;
    }
    public static bool? Bool(IReadOnlyDictionary<string, JsonElement>? args, string key)
    {
        if (args is null || !args.TryGetValue(key, out var e)) return null;
        if (e.ValueKind is JsonValueKind.True or JsonValueKind.False) return e.GetBoolean();
        return null;
    }
    public static string[]? StringArray(IReadOnlyDictionary<string, JsonElement>? args, string key)
    {
        if (args is null || !args.TryGetValue(key, out var e) || e.ValueKind != JsonValueKind.Array) return null;
        return e.EnumerateArray().Where(x => x.ValueKind == JsonValueKind.String).Select(x => x.GetString() ?? "").ToArray();
    }
}

public static class InputRules
{
    public static bool IsSafeName(string? s, int max = 100)
    {
        if (string.IsNullOrWhiteSpace(s) || s.Length > max) return false;
        if (s.Any(c => char.IsControl(c))) return false;
        return s.Trim().Length == s.Length;
    }
    public static bool IsLocalAbsolutePath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.IndexOf('\0') >= 0 || path.Any(c => char.IsControl(c))) return false;
        if (path.StartsWith(@"\\", StringComparison.Ordinal) || path.StartsWith("//", StringComparison.Ordinal)) return false;
        if (!System.Text.RegularExpressions.Regex.IsMatch(path, @"^[A-Za-z]:[\\/]")) return false;
        if (path.Split('\\', '/').Any(seg => seg == "..")) return false;
        try { return Path.IsPathFullyQualified(path) && Path.GetFullPath(path).StartsWith(path[..2], StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }
    static readonly char[] InvalidNameChars = { '<', '>', ':', '"', '/', '\\', '|', '?', '*' };
    static readonly HashSet<string> ReservedDeviceNames = new(StringComparer.OrdinalIgnoreCase) { "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9", "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9" };
    public static bool IsUsbBusId(string? s) => !string.IsNullOrEmpty(s) && s.Length <= 30 && System.Text.RegularExpressions.Regex.IsMatch(s, @"^[0-9]{1,3}-[0-9]{1,3}(\.[0-9]{1,2}){0,3}$");
    public static bool IsUsbGuid(string? s) => Guid.TryParseExact(s, "D", out _);
    public static bool IsSshHost(string? s)
    {
        if (string.IsNullOrEmpty(s) || s.Length > 15 || !System.Net.IPAddress.TryParse(s, out var ip) || ip.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork) return false;
        if (!System.Text.RegularExpressions.Regex.IsMatch(s, @"^(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])(?:\.(?:25[0-5]|2[0-4][0-9]|1?[0-9]?[0-9])){3}$")) return false;
        var b = ip.GetAddressBytes(); return b[0] != 0 && b[0] != 127 && b[0] < 224 && !(b[0] == 255 && b[1] == 255 && b[2] == 255 && b[3] == 255);
    }
    public static bool IsSshUser(string? s) => !string.IsNullOrEmpty(s) && s.Length <= 32 && System.Text.RegularExpressions.Regex.IsMatch(s, @"^[a-z_][a-z0-9_-]*$");
    public static bool IsSshKeyPath(string? s) => IsLocalAbsolutePath(s) && s!.Length <= 260 && s.IndexOfAny(new[] { '"', '*', '?', '<', '>', '|' }) < 0 && !s.EndsWith('\\') && !s.EndsWith('/');
    public static bool IsSafeFileName(string? s, int max = 100)
    {
        if (!IsSafeName(s, max)) return false;
        if (s!.EndsWith('.') || s.IndexOfAny(InvalidNameChars) >= 0) return false;
        return !ReservedDeviceNames.Contains(s.Split('.')[0].TrimEnd());
    }
    public static bool IsLocalDirectoryPath(string? path)
    {
        if (!IsLocalAbsolutePath(path)) return false;
        var trimmed = path!.TrimEnd('\\', '/');
        if (trimmed.Length <= 2) return false;
        var root = Path.GetPathRoot(path)?.TrimEnd('\\', '/');
        if (string.IsNullOrEmpty(root) || string.Equals(trimmed, root, StringComparison.OrdinalIgnoreCase)) return false;
        var body = trimmed[2..].Trim('\\', '/');
        if (body.Length == 0) return false;
        return body.Split(new[] { '\\', '/' }, StringSplitOptions.RemoveEmptyEntries).All(segment => IsSafeFileName(segment));
    }
}

