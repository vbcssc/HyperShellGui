using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using HyperShell.Contracts;
using HyperShell.Images;
using Xunit;

namespace HyperShell.UnitTests;

/// <summary>
/// QemuImageEngine 单元测试：只用临时真实目录里的小文件和假 IImageProcessRunner，
/// 不启动任何真实 qemu-img 进程、不访问网络、不碰真实磁盘映像。
/// </summary>
public class QemuImageEngineTests : IDisposable
{
    const string VersionOutput = "qemu-img version 9.9.9\nCopyright (c) 2003-2024 Fabrice Bellard and the QEMU Project developers\n";
    static readonly UTF8Encoding Utf8 = new(false);

    readonly string _root;
    readonly string _enginePath;

    public QemuImageEngineTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "hsg-img-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
        _enginePath = Path.Combine(_root, "qemu-img.exe");
        File.WriteAllText(_enginePath, "placeholder for a fake engine", Utf8);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, true); } catch { }
    }

    // ------------------------------------------------------------ 测试替身与工具

    static ImageProcessResult Ok(string stdout, string stderr = "") => new(0, stdout, stderr, false);
    static ImageProcessResult Fail(int exitCode, string stderr) => new(exitCode, "", stderr, false);
    static ImageProcessResult TimedOutResult() => new(-1, "", "", true);

    static string Info(string format, long virtualSize, string extra = "")
        => "{\"virtual-size\":" + virtualSize.ToString(System.Globalization.CultureInfo.InvariantCulture) + ",\"format\":\"" + format + "\"" + extra + "}";

    sealed class FakeRunner : IImageProcessRunner
    {
        readonly Queue<Func<IReadOnlyList<string>, ImageProcessResult>> _script = new();
        public List<(string Executable, string[] Arguments, TimeSpan Timeout)> Calls { get; } = new();

        public FakeRunner Then(ImageProcessResult result) { _script.Enqueue(_ => result); return this; }
        public FakeRunner Then(Func<IReadOnlyList<string>, ImageProcessResult> handler) { _script.Enqueue(handler); return this; }
        public FakeRunner ThenVersion() => Then(Ok(VersionOutput));

        public Task<ImageProcessResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout, CancellationToken ct)
        {
            Calls.Add((executable, arguments.ToArray(), timeout));
            if (_script.Count == 0) throw new InvalidOperationException("意外的引擎调用：" + string.Join(" ", arguments));
            return Task.FromResult(_script.Dequeue()(arguments));
        }
    }

    QemuImageEngine NewEngine(FakeRunner runner, string expectedSha = null) => new(_enginePath, expectedSha, runner);

    string NewSource(string fileName, string content = "SOURCE-IMAGE-CONTENT")
    {
        var path = Path.Combine(_root, fileName);
        File.WriteAllText(path, content, Utf8);
        return path;
    }

    static void ExpectCode(string code, ImageEngineException error)
    {
        Assert.NotNull(error);
        Assert.Equal(code, error.Code);
        Assert.False(string.IsNullOrWhiteSpace(error.Message));
    }

    // ------------------------------------------------------------ 引擎状态

    [Fact]
    public async Task Status_reports_available_engine_with_version_and_canonical_formats()
    {
        var runner = new FakeRunner().ThenVersion();
        var status = await NewEngine(runner).GetStatusAsync();

        Assert.True(status.Available);
        Assert.Equal("qemu-img", status.EngineName);
        Assert.Equal("9.9.9", status.EngineVersion);
        Assert.Equal(new[] { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw" }, status.SourceFormats);
        Assert.Equal(new[] { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw" }, status.TargetFormats);
        Assert.True(status.DeepVerificationAvailable);
        Assert.Contains("可用", status.Message);
        Assert.Contains("不删除源文件", status.Message);

        var call = Assert.Single(runner.Calls);
        Assert.Equal(_enginePath, call.Executable);
        Assert.Equal(new[] { "--version" }, call.Arguments);
    }

    [Fact]
    public async Task Status_reports_unavailable_when_engine_file_is_missing_and_starts_no_process()
    {
        var missing = Path.Combine(_root, "not-installed", "qemu-img.exe");
        var runner = new FakeRunner();
        var status = await new QemuImageEngine(missing, null, runner).GetStatusAsync();

        Assert.False(status.Available);
        Assert.Equal("qemu-img", status.EngineName);
        Assert.Equal("", status.EngineVersion);
        Assert.Empty(status.SourceFormats);
        Assert.Empty(status.TargetFormats);
        Assert.False(status.DeepVerificationAvailable);
        Assert.Contains("未找到", status.Message);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task Status_rejects_engine_whose_sha256_does_not_match_expected_value()
    {
        var runner = new FakeRunner().ThenVersion();
        var status = await NewEngine(runner, new string('a', 64)).GetStatusAsync();

        Assert.False(status.Available);
        Assert.Equal("", status.EngineVersion);
        Assert.Empty(status.SourceFormats);
        Assert.False(status.DeepVerificationAvailable);
        Assert.Contains("校验失败", status.Message);
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task Status_accepts_matching_sha256_regardless_of_hex_case()
    {
        string hash;
        using (var stream = File.OpenRead(_enginePath)) hash = Convert.ToHexString(SHA256.HashData(stream));

        var lowered = await NewEngine(new FakeRunner().ThenVersion(), hash.ToLowerInvariant()).GetStatusAsync();
        Assert.True(lowered.Available);
        Assert.Equal("9.9.9", lowered.EngineVersion);

        var uppered = await NewEngine(new FakeRunner().ThenVersion(), hash.ToUpperInvariant()).GetStatusAsync();
        Assert.True(uppered.Available);
    }

    [Fact]
    public async Task Status_reports_unavailable_when_version_probe_fails_or_times_out()
    {
        var failing = await NewEngine(new FakeRunner().Then(Fail(1, "qemu-img: probe exploded"))).GetStatusAsync();
        Assert.False(failing.Available);
        Assert.Contains("--version", failing.Message);
        Assert.Contains("probe exploded", failing.Message);
        Assert.Empty(failing.SourceFormats);
        Assert.False(failing.DeepVerificationAvailable);

        var silent = await NewEngine(new FakeRunner().Then(Ok(""))).GetStatusAsync();
        Assert.False(silent.Available);

        var slow = await NewEngine(new FakeRunner().Then(TimedOutResult())).GetStatusAsync();
        Assert.False(slow.Available);
        Assert.Contains("超时", slow.Message);
    }

    [Fact]
    public async Task Untrusted_or_missing_engine_blocks_inspect_and_convert_without_starting_anything()
    {
        var source = NewSource("disk.vhdx");
        var destination = Path.Combine(_root, "out.vhd");

        var runner = new FakeRunner();
        var tampered = NewEngine(runner, new string('b', 64));
        ExpectCode("IMAGE_ENGINE_UNTRUSTED", await Assert.ThrowsAsync<ImageEngineException>(() => tampered.InspectAsync(source)));
        ExpectCode("IMAGE_ENGINE_UNTRUSTED", await Assert.ThrowsAsync<ImageEngineException>(() => tampered.ConvertAsync(source, destination, "vhd", true)));
        Assert.Empty(runner.Calls);
        Assert.False(File.Exists(destination));

        var missing = new QemuImageEngine(Path.Combine(_root, "gone", "qemu-img.exe"), null, runner);
        ExpectCode("IMAGE_ENGINE_UNAVAILABLE", await Assert.ThrowsAsync<ImageEngineException>(() => missing.InspectAsync(source)));
        ExpectCode("IMAGE_ENGINE_UNAVAILABLE", await Assert.ThrowsAsync<ImageEngineException>(() => missing.ConvertAsync(source, destination, "vhd", false)));
        Assert.Empty(runner.Calls);
    }

    [Fact]
    public async Task Inspect_and_convert_fail_with_engine_unavailable_when_version_probe_fails()
    {
        var source = NewSource("disk.vhdx");

        var inspectRunner = new FakeRunner().Then(Fail(2, "engine broken"));
        ExpectCode("IMAGE_ENGINE_UNAVAILABLE", await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(inspectRunner).InspectAsync(source)));
        Assert.Single(inspectRunner.Calls);

        var convertRunner = new FakeRunner().Then(Fail(2, "engine broken"));
        ExpectCode("IMAGE_ENGINE_UNAVAILABLE", await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(convertRunner).ConvertAsync(source, Path.Combine(_root, "out.raw"), "raw", true)));
        Assert.Single(convertRunner.Calls);
    }

    // ------------------------------------------------------------ 只读探测

    [Theory]
    [InlineData("vmdk", "vmdk", "data.vmdk")]
    [InlineData("vpc", "vhd", "legacy.vhd")]
    [InlineData("vhdx", "vhdx", "modern.vhdx")]
    [InlineData("vdi", "vdi", "virtualbox.vdi")]
    [InlineData("qcow2", "qcow2", "cloud.qcow2")]
    [InlineData("raw", "raw", "plain.img")]
    public async Task Inspect_maps_engine_format_names_to_canonical_convertible_formats(string qemuFormat, string canonical, string fileName)
    {
        var source = NewSource(fileName, "0123456789");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info(qemuFormat, 21474836480L)));

        var info = await NewEngine(runner).InspectAsync(source);

        Assert.Equal(source, info.Path);
        Assert.True(info.Exists);
        Assert.Equal(canonical, info.Format);
        Assert.Equal(21474836480L, info.VirtualSizeBytes);
        Assert.Equal(new FileInfo(source).Length, info.ActualSizeBytes);
        Assert.False(info.HasBackingFile);
        Assert.False(info.Encrypted);
        Assert.True(info.Eligible);
        Assert.Equal("", info.Reason);
        Assert.Equal("9.9.9", info.EngineVersion);
        Assert.Equal(new[] { "--version" }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "info", "--output=json", source }, runner.Calls[1].Arguments);
    }

    [Theory]
    [InlineData(",\"backing-filename\":\"base.qcow2\"")]
    [InlineData(",\"format-specific\":{\"data\":{\"parent-filename\":\"C:/base.vhdx\"}}")]
    public async Task Inspect_flags_backing_and_parent_dependencies_as_ineligible(string extra)
    {
        var source = NewSource("diff.vhdx");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vhdx", 1048576L, extra)));

        var info = await NewEngine(runner).InspectAsync(source);

        Assert.True(info.HasBackingFile);
        Assert.False(info.Eligible);
        Assert.Contains("父盘", info.Reason);
        Assert.Equal(1048576L, info.VirtualSizeBytes);
    }

    [Theory]
    [InlineData(",\"encrypted\":true")]
    [InlineData(",\"format-specific\":{\"data\":{\"encrypted\":true}}")]
    public async Task Inspect_flags_encrypted_images_as_ineligible(string extra)
    {
        var source = NewSource("secret.qcow2");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("qcow2", 1048576L, extra)));

        var info = await NewEngine(runner).InspectAsync(source);

        Assert.True(info.Encrypted);
        Assert.False(info.Eligible);
        Assert.Contains("加密", info.Reason);
    }

    [Fact]
    public async Task Inspect_keeps_unknown_engine_format_ineligible_without_throwing()
    {
        var source = NewSource("mystery.img");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("file", 1048576L)));

        var info = await NewEngine(runner).InspectAsync(source);

        Assert.Equal("file", info.Format);
        Assert.False(info.Eligible);
        Assert.Contains("不支持", info.Reason);
        Assert.True(info.Exists);
    }

    [Fact]
    public async Task Inspect_flags_zero_virtual_size_as_ineligible()
    {
        var source = NewSource("empty.raw");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("raw", 0L)));

        var info = await NewEngine(runner).InspectAsync(source);

        Assert.Equal("raw", info.Format);
        Assert.False(info.Eligible);
        Assert.Contains("虚拟容量", info.Reason);
    }

    [Fact]
    public async Task Inspect_rejects_bad_json_nonzero_exit_and_timeout_as_locked_or_unreadable()
    {
        var source = NewSource("broken.qcow2");

        var badJson = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(new FakeRunner().ThenVersion().Then(Ok("this is not json"))).InspectAsync(source));
        ExpectCode("IMAGE_LOCKED_OR_UNREADABLE", badJson);

        var noFormat = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(new FakeRunner().ThenVersion().Then(Ok("{\"virtual-size\":123}"))).InspectAsync(source));
        ExpectCode("IMAGE_LOCKED_OR_UNREADABLE", noFormat);
        Assert.Contains("format", noFormat.Message);

        var denied = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(new FakeRunner().ThenVersion().Then(Fail(1, "qemu-img: Could not open 'broken.qcow2': Permission denied"))).InspectAsync(source));
        ExpectCode("IMAGE_LOCKED_OR_UNREADABLE", denied);
        Assert.Contains("Permission denied", denied.Message);

        var slow = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(new FakeRunner().ThenVersion().Then(TimedOutResult())).InspectAsync(source));
        ExpectCode("IMAGE_LOCKED_OR_UNREADABLE", slow);
        Assert.Contains("超时", slow.Message);

        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task Inspect_rejects_invalid_source_paths_before_calling_the_engine()
    {
        var directory = Path.Combine(_root, "folder.vhdx");
        Directory.CreateDirectory(directory);
        var runner = new FakeRunner();
        var engine = NewEngine(runner);

        var rejected = new[]
        {
            Path.Combine(_root, "missing.vhdx"),
            NewSource("notes.txt"),
            directory,
            "relative.vhdx",
            @"\\server\share\disk.vhdx",
            Path.Combine(_root, "nested") + @"\..\escape.vhdx",
            "",
        };
        foreach (var bad in rejected)
        {
            var error = await Assert.ThrowsAsync<ImageEngineException>(() => engine.InspectAsync(bad));
            ExpectCode("IMAGE_INVALID_SOURCE", error);
        }
        Assert.Empty(runner.Calls);
    }

    // ------------------------------------------------------------ 转换成功路径

    [Fact]
    public async Task Convert_runs_exact_convert_and_compare_arguments_and_promotes_staging_to_destination()
    {
        const string sourceContent = "SOURCE-IMAGE-CONTENT-0123456789";
        const string convertedContent = "CONVERTED-VHDX-BYTES";
        var source = NewSource("data.vmdk", sourceContent);
        var destination = Path.Combine(_root, "data-converted.vhdx");
        var staging = "";
        var destinationExistedDuringConvert = true;
        var stagingExistedDuringCompare = false;

        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vmdk", 4194304L)))
            .Then(arguments =>
            {
                staging = arguments[arguments.Count - 1];
                destinationExistedDuringConvert = File.Exists(destination);
                Assert.False(File.Exists(staging));
                File.WriteAllText(staging, convertedContent, Utf8);
                return Ok("");
            })
            .Then(arguments =>
            {
                stagingExistedDuringCompare = File.Exists(arguments[arguments.Count - 1]);
                return Ok("");
            });

        var result = await NewEngine(runner).ConvertAsync(source, destination, "vhdx", verify: true);

        // 命令逐项精确：版本探测、info、convert、compare，没有任何 shell 或覆盖参数。
        Assert.Equal(4, runner.Calls.Count);
        Assert.All(runner.Calls, call => Assert.Equal(_enginePath, call.Executable));
        Assert.Equal(new[] { "--version" }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "info", "--output=json", source }, runner.Calls[1].Arguments);
        Assert.Equal(new[] { "convert", "-f", "vmdk", "-O", "vhdx", source, staging }, runner.Calls[2].Arguments);
        Assert.Equal(new[] { "compare", "-f", "vmdk", "-F", "vhdx", source, staging }, runner.Calls[3].Arguments);
        Assert.DoesNotContain(runner.Calls[2].Arguments, a => a is "-o" or "/c" or "/s" or "cmd" or "cmd.exe" or "sh" or "-c");
        Assert.DoesNotContain(" ", Path.GetFileName(staging));

        // 暂存文件与目标同目录，命名固定为 .hsg-img-<32hex>.partial；转换期间目标还不存在，compare 时暂存仍在。
        Assert.Equal(Path.GetDirectoryName(destination), Path.GetDirectoryName(staging));
        Assert.Matches(@"^\.hsg-img-[0-9a-f]{32}\.partial$", Path.GetFileName(staging));
        Assert.False(destinationExistedDuringConvert);
        Assert.True(stagingExistedDuringCompare);
        Assert.NotEqual(destination, staging);

        // 成功后：暂存改名为目标，内容一致；源文件保留且未改动。
        Assert.False(File.Exists(staging));
        Assert.True(File.Exists(destination));
        Assert.Equal(convertedContent, File.ReadAllText(destination, Utf8));
        Assert.True(File.Exists(source));
        Assert.Equal(sourceContent, File.ReadAllText(source, Utf8));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));

        Assert.Equal(source, result.SourcePath);
        Assert.Equal(destination, result.DestinationPath);
        Assert.Equal("vmdk", result.SourceFormat);
        Assert.Equal("vhdx", result.TargetFormat);
        Assert.Equal(4194304L, result.VirtualSizeBytes);
        Assert.Equal(new FileInfo(source).Length, result.SourceActualBytes);
        Assert.Equal(new FileInfo(destination).Length, result.DestinationActualBytes);
        Assert.Equal(Utf8.GetByteCount(convertedContent), result.DestinationActualBytes);
        Assert.True(result.SourceRetained);
        Assert.True(result.DeepVerified);
        Assert.Equal("9.9.9", result.EngineVersion);
        Assert.Contains("vmdk", result.Message);
        Assert.Contains("vhdx", result.Message);
        Assert.Contains("源文件保留", result.Message);
        Assert.Contains("没有创建、修改或注册任何虚拟机配置", result.Message);
        Assert.Contains("compare", result.Message);
    }

    [Fact]
    public async Task Convert_without_verification_skips_compare_and_reports_no_deep_verification()
    {
        var source = NewSource("plain.vhdx", "SMALL-SOURCE");
        var destination = Path.Combine(_root, "plain-out.img");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vhdx", 1048576L)))
            .Then(arguments => { File.WriteAllText(arguments[arguments.Count - 1], "RAW-OUTPUT", Utf8); return Ok(""); });

        var result = await NewEngine(runner).ConvertAsync(source, destination, "raw", verify: false);

        Assert.Equal(3, runner.Calls.Count);
        Assert.DoesNotContain(runner.Calls, call => call.Arguments[0] == "compare");
        var staging = runner.Calls[2].Arguments[runner.Calls[2].Arguments.Length - 1];
        Assert.Equal(new[] { "convert", "-f", "vhdx", "-O", "raw", source, staging }, runner.Calls[2].Arguments);

        Assert.False(result.DeepVerified);
        Assert.True(result.SourceRetained);
        Assert.Equal("raw", result.TargetFormat);
        Assert.Equal("vhdx", result.SourceFormat);
        Assert.Contains("未启用完整内容比较", result.Message);
        Assert.False(File.Exists(staging));
        Assert.Equal("RAW-OUTPUT", File.ReadAllText(destination, Utf8));
        Assert.Equal(new FileInfo(destination).Length, result.DestinationActualBytes);
    }

    [Fact]
    public async Task Convert_maps_canonical_vhd_to_the_qemu_vpc_format_on_both_sides()
    {
        var source = NewSource("legacy.vhd");
        var destination = Path.Combine(_root, "legacy-copy.vhd");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vpc", 68719476736L)))
            .Then(arguments => { File.WriteAllText(arguments[arguments.Count - 1], "VHD-COPY", Utf8); return Ok(""); });

        var result = await NewEngine(runner).ConvertAsync(source, destination, "vhd", verify: false);

        var staging = runner.Calls[2].Arguments[runner.Calls[2].Arguments.Length - 1];
        Assert.Equal(new[] { "convert", "-f", "vpc", "-O", "vpc", source, staging }, runner.Calls[2].Arguments);
        Assert.Equal("vhd", result.SourceFormat);
        Assert.Equal("vhd", result.TargetFormat);
        Assert.Equal(68719476736L, result.VirtualSizeBytes);
        Assert.True(File.Exists(destination));
        Assert.True(File.Exists(source));
        Assert.False(result.DeepVerified);
    }

    // ------------------------------------------------------------ 转换失败路径

    [Fact]
    public async Task Convert_failure_keeps_partial_file_and_never_creates_the_destination()
    {
        var source = NewSource("data.qcow2", "SOURCE-KEEP");
        var destination = Path.Combine(_root, "data.vhdx");
        var staging = "";
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("qcow2", 1048576L)))
            .Then(arguments =>
            {
                staging = arguments[arguments.Count - 1];
                File.WriteAllText(staging, "PARTIAL-BYTES", Utf8);
                return Fail(1, "qemu-img: error while writing to output file: Invalid argument");
            })
            .Then(_ => Fail(1, "compare must not run after a failed convert"));

        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "vhdx", verify: true));

        ExpectCode("IMAGE_CONVERSION_FAILED", error);
        Assert.Contains("Invalid argument", error.Message);
        Assert.Contains("暂存文件已保留在", error.Message);
        Assert.Contains(staging, error.Message);
        Assert.Equal(3, runner.Calls.Count);
        Assert.DoesNotContain(runner.Calls, call => call.Arguments[0] == "compare");

        Assert.True(File.Exists(staging));
        Assert.Equal("PARTIAL-BYTES", File.ReadAllText(staging, Utf8));
        Assert.False(File.Exists(destination));
        Assert.True(File.Exists(source));
        Assert.Equal("SOURCE-KEEP", File.ReadAllText(source, Utf8));
        Assert.Empty(Directory.GetFiles(_root, "data.vhdx"));
    }

    [Fact]
    public async Task Convert_failure_message_does_not_claim_a_partial_file_that_was_never_written()
    {
        var source = NewSource("data.qcow2");
        var destination = Path.Combine(_root, "data.vhdx");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("qcow2", 1048576L)))
            .Then(_ => Fail(1, "qemu-img: Could not open 'data.qcow2': Permission denied"));

        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "vhdx", verify: false));

        ExpectCode("IMAGE_CONVERSION_FAILED", error);
        Assert.Contains("Permission denied", error.Message);
        Assert.DoesNotContain("暂存文件已保留在", error.Message);
        Assert.Contains("尚未生成暂存文件", error.Message);
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task Convert_timeout_is_reported_as_conversion_timeout_and_keeps_partial()
    {
        var source = NewSource("data.vhdx");
        var destination = Path.Combine(_root, "data.qcow2");
        var staging = "";
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vhdx", 1048576L)))
            .Then(arguments =>
            {
                staging = arguments[arguments.Count - 1];
                File.WriteAllText(staging, "PARTIAL-TIMEOUT", Utf8);
                return TimedOutResult();
            });

        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "qcow2", verify: true));

        ExpectCode("IMAGE_CONVERSION_TIMEOUT", error);
        Assert.Contains("超时", error.Message);
        Assert.Contains("暂存文件已保留在", error.Message);
        Assert.Equal(3, runner.Calls.Count);
        Assert.True(File.Exists(staging));
        Assert.Equal("PARTIAL-TIMEOUT", File.ReadAllText(staging, Utf8));
        Assert.False(File.Exists(destination));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task Convert_verify_begins_only_after_staging_exists_and_failure_keeps_it_unrenamed()
    {
        var source = NewSource("data.vhdx", "SOURCE-BYTES");
        var destination = Path.Combine(_root, "data.vmdk");
        var staging = "";
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vhdx", 1048576L)))
            .Then(arguments =>
            {
                staging = arguments[arguments.Count - 1];
                File.WriteAllText(staging, "CONVERTED-BYTES", Utf8);
                return Ok("");
            })
            .Then(_ => Fail(1, "qemu-img: Compare mismatch at offset 0x1000"));

        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "vmdk", verify: true));

        ExpectCode("IMAGE_VERIFY_FAILED", error);
        Assert.Contains("Compare mismatch", error.Message);
        Assert.Contains("暂存文件已保留在", error.Message);
        Assert.Equal(4, runner.Calls.Count);
        Assert.Equal(new[] { "compare", "-f", "vhdx", "-F", "vmdk", source, staging }, runner.Calls[3].Arguments);

        // compare 失败：暂存原样保留，绝不重命名、绝不删除、目标文件不存在。
        Assert.True(File.Exists(staging));
        Assert.Equal("CONVERTED-BYTES", File.ReadAllText(staging, Utf8));
        Assert.False(File.Exists(destination));
        Assert.True(File.Exists(source));
        Assert.Equal("SOURCE-BYTES", File.ReadAllText(source, Utf8));
        Assert.Single(Directory.GetFiles(_root, "*.partial"));
        Assert.Empty(Directory.GetFiles(_root, "data.vmdk"));
    }

    [Fact]
    public async Task Convert_verify_timeout_is_reported_as_verify_failure_and_staging_is_never_renamed()
    {
        var source = NewSource("data.vdi");
        var destination = Path.Combine(_root, "data-verify.raw");
        var staging = "";
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("vdi", 1048576L)))
            .Then(arguments =>
            {
                staging = arguments[arguments.Count - 1];
                File.WriteAllText(staging, "STAGED", Utf8);
                return Ok("");
            })
            .Then(_ => TimedOutResult());

        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "raw", verify: true));

        ExpectCode("IMAGE_VERIFY_FAILED", error);
        Assert.Contains("比较超时", error.Message);
        Assert.Contains("暂存文件已保留在", error.Message);
        Assert.True(File.Exists(staging));
        Assert.Equal("STAGED", File.ReadAllText(staging, Utf8));
        Assert.False(File.Exists(destination));
        Assert.True(File.Exists(source));
    }

    // ------------------------------------------------------------ 参数与前置条件校验

    [Fact]
    public async Task Convert_rejects_missing_and_unsupported_sources_before_probing_disk_info()
    {
        var directory = Path.Combine(_root, "folder.vmdk");
        Directory.CreateDirectory(directory);
        var rejected = new[]
        {
            Path.Combine(_root, "missing.vhdx"),
            NewSource("notes.txt"),
            directory,
            "relative.qcow2",
            @"\\server\share\disk.vhdx",
        };
        foreach (var bad in rejected)
        {
            var runner = new FakeRunner().ThenVersion();
            var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(bad, Path.Combine(_root, "out.vhdx"), "vhdx", verify: true));
            ExpectCode("IMAGE_INVALID_SOURCE", error);
            Assert.Single(runner.Calls);
            Assert.False(File.Exists(Path.Combine(_root, "out.vhdx")));
        }
    }

    [Fact]
    public async Task Convert_rejects_ineligible_sources_with_specific_error_codes()
    {
        const string backingExtra = ",\"backing-filename\":\"base.qcow2\"";
        const string encryptedExtra = ",\"format-specific\":{\"data\":{\"encrypted\":true}}";

        var backing = NewSource("diff.qcow2");
        var backingError = await ConvertExpectingInfo(backing, Path.Combine(_root, "diff-out.vhdx"), "vhdx", Info("qcow2", 1048576L, backingExtra));
        ExpectCode("IMAGE_HAS_BACKING", backingError);
        Assert.Contains("父盘", backingError.Message);

        var encrypted = NewSource("secret.qcow2");
        var encryptedError = await ConvertExpectingInfo(encrypted, Path.Combine(_root, "secret-out.vhdx"), "vhdx", Info("qcow2", 1048576L, encryptedExtra));
        ExpectCode("IMAGE_ENCRYPTED", encryptedError);
        Assert.Contains("加密", encryptedError.Message);

        var unknownFormat = NewSource("plain.img");
        var unknownError = await ConvertExpectingInfo(unknownFormat, Path.Combine(_root, "odd-out.raw"), "raw", Info("file", 1048576L));
        ExpectCode("IMAGE_UNSUPPORTED", unknownError);

        var zeroSize = NewSource("zero.raw");
        var zeroError = await ConvertExpectingInfo(zeroSize, Path.Combine(_root, "zero-out.vhdx"), "vhdx", Info("raw", 0L));
        ExpectCode("IMAGE_INVALID_SOURCE", zeroError);
        Assert.Contains("虚拟容量", zeroError.Message);

        Assert.Empty(Directory.GetFiles(_root, "*-out.*"));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));
        Assert.True(File.Exists(backing));
        Assert.True(File.Exists(encrypted));
    }

    async Task<ImageEngineException> ConvertExpectingInfo(string source, string destination, string targetFormat, string infoJson)
    {
        var runner = new FakeRunner().ThenVersion().Then(Ok(infoJson));
        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, targetFormat, verify: true));
        Assert.Equal(2, runner.Calls.Count);
        Assert.DoesNotContain(runner.Calls, call => call.Arguments[0] == "convert");
        Assert.False(File.Exists(destination));
        return error;
    }

    async Task<ImageEngineException> ConvertExpectingNoProbe(string source, string destination, string targetFormat)
    {
        var runner = new FakeRunner().ThenVersion();
        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, targetFormat, verify: true));
        var call = Assert.Single(runner.Calls);
        Assert.Equal(new[] { "--version" }, call.Arguments);
        return error;
    }

    [Fact]
    public async Task Convert_rejects_same_path_existing_destination_and_missing_parent_directory()
    {
        var source = NewSource("data.vhdx", "ORIGINAL");

        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, source, "vhdx"));
        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, Path.Combine(_root, ".", "data.vhdx"), "vhdx"));

        var taken = Path.Combine(_root, "taken.vhdx");
        File.WriteAllText(taken, "KEEP-ME", Utf8);
        ExpectCode("IMAGE_DESTINATION_EXISTS", await ConvertExpectingNoProbe(source, taken, "vhdx"));
        Assert.Equal("KEEP-ME", File.ReadAllText(taken, Utf8));

        var missingParent = await ConvertExpectingNoProbe(source, Path.Combine(_root, "no-such-dir", "out.vhdx"), "vhdx");
        ExpectCode("IMAGE_INVALID_DESTINATION", missingParent);
        Assert.Contains("父目录不存在", missingParent.Message);

        // 源映像始终保持原样。
        Assert.Equal("ORIGINAL", File.ReadAllText(source, Utf8));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));
    }

    [Fact]
    public async Task Convert_rejects_illegal_target_formats_and_mismatched_destination_extensions()
    {
        var source = NewSource("data.vhdx");
        var destination = Path.Combine(_root, "out.vhdx");

        foreach (var bad in new[] { "", "VHDX", "vhd ", "vpc", "iso", "qcow", "raw2" })
        {
            ExpectCode("IMAGE_INVALID_TARGET_FORMAT", await ConvertExpectingNoProbe(source, destination, bad));
        }

        var wrongVhd = await ConvertExpectingNoProbe(source, Path.Combine(_root, "out.vhd"), "vhdx");
        ExpectCode("IMAGE_INVALID_DESTINATION", wrongVhd);
        Assert.Contains("扩展名", wrongVhd.Message);
        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, Path.Combine(_root, "out.qcow2"), "vdi"));
        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, Path.Combine(_root, "out.vhdx.bak"), "vhdx"));
        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, "out.vhdx", "vhdx"));
        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, @"\\server\share\out.vhdx", "vhdx"));
        ExpectCode("IMAGE_INVALID_DESTINATION", await ConvertExpectingNoProbe(source, Path.Combine(_root, "sub") + @"\..\out.vhdx", "vhdx"));

        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));
    }

    [Fact]
    public async Task Convert_checks_free_space_on_the_destination_drive_before_writing_a_raw_target()
    {
        var source = NewSource("plain.img", "0123456789");
        var destination = Path.Combine(_root, "plain-out.raw");
        var impossibleSize = long.MaxValue / 2;
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("raw", impossibleSize)));

        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "raw", verify: true));

        ExpectCode("IMAGE_INSUFFICIENT_SPACE", error);
        Assert.Contains("空间不足", error.Message);
        Assert.Equal(2, runner.Calls.Count);
        Assert.DoesNotContain(runner.Calls, call => call.Arguments[0] == "convert");
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));
        Assert.True(File.Exists(source));
    }

    [Theory]
    [InlineData("corrupt-image.vdi", "raw")]
    [InlineData("wrong-ext.qcow2", "raw")]
    [InlineData("renamed.raw", "vdi")]
    [InlineData("mismatch.vhd", "vhdx")]
    public async Task Inspect_marks_content_extension_mismatch_ineligible(string fileName, string detected)
    {
        var source = NewSource(fileName, "not actually the claimed format");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info(detected, 4096)));
        var info = await NewEngine(runner).InspectAsync(source);
        Assert.True(info.Exists);
        Assert.Equal(detected, info.Format);
        Assert.False(info.Eligible);
        Assert.Contains("不一致", info.Reason);
        Assert.Equal(new[] { "--version" }, runner.Calls[0].Arguments);
        Assert.Equal(new[] { "info", "--output=json", source }, runner.Calls[1].Arguments);
    }

    [Fact]
    public async Task Convert_refuses_mislabeled_or_corrupt_image_without_starting_conversion()
    {
        var source = NewSource("broken.qcow2", "unrecognized bytes");
        var destination = Path.Combine(_root, "out.vhdx");
        var runner = new FakeRunner().ThenVersion().Then(Ok(Info("raw", 4096)));
        var error = await Assert.ThrowsAsync<ImageEngineException>(() => NewEngine(runner).ConvertAsync(source, destination, "vhdx", verify: true));
        ExpectCode("IMAGE_INVALID_SOURCE", error);
        Assert.Contains("不一致", error.Message);
        Assert.Equal(2, runner.Calls.Count);
        Assert.DoesNotContain(runner.Calls, c => c.Arguments[0] == "convert");
        Assert.False(File.Exists(destination));
        Assert.Empty(Directory.GetFiles(_root, "*.partial"));
    }
}
