using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using HyperShell.Contracts;

namespace HyperShell.Images;

/// <summary>外部引擎进程执行器抽象，用于把 qemu-img 的启动从引擎逻辑中隔离出来（单元测试注入假实现）。</summary>
public interface IImageProcessRunner
{
    Task<ImageProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct);
}

public sealed record ImageProcessResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut);

/// <summary>错误码常量。调用方按 Code 分支，Message 始终是可直接展示的中文说明。</summary>
public static class ImageEngineCodes
{
    public const string EngineUnavailable = "IMAGE_ENGINE_UNAVAILABLE";
    public const string EngineUntrusted = "IMAGE_ENGINE_UNTRUSTED";
    public const string InvalidSource = "IMAGE_INVALID_SOURCE";
    public const string InvalidDestination = "IMAGE_INVALID_DESTINATION";
    public const string InvalidTargetFormat = "IMAGE_INVALID_TARGET_FORMAT";
    public const string DestinationExists = "IMAGE_DESTINATION_EXISTS";
    public const string LockedOrUnreadable = "IMAGE_LOCKED_OR_UNREADABLE";
    public const string HasBacking = "IMAGE_HAS_BACKING";
    public const string Encrypted = "IMAGE_ENCRYPTED";
    public const string Unsupported = "IMAGE_UNSUPPORTED";
    public const string InsufficientSpace = "IMAGE_INSUFFICIENT_SPACE";
    public const string ConversionTimeout = "IMAGE_CONVERSION_TIMEOUT";
    public const string ConversionFailed = "IMAGE_CONVERSION_FAILED";
    public const string VerifyFailed = "IMAGE_VERIFY_FAILED";
    public const string FinalizeFailed = "IMAGE_FINALIZE_FAILED";
}

public sealed class ImageEngineException : Exception
{
    public string Code { get; }
    public ImageEngineException(string code, string message) : base(message) { Code = code ?? ""; }
    public ImageEngineException(string code, string message, Exception inner) : base(message, inner) { Code = code ?? ""; }
}

/// <summary>
/// 独立磁盘映像转换引擎（外部引擎固定为 qemu-img）。
/// 只读写“独立映射源文件”和新的目标文件：不修改虚拟机配置、不把磁盘注册到任何虚拟机、不删除或移动源文件。
/// </summary>
public sealed class QemuImageEngine
{
    public const string EngineName = "qemu-img";

