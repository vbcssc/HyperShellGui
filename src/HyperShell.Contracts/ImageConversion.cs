namespace HyperShell.Contracts;

/// <summary>OperationId.GetImageConverterStatus 的返回值：外部 qemu-img 引擎的可用性与支持的格式。host-level，不涉及任何虚拟机。</summary>
public sealed class ImageConverterStatus
{
    public string EngineName { get; set; } = "qemu-img";
    public bool Available { get; set; }
    public string EngineVersion { get; set; } = "";
    public string Message { get; set; } = "";
    public string[] SourceFormats { get; set; } = Array.Empty<string>();
    public string[] TargetFormats { get; set; } = Array.Empty<string>();
    public bool DeepVerificationAvailable { get; set; }
}

/// <summary>OperationId.InspectImageFile 的返回值：单个独立磁盘映像的只读元数据。</summary>
public sealed class ImageFileInfo
{
    public string Path { get; set; } = "";
    public bool Exists { get; set; }
    public string Format { get; set; } = "";
    public long VirtualSizeBytes { get; set; }
    public long ActualSizeBytes { get; set; }
    public bool HasBackingFile { get; set; }
    public bool Encrypted { get; set; }
    public bool Eligible { get; set; }
    public string Reason { get; set; } = "";
    public string EngineVersion { get; set; } = "";
}

/// <summary>OperationId.ConvertImageFile 的返回值：host-level 独立文件转换结果，不携带任何虚拟机标识。</summary>
public sealed class ImageConversionResult
{
    public string Message { get; set; } = "";
    public string SourcePath { get; set; } = "";
    public string DestinationPath { get; set; } = "";
    public string SourceFormat { get; set; } = "";
    public string TargetFormat { get; set; } = "";
    public long VirtualSizeBytes { get; set; }
    public long SourceActualBytes { get; set; }
    public long DestinationActualBytes { get; set; }
    public bool SourceRetained { get; set; }
    public bool DeepVerified { get; set; }
    public string EngineVersion { get; set; } = "";
}

/// <summary>独立磁盘映像转换的共享格式规则：受支持的源扩展名、六个规范目标格式、扩展名对应关系与 qemu-img 名称映射。</summary>
public static class ImageConversionFormats
{
    public const string Vhd = "vhd";
    public const string Vhdx = "vhdx";
    public const string Vdi = "vdi";
    public const string Vmdk = "vmdk";
    public const string Qcow2 = "qcow2";
    public const string Raw = "raw";

    /// <summary>targetFormat 只接受这六个小写规范值。</summary>
    public static readonly string[] TargetFormats = { Vhdx, Vhd, Vdi, Vmdk, Qcow2, Raw };

    /// <summary>sourcePath 允许的扩展名（大小写不敏感匹配）。</summary>
    public static readonly string[] SourceExtensions = { ".vhd", ".vhdx", ".vdi", ".vmdk", ".qcow2", ".raw", ".img" };

    public static bool IsTargetFormat(string? value) => value is not null && Array.IndexOf(TargetFormats, value) >= 0;

    /// <summary>destinationPath 的扩展名必须与 targetFormat 精确对应；只有 raw 同时接受 .raw 与 .img。</summary>
    public static bool TargetExtensionMatches(string? targetFormat, string? destinationPath)
    {
        if (!IsTargetFormat(targetFormat) || string.IsNullOrWhiteSpace(destinationPath)) return false;
        var extension = System.IO.Path.GetExtension(destinationPath);
        if (string.IsNullOrEmpty(extension)) return false;
        if (targetFormat == Raw) return extension.Equals(".raw", StringComparison.OrdinalIgnoreCase) || extension.Equals(".img", StringComparison.OrdinalIgnoreCase);
        return extension.Equals("." + targetFormat, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>qemu-img 没有 vhd 这个名称，使用 vpc；其余五个规范值与 qemu-img 名称一致。</summary>
    public static string ToQemuFormat(string? targetFormat) => targetFormat == Vhd ? "vpc" : targetFormat ?? "";
}