    /// <summary>canonical 格式顺序：vhd、vhdx、vdi、vmdk、qcow2、raw。</summary>
    static readonly string[] CanonicalFormats = { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw" };
    static readonly string[] SourceExtensions = { ".vhd", ".vhdx", ".vdi", ".vmdk", ".qcow2", ".raw", ".img" };

    static readonly TimeSpan VersionTimeout = TimeSpan.FromSeconds(20);
    static readonly TimeSpan InspectTimeout = TimeSpan.FromMinutes(5);
    static readonly TimeSpan ConvertTimeout = TimeSpan.FromHours(6);
    static readonly TimeSpan VerifyTimeout = TimeSpan.FromHours(6);

    static readonly Regex VersionPattern = new(@"\d+(?:\.\d+)+[A-Za-z0-9.\-+]*", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    readonly string _enginePath;
    readonly string? _expectedSha256;
    readonly IImageProcessRunner _runner;

    public QemuImageEngine(string enginePath, string? expectedSha256 = null, IImageProcessRunner? runner = null)
    {
        _enginePath = enginePath ?? "";
        _expectedSha256 = string.IsNullOrWhiteSpace(expectedSha256) ? null : expectedSha256!.Trim();
        _runner = runner ?? new ProcessImageProcessRunner();
    }

    // ---------------------------------------------------------------- status

    /// <summary>探测引擎是否可信可用。普通不可用（未找到、版本探测失败、校验失败）一律返回 Available=false 的状态，不抛异常。</summary>
    public async Task<ImageConverterStatus> GetStatusAsync(CancellationToken ct = default)
    {
        var status = new ImageConverterStatus
        {
            EngineName = EngineName,
            Available = false,
            EngineVersion = "",
            Message = "",
            SourceFormats = Array.Empty<string>(),
            TargetFormats = Array.Empty<string>(),
            DeepVerificationAvailable = false,
        };

        var trust = CheckEngineTrust();
        if (trust is not null) { status.Message = trust.Value.Message; return status; }

        ImageProcessResult probe;
        try { probe = await _runner.RunAsync(ResolveEnginePath(), new[] { "--version" }, VersionTimeout, ct).ConfigureAwait(false); }
        catch (Exception ex)
        {
            status.Message = "qemu-img 引擎不可用：无法启动 " + _enginePath + "（" + ex.GetType().Name + "：" + ex.Message + "）。";
            return status;
        }

        if (probe.TimedOut)
        {
            status.Message = "qemu-img 引擎不可用：执行 --version 超时，未获得版本信息。";
            return status;
        }

        var version = ParseVersion(probe.StandardOutput);
        if (probe.ExitCode != 0 || version.Length == 0)
        {
            var reason = probe.ExitCode != 0 ? "退出码 " + probe.ExitCode : "没有输出版本信息";
            var detail = Shorten(probe.StandardError + " " + probe.StandardOutput);
            status.Message = "qemu-img 引擎不可用：--version 探测失败（" + reason + "）" + (detail.Length > 0 ? "：" + detail : "。");
            return status;
        }

        status.Available = true;
        status.EngineVersion = version;
        status.SourceFormats = CanonicalFormats.ToArray();
        status.TargetFormats = CanonicalFormats.ToArray();
        status.DeepVerificationAvailable = true;
        status.Message = "qemu-img 引擎可用（版本 " + version + "）：支持 vhd、vhdx、vdi、vmdk、qcow2、raw 之间的独立磁盘映像转换，并可用 compare 做完整内容比较。转换只读取独立映射源文件并写出新文件，不修改虚拟机配置，不删除源文件。";
        return status;
    }

    string ResolveEnginePath()
    {
        try { return Path.GetFullPath(_enginePath); } catch { return _enginePath; }
    }

    /// <summary>可信性检查：引擎文件必须是存在的普通文件；期望哈希非空时 SHA256 必须一致。返回 null 表示可信。</summary>
    (string Code, string Message)? CheckEngineTrust()
    {
        if (string.IsNullOrWhiteSpace(_enginePath)) return (ImageEngineCodes.EngineUnavailable, "未配置 qemu-img 引擎路径，独立磁盘映像转换不可用。请安装 qemu-img 或指定引擎文件路径。");
        var full = ResolveEnginePath();
        if (!File.Exists(full) || Directory.Exists(full)) return (ImageEngineCodes.EngineUnavailable, "未找到 qemu-img 引擎文件：" + _enginePath + "。请安装 qemu-img，或把引擎路径配置为实际存在的 qemu-img 可执行文件。");
        try
        {
            var attributes = File.GetAttributes(full);
            if ((attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) != 0) return (ImageEngineCodes.EngineUnavailable, "qemu-img 引擎路径不是普通文件（目录、符号链接或联接点）：" + _enginePath + "。");
        }
        catch (Exception ex)
        {
            return (ImageEngineCodes.EngineUnavailable, "无法读取 qemu-img 引擎文件属性：" + _enginePath + "（" + ex.Message + "）。");
        }
        if (_expectedSha256 is null) return null;
        string actual;
        try { actual = ComputeSha256(full); }
        catch (Exception ex) { return (ImageEngineCodes.EngineUntrusted, "qemu-img 引擎校验失败：无法计算 " + _enginePath + " 的 SHA256（" + ex.Message + "），已拒绝启动任何引擎进程。"); }
        if (!string.Equals(actual, _expectedSha256, StringComparison.OrdinalIgnoreCase))
            return (ImageEngineCodes.EngineUntrusted, "qemu-img 引擎校验失败：" + _enginePath + " 的 SHA256 为 " + actual + "，与预期 " + _expectedSha256 + " 不一致，已拒绝启动任何引擎进程。");
        return null;
    }

    static string ComputeSha256(string path)
    {
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16, FileOptions.SequentialScan);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    static string ParseVersion(string? stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return "";
        var firstLine = stdout!.Split('\n').Select(line => line.Trim()).FirstOrDefault(line => line.Length > 0) ?? "";
        if (firstLine.Length == 0) return "";
        var match = VersionPattern.Match(firstLine);
        return match.Success ? match.Value : firstLine;
    }

    // ---------------------------------------------------------------- inspect

    /// <summary>只读地检查一个独立映像。已识别但不可转换的映像不抛异常，而是返回 Eligible=false 与中文原因。</summary>
    public async Task<ImageFileInfo> InspectAsync(string sourcePath, CancellationToken ct = default)
    {
        var fullSource = ValidateSourcePath(sourcePath);
        var status = await RequireEngineAsync(ct).ConfigureAwait(false);
        return await InspectCoreAsync(status, fullSource, ct).ConfigureAwait(false);
    }

    async Task<ImageConverterStatus> RequireEngineAsync(CancellationToken ct)
    {
        var status = await GetStatusAsync(ct).ConfigureAwait(false);
        if (status.Available) return status;
        var trust = CheckEngineTrust();
        throw new ImageEngineException(trust?.Code ?? ImageEngineCodes.EngineUnavailable, trust?.Message ?? status.Message);
    }

    static string ValidateSourcePath(string sourcePath)
    {
        if (!InputRules.IsLocalAbsolutePath(sourcePath)) throw new ImageEngineException(ImageEngineCodes.InvalidSource, "源映像路径必须是本机绝对路径（不接受 UNC、相对路径或包含 .. 的路径）：" + (sourcePath ?? ""));
        var full = Path.GetFullPath(sourcePath);
        if (!SourceExtensions.Contains(Path.GetExtension(full), StringComparer.OrdinalIgnoreCase)) throw new ImageEngineException(ImageEngineCodes.InvalidSource, "源映像扩展名不受支持：" + full + "。只接受 " + string.Join("、", SourceExtensions) + "。");
        if (Directory.Exists(full)) throw new ImageEngineException(ImageEngineCodes.InvalidSource, "源映像路径是目录而不是文件：" + full);
        if (!File.Exists(full)) throw new ImageEngineException(ImageEngineCodes.InvalidSource, "源映像文件不存在：" + full);
        FileAttributes attributes;
        try { attributes = File.GetAttributes(full); }
        catch (Exception ex) { throw new ImageEngineException(ImageEngineCodes.InvalidSource, "无法读取源映像文件属性：" + full + "（" + ex.Message + "）。"); }
        if ((attributes & FileAttributes.Directory) != 0) throw new ImageEngineException(ImageEngineCodes.InvalidSource, "源映像路径是目录而不是文件：" + full);
        if ((attributes & FileAttributes.ReparsePoint) != 0) throw new ImageEngineException(ImageEngineCodes.InvalidSource, "源映像文件是重解析点（符号链接、联接点或挂载点），拒绝对其做转换：" + full);
        return full;
    }

    async Task<ImageFileInfo> InspectCoreAsync(ImageConverterStatus status, string fullSource, CancellationToken ct)
    {
        var probe = await _runner.RunAsync(ResolveEnginePath(), new[] { "info", "--output=json", fullSource }, InspectTimeout, ct).ConfigureAwait(false);
        if (probe.TimedOut) throw new ImageEngineException(ImageEngineCodes.LockedOrUnreadable, "读取映像信息超时：qemu-img info 没有在限定时间内返回，映像可能被占用或磁盘响应过慢：" + fullSource);
        if (probe.ExitCode != 0) throw new ImageEngineException(ImageEngineCodes.LockedOrUnreadable, "无法读取源映像信息（qemu-img info 退出码 " + probe.ExitCode + "），映像可能被占用、损坏或无读取权限：" + fullSource + "。" + Detail(probe));
        if (!TryParseInfo(probe.StandardOutput, out var parsed, out var parseError)) throw new ImageEngineException(ImageEngineCodes.LockedOrUnreadable, "无法解析 qemu-img info 的输出（" + parseError + "）：" + fullSource + "。" + Detail(probe));
        long actualSize;
        try { actualSize = new FileInfo(fullSource).Length; }
        catch (Exception ex) { throw new ImageEngineException(ImageEngineCodes.InvalidSource, "无法读取源映像文件大小：" + fullSource + "（" + ex.Message + "）。"); }

        var info = new ImageFileInfo
        {
            Path = fullSource,
            Exists = true,
            Format = parsed.Format,
            VirtualSizeBytes = parsed.VirtualSizeBytes,
            ActualSizeBytes = actualSize,
            HasBackingFile = parsed.HasBackingFile,
            Encrypted = parsed.Encrypted,
            EngineVersion = status.EngineVersion,
        };
        Classify(info);
        return info;
    }

    static void Classify(ImageFileInfo info)
    {
        if (!IsCanonical(info.Format)) { info.Eligible = false; info.Reason = "不支持的磁盘格式：" + info.Format + "。独立映像转换只支持 vhd、vhdx、vdi、vmdk、qcow2、raw 之间互转。"; return; }
        var expected = Path.GetExtension(info.Path).ToLowerInvariant() switch { ".vhd" => "vhd", ".vhdx" => "vhdx", ".vdi" => "vdi", ".vmdk" => "vmdk", ".qcow2" => "qcow2", ".raw" or ".img" => "raw", _ => "" };
        if (expected.Length > 0 && info.Format != expected) { info.Eligible = false; info.Reason = "检测到的实际格式 " + info.Format + " 与文件扩展名 " + Path.GetExtension(info.Path) + " 不一致；文件可能已损坏、改名，或不是受支持的独立磁盘映像。请先确认真实格式；只有明确是原始映像时才使用 .raw/.img 扩展名。"; return; }
        if (info.HasBackingFile) { info.Eligible = false; info.Reason = "该映像依赖父盘（backing/parent 文件），属于差分磁盘，需要先合并父盘得到独立映像才能转换。"; return; }
        if (info.Encrypted) { info.Eligible = false; info.Reason = "该映像已加密，需要先自行解密成未加密映像再转换；本工具不会请求或保存密码。"; return; }
        if (info.VirtualSizeBytes <= 0) { info.Eligible = false; info.Reason = "该映像的虚拟容量无效（" + info.VirtualSizeBytes + " 字节），无法转换。"; return; }
        info.Eligible = true;
        info.Reason = "";
    }

    static (string Code, string Message) ExplainIneligible(ImageFileInfo info)
    {
        if (!IsCanonical(info.Format)) return (ImageEngineCodes.Unsupported, info.Reason);
        if (info.HasBackingFile) return (ImageEngineCodes.HasBacking, info.Reason);
        if (info.Encrypted) return (ImageEngineCodes.Encrypted, info.Reason);
        return (ImageEngineCodes.InvalidSource, info.Reason);
    }

    static bool IsCanonical(string format) => Array.IndexOf(CanonicalFormats, format) >= 0;

    readonly record struct ParsedInfo(string Format, long VirtualSizeBytes, bool HasBackingFile, bool Encrypted);

    static bool TryParseInfo(string json, out ParsedInfo parsed, out string error)
    {
        parsed = default;
        error = "";
        if (string.IsNullOrWhiteSpace(json)) { error = "输出为空"; return false; }
        JsonDocument document;
        try { document = JsonDocument.Parse(json); }
        catch (JsonException ex) { error = "JSON 格式错误：" + ex.Message; return false; }
        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object) { error = "顶层不是 JSON 对象"; return false; }
            if (!root.TryGetProperty("format", out var formatElement) || formatElement.ValueKind != JsonValueKind.String) { error = "缺少 format 字段"; return false; }
            var rawFormat = (formatElement.GetString() ?? "").Trim();
            if (rawFormat.Length == 0) { error = "format 字段为空"; return false; }
            long virtualSize = 0;
            if (root.TryGetProperty("virtual-size", out var sizeElement) && sizeElement.ValueKind == JsonValueKind.Number && sizeElement.TryGetInt64(out var size)) virtualSize = size;
            var backing = ReadString(root, "backing-filename");
            var parent = "";
            var encrypted = false;
            if (root.TryGetProperty("format-specific", out var specific) && specific.ValueKind == JsonValueKind.Object && specific.TryGetProperty("data", out var data) && data.ValueKind == JsonValueKind.Object)
            {
                parent = ReadString(data, "parent-filename");
                encrypted = ReadBool(data, "encrypted");
            }
            if (!encrypted) encrypted = ReadBool(root, "encrypted");
            parsed = new ParsedInfo(MapFormat(rawFormat), virtualSize, backing.Length > 0 || parent.Length > 0, encrypted);
            return true;
        }
    }

    static string ReadString(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String) return "";
        return (value.GetString() ?? "").Trim();
    }

    static bool ReadBool(JsonElement element, string name)
    {
        if (!element.TryGetProperty(name, out var value)) return false;
        return value.ValueKind == JsonValueKind.True;
    }

    /// <summary>把 qemu 的格式名映射到 canonical 名：vpc→vhd，其余同名；未知格式原样保留。</summary>
    static string MapFormat(string qemuFormat)
    {
        var trimmed = qemuFormat.Trim();
        switch (trimmed.ToLowerInvariant())
        {
            case "vpc":
            case "vhd": return "vhd";
            case "vhdx": return "vhdx";
            case "vdi": return "vdi";
            case "vmdk": return "vmdk";
            case "qcow2": return "qcow2";
            case "raw": return "raw";
            default: return trimmed;
        }
    }

    static string ToQemuFormat(string canonicalFormat) => canonicalFormat == "vhd" ? "vpc" : canonicalFormat;

    // ---------------------------------------------------------------- convert

    /// <summary>
    /// 把一个独立映射源文件转换成另一个格式的新文件。
    /// 引擎只写同目录下的 .hsg-img-*.partial 暂存文件，核对（可选 compare）通过后才以不覆盖方式改名为目标文件；
    /// 任何失败都不删除暂存文件、都不创建目标文件。
    /// </summary>
    public async Task<ImageConversionResult> ConvertAsync(string sourcePath, string destinationPath, string targetFormat, bool verify, CancellationToken ct = default)
    {
        var status = await RequireEngineAsync(ct).ConfigureAwait(false);
        if (targetFormat is null || !IsCanonical(targetFormat)) throw new ImageEngineException(ImageEngineCodes.InvalidTargetFormat, "目标格式不受支持：" + (targetFormat ?? "") + "。目标格式必须是以下小写 canonical 名称之一：" + string.Join("、", CanonicalFormats) + "。");

        var fullSource = ValidateSourcePath(sourcePath);
        var fullDestination = ValidateDestinationPath(destinationPath, targetFormat);
        if (string.Equals(fullSource, fullDestination, StringComparison.OrdinalIgnoreCase)) throw new ImageEngineException(ImageEngineCodes.InvalidDestination, "目标路径与源路径相同，转换不会覆盖源映像：" + fullDestination);
        if (File.Exists(fullDestination) || Directory.Exists(fullDestination)) throw new ImageEngineException(ImageEngineCodes.DestinationExists, "目标路径已存在，转换不会覆盖已有文件：" + fullDestination);
        var directory = Path.GetDirectoryName(fullDestination) ?? "";
        if (directory.Length == 0 || !Directory.Exists(directory)) throw new ImageEngineException(ImageEngineCodes.InvalidDestination, "目标文件的父目录不存在：" + (directory.Length == 0 ? fullDestination : directory));
        try
        {
            if ((File.GetAttributes(directory) & FileAttributes.ReparsePoint) != 0) throw new ImageEngineException(ImageEngineCodes.InvalidDestination, "目标目录是重解析点（符号链接或联接点），拒绝写入：" + directory);
        }
        catch (ImageEngineException) { throw; }
        catch (Exception ex) { throw new ImageEngineException(ImageEngineCodes.InvalidDestination, "无法读取目标目录属性：" + directory + "（" + ex.Message + "）。"); }

        var info = await InspectCoreAsync(status, fullSource, ct).ConfigureAwait(false);
        if (!info.Eligible) { var explain = ExplainIneligible(info); throw new ImageEngineException(explain.Code, explain.Message); }
        if (targetFormat == "raw") EnsureFreeSpace(fullDestination, info.VirtualSizeBytes);

        long sourceBytes;
        try { sourceBytes = new FileInfo(fullSource).Length; } catch { sourceBytes = info.ActualSizeBytes; }
        var sourceQemuFormat = ToQemuFormat(info.Format);
        var targetQemuFormat = ToQemuFormat(targetFormat);
        var staging = Path.Combine(directory, ".hsg-img-" + Guid.NewGuid().ToString("N") + ".partial");

        var convertResult = await _runner.RunAsync(ResolveEnginePath(), new[] { "convert", "-f", sourceQemuFormat, "-O", targetQemuFormat, fullSource, staging }, ConvertTimeout, ct).ConfigureAwait(false);
        if (convertResult.TimedOut) throw new ImageEngineException(ImageEngineCodes.ConversionTimeout, "转换超时，已终止 qemu-img 进程：" + fullSource + " → " + fullDestination + "。" + Detail(convertResult) + StagingNote(staging));
        if (convertResult.ExitCode != 0) throw new ImageEngineException(ImageEngineCodes.ConversionFailed, "转换失败（qemu-img convert 退出码 " + convertResult.ExitCode + "）：" + fullSource + " → " + fullDestination + "。" + Detail(convertResult) + StagingNote(staging));
        if (!IsOrdinaryFile(staging)) throw new ImageEngineException(ImageEngineCodes.ConversionFailed, "qemu-img 报告转换成功（退出码 0），但没有生成可用的暂存文件：" + staging + "。未创建目标文件 " + fullDestination + "，源文件未改动。");

        var deepVerified = false;
        if (verify)
        {
            var compareResult = await _runner.RunAsync(ResolveEnginePath(), new[] { "compare", "-f", sourceQemuFormat, "-F", targetQemuFormat, fullSource, staging }, VerifyTimeout, ct).ConfigureAwait(false);
            if (compareResult.TimedOut || compareResult.ExitCode != 0)
            {
                var why = compareResult.TimedOut ? "比较超时，已终止 qemu-img 进程" : "qemu-img compare 退出码 " + compareResult.ExitCode + "（非 0 表示内容不一致或无法比较）";
                throw new ImageEngineException(ImageEngineCodes.VerifyFailed, "完整内容比较未通过：" + why + "。" + Detail(compareResult) + StagingNote(staging) + " 暂存结果没有重命名为目标文件，也没有创建 " + fullDestination + "。");
            }
            deepVerified = true;
        }

        if (File.Exists(fullDestination) || Directory.Exists(fullDestination)) throw new ImageEngineException(ImageEngineCodes.DestinationExists, "目标路径在转换期间被其他程序创建，本次不覆盖它：" + fullDestination + "。" + StagingNote(staging));
        try { File.Move(staging, fullDestination, overwrite: false); }
        catch (Exception ex) { throw new ImageEngineException(ImageEngineCodes.FinalizeFailed, "无法把暂存文件落盘为目标文件：" + staging + " → " + fullDestination + "（" + ex.Message + "）。" + StagingNote(staging)); }

        long destinationBytes;
        try { destinationBytes = new FileInfo(fullDestination).Length; } catch { destinationBytes = 0; }
        var sourceRetained = File.Exists(fullSource);
        var verificationText = verify
            ? "已用 qemu-img compare 对源映像与转换结果做完整内容比较，结果一致。"
            : "本次未启用完整内容比较，只确认了 qemu-img convert 的退出码为 0。";
        var message = "独立磁盘映像转换完成：" + fullSource + "（" + info.Format + "）→ " + fullDestination + "（" + targetFormat + "），虚拟容量 " + info.VirtualSizeBytes + " 字节，转换前源文件 " + sourceBytes + " 字节，转换后目标文件 " + destinationBytes + " 字节。"
            + verificationText
            + "源文件保留且未被修改或删除；整个过程中没有创建、修改或注册任何虚拟机配置，也没有使用任何覆盖或删除文件的转换参数。"
            + (sourceRetained ? "" : "注意：转换结束后未找到源文件，它可能被外部程序移动或删除了；本引擎从未删除或移动源文件。");

        return new ImageConversionResult
        {
            Message = message,
            SourcePath = fullSource,
            DestinationPath = fullDestination,
            SourceFormat = info.Format,
            TargetFormat = targetFormat,
            VirtualSizeBytes = info.VirtualSizeBytes,
            SourceActualBytes = sourceBytes,
            DestinationActualBytes = destinationBytes,
            SourceRetained = sourceRetained,
            DeepVerified = deepVerified,
            EngineVersion = status.EngineVersion,
        };
    }

    static string ValidateDestinationPath(string destinationPath, string targetFormat)
    {
        if (!InputRules.IsLocalAbsolutePath(destinationPath)) throw new ImageEngineException(ImageEngineCodes.InvalidDestination, "目标路径必须是本机绝对路径（不接受 UNC、相对路径或包含 .. 的路径）：" + (destinationPath ?? ""));
        var full = Path.GetFullPath(destinationPath);
        var extension = Path.GetExtension(full);
        var matches = targetFormat == "raw"
            ? extension.Equals(".raw", StringComparison.OrdinalIgnoreCase) || extension.Equals(".img", StringComparison.OrdinalIgnoreCase)
            : extension.Equals("." + targetFormat, StringComparison.OrdinalIgnoreCase);
        if (!matches) throw new ImageEngineException(ImageEngineCodes.InvalidDestination, targetFormat == "raw"
            ? "目标扩展名必须与目标格式一致：raw 目标只接受 .raw 或 .img，但得到 " + full + "。"
            : "目标扩展名必须与目标格式一致：目标格式为 " + targetFormat + " 时只接受 ." + targetFormat + "，但得到 " + full + "。");
        return full;
    }

    static void EnsureFreeSpace(string fullDestination, long requiredBytes)
    {
        long available;
        try
        {
            var root = Path.GetPathRoot(fullDestination) ?? "";
            if (root.Length == 0) return;
            var drive = new DriveInfo(root);
            if (!drive.IsReady) return;
            available = drive.AvailableFreeSpace;
        }
        catch { return; }
        if (available < requiredBytes) throw new ImageEngineException(ImageEngineCodes.InsufficientSpace, "目标磁盘可用空间不足：raw 目标需要 " + requiredBytes + " 字节，但 " + Path.GetPathRoot(fullDestination) + " 只有 " + available + " 字节可用。请清理空间或把目标放到其他磁盘。");
    }

    static bool IsOrdinaryFile(string path)
    {
        try
        {
            if (!File.Exists(path)) return false;
            var attributes = File.GetAttributes(path);
            return (attributes & (FileAttributes.Directory | FileAttributes.ReparsePoint)) == 0;
        }
        catch { return false; }
    }

    /// <summary>只有暂存文件确实存在时，错误消息才声称它被保留；不存在时明确说尚未生成。</summary>
    static string StagingNote(string staging) => IsOrdinaryFile(staging)
        ? " 暂存文件已保留在 " + staging + "（本引擎不会删除暂存文件，确认无用后请手动删除）。"
        : " 尚未生成暂存文件（" + staging + "），没有残留需要清理。";

    static string Detail(ImageProcessResult result)
    {
        var errorText = Shorten(result.StandardError);
        if (errorText.Length > 0) return "qemu-img 错误输出：" + errorText + "。";
        var outputText = Shorten(result.StandardOutput);
        if (outputText.Length > 0) return "qemu-img 输出：" + outputText + "。";
        return "qemu-img 没有输出任何诊断信息。";
    }

    static string Shorten(string? text, int max = 300)
    {
        if (string.IsNullOrWhiteSpace(text)) return "";
        var collapsed = Regex.Replace(text!.Trim(), @"\s+", " ");
        return collapsed.Length <= max ? collapsed : collapsed[..max] + "…";
    }
}

/// <summary>默认执行器：直接启动 qemu-img，不经过 shell；超时或取消时杀掉整棵进程树并返回 TimedOut=true。</summary>
internal sealed class ProcessImageProcessRunner : IImageProcessRunner
{
    public async Task<ImageProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
    {
        var startInfo = new ProcessStartInfo(executable)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = new UTF8Encoding(false),
            StandardErrorEncoding = new UTF8Encoding(false),
        };
        foreach (var argument in arguments) startInfo.ArgumentList.Add(argument);

        using var process = new Process { StartInfo = startInfo };
        try { if (!process.Start()) throw new ImageEngineException(ImageEngineCodes.EngineUnavailable, "无法启动外部引擎进程：" + executable); }
        catch (ImageEngineException) { throw; }
        catch (Exception ex) { throw new ImageEngineException(ImageEngineCodes.EngineUnavailable, "无法启动外部引擎进程 " + executable + "：" + ex.Message, ex); }

        // 先开始读取两个管道，再等待退出，避免子进程写满管道时死锁。
        var stdout = process.StandardOutput.ReadToEndAsync();
        var stderr = process.StandardError.ReadToEndAsync();
        var timedOut = false;
        using (var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            timeoutCts.CancelAfter(timeout);
            try { await process.WaitForExitAsync(timeoutCts.Token).ConfigureAwait(false); }
            catch (OperationCanceledException)
            {
                timedOut = true;
                try { process.Kill(entireProcessTree: true); } catch { }
                try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false); } catch { }
            }
        }

        var output = await DrainAsync(stdout).ConfigureAwait(false);
        var error = await DrainAsync(stderr).ConfigureAwait(false);
        var exitCode = -1;
        if (!timedOut) { try { exitCode = process.ExitCode; } catch { exitCode = -1; } }
        return new ImageProcessResult(exitCode, output, error, timedOut);
    }

    static async Task<string> DrainAsync(Task<string> read)
    {
        try { return await read.WaitAsync(TimeSpan.FromSeconds(15)).ConfigureAwait(false); }
        catch
        {
            _ = read.ContinueWith(static task => { _ = task.Exception; }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return "";
        }
    }
}
