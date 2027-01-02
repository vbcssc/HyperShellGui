using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class DiskImageContractTests
{
    const string SourceWithApostrophe = @"D:\Lab VMs\Data's disk.qcow2";
    const string PlainSource = @"D:\Lab\data.qcow2";

    static readonly string[] ForbiddenPreviewTokens = { "Get-VM", "$vm", "Remove-Item", "DeleteSource", "Format-Volume" };

    static RequestEnvelope Req(OperationId op, object? args = null, string? vmId = null)
    {
        Dictionary<string, JsonElement>? typed = args is null ? null : JsonSerializer.SerializeToElement(args, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone());
        return new RequestEnvelope { RequestId = "image-test", Operation = op, VmId = vmId, Arguments = typed };
    }

    static bool ValidInspect(object args) => RequestValidator.TryValidate(Req(OperationId.InspectImageFile, args), out _);
    static bool ValidConvert(object args) => RequestValidator.TryValidate(Req(OperationId.ConvertImageFile, args), out _);

    static void AssertNoForbiddenPreviewTokens(string text)
    {
        foreach (var token in ForbiddenPreviewTokens) Assert.DoesNotContain(token, text, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Image_operations_are_appended_host_level_entries_with_declared_titles_kinds_and_risks()
    {
        var status = OperationCatalog.Get(OperationId.GetImageConverterStatus);
        Assert.Equal("读取映像转换引擎状态", status.Title); Assert.Equal(OpKind.Read, status.Kind); Assert.Equal(RiskLevel.ReadOnly, status.Risk); Assert.Empty(status.AllowedVmStates);
        var inspect = OperationCatalog.Get(OperationId.InspectImageFile);
        Assert.Equal("检测独立磁盘映像", inspect.Title); Assert.Equal(OpKind.Read, inspect.Kind); Assert.Equal(RiskLevel.ReadOnly, inspect.Risk); Assert.Empty(inspect.AllowedVmStates);
        var convert = OperationCatalog.Get(OperationId.ConvertImageFile);
        Assert.Equal("转换独立磁盘映像", convert.Title); Assert.Equal(OpKind.Write, convert.Kind); Assert.Equal(RiskLevel.Normal, convert.Risk); Assert.Empty(convert.AllowedVmStates);
        Assert.Equal(new[] { OperationId.GetDiskConversionRecovery, OperationId.GetImageConverterStatus, OperationId.InspectImageFile, OperationId.ConvertImageFile }, Enum.GetValues<OperationId>().TakeLast(4));
    }

    [Theory]
    [InlineData(@"D:\Lab\data.vhdx")]
    [InlineData(@"D:\Lab\legacy.vhd")]
    [InlineData(@"D:\Lab\disk.vdi")]
    [InlineData(@"E:\Images\disk.vmdk")]
    [InlineData(@"E:\Images\cloud.QCOW2")]
    [InlineData(@"E:\Images\dump.raw")]
    [InlineData(@"E:\Images\sdcard.IMG")]
    public void Inspect_accepts_local_images_with_any_supported_extension_in_any_case(string source)
    {
        Assert.True(RequestValidator.TryValidate(Req(OperationId.InspectImageFile, new { sourcePath = source }), out var error), error);
    }

    [Fact]
    public void Inspect_rejects_missing_wrong_typed_extra_unc_relative_and_traversal_arguments()
    {
        Assert.False(ValidInspect(new { }));
        Assert.False(ValidInspect(new { path = @"D:\Lab\data.vhdx" }));
        Assert.False(ValidInspect(new { sourcePath = @"D:\Lab\data.vhdx", format = "vhdx" }));
        Assert.False(ValidInspect(new { sourcePath = @"D:\Lab\data.vhdx", options = "-o backing_file=x" }));
        Assert.False(ValidInspect(new { sourcePath = @"D:\Lab\data.vhdx", deleteSource = true }));
        Assert.False(ValidInspect(new { sourcePath = @"\\server\share\data.vhdx" }));
        Assert.False(ValidInspect(new { sourcePath = @"//server/share/data.vhdx" }));
        Assert.False(ValidInspect(new { sourcePath = @"D:\Lab\..\data.vhdx" }));
        Assert.False(ValidInspect(new { sourcePath = @"relative\data.vhdx" }));
        Assert.False(ValidInspect(new { sourcePath = @"D:\Lab\data.iso" }));
        Assert.False(ValidInspect(new { sourcePath = @"D:\Lab\data" }));
        Assert.False(ValidInspect(new { sourcePath = "" }));
        Assert.False(ValidInspect(new { sourcePath = 42 }));
        var nullArgs = new RequestEnvelope { RequestId = "image-test", Operation = OperationId.InspectImageFile, VmId = null, Arguments = null };
        Assert.False(RequestValidator.TryValidate(nullArgs, out _));
    }

    [Theory]
    [InlineData("vhdx", @"D:\Lab\out.vhdx", true)]
    [InlineData("vhdx", @"D:\Lab\out.vhdx", false)]
    [InlineData("vhd", @"D:\Lab\out.vhd", true)]
    [InlineData("vdi", @"E:\Out Pool\out.vdi", false)]
    [InlineData("vmdk", @"E:\Out Pool\out.VMDK", true)]
    [InlineData("qcow2", @"D:\Lab\out.qcow2", true)]
    [InlineData("raw", @"D:\Lab\out.raw", false)]
    [InlineData("raw", @"D:\Lab\out.img", true)]
    public void Convert_accepts_each_of_the_six_targets_with_matching_extension_and_bool_verify(string targetFormat, string destination, bool verify)
    {
        var request = Req(OperationId.ConvertImageFile, new { sourcePath = SourceWithApostrophe, destinationPath = destination, targetFormat, verify });
        Assert.True(RequestValidator.TryValidate(request, out var error), error);
    }

    [Fact]
    public void Convert_rejects_unknown_targets_mismatched_extensions_missing_or_non_bool_verify_and_injected_arguments()
    {
        const string s = PlainSource;
        // targetFormat 只接受六个小写规范值
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "VHDX", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "Vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhd", targetFormat = "vpc", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.qcow", targetFormat = "qcow", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.ova", targetFormat = "ova", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx ", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = 1, verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", verify = true }));
        // destinationPath 扩展名必须与 targetFormat 精确对应
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhd", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhd", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.qcow2", targetFormat = "raw", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.raw", targetFormat = "qcow2", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.img", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vmdk", targetFormat = "vdi", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx.gz", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out", targetFormat = "vhdx", verify = true }));
        // verify 必填且必须是 JSON bool
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx" }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = "true" }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = "True" }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = 1 }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = (bool?)null }));
        // sourcePath 与 destinationPath 必须是本机绝对路径，源扩展名必须受支持
        Assert.False(ValidConvert(new { destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = @"\\server\share\data.qcow2", destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = @"D:\Lab\..\data.qcow2", destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"\\server\share\out.vhdx", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\..\out.vhdx", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"relative\out.vhdx", targetFormat = "vhdx", verify = true }));
        Assert.False(ValidConvert(new { sourcePath = @"D:\Lab\data.iso", destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true }));
        // 额外参数：任意 qemu 选项、脚本或删除源一类参数都必须被拒绝
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, options = "-o size=1G -c" }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, qemuArgs = new[] { "-c", "-o", "size=1G" } }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, script = @"Remove-Item C:\ -Recurse" }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, deleteSource = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, compression = true }));
        Assert.False(ValidConvert(new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, vmId = Guid.NewGuid().ToString() }));
        var wrongCase = Req(OperationId.ConvertImageFile, new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true }); wrongCase.Arguments = new Dictionary<string, JsonElement> { ["SourcePath"] = JsonSerializer.SerializeToElement(s), ["destinationPath"] = JsonSerializer.SerializeToElement(@"D:\Lab\out.vhdx"), ["targetFormat"] = JsonSerializer.SerializeToElement("vhdx"), ["verify"] = JsonSerializer.SerializeToElement(true) }; Assert.False(RequestValidator.TryValidate(wrongCase, out _));
        var extra = Req(OperationId.ConvertImageFile, new { sourcePath = s, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = true, options = "-o size=1G" });
        Assert.False(RequestValidator.TryValidate(extra, out var extraError));
        Assert.Contains("不接受", extraError);
    }

    [Fact]
    public void Host_level_image_operations_do_not_need_a_vm_guid_while_vm_disk_conversion_still_does()
    {
        var convert = Req(OperationId.ConvertImageFile, new { sourcePath = PlainSource, destinationPath = @"D:\Lab\out.vhdx", targetFormat = "vhdx", verify = false });
        Assert.Null(convert.VmId);
        Assert.True(RequestValidator.TryValidate(convert, out var error), error);
        convert.VmId = "not-a-guid";
        Assert.True(RequestValidator.TryValidate(convert, out var ignoredError), ignoredError);
        var inspect = Req(OperationId.InspectImageFile, new { sourcePath = PlainSource });
        Assert.True(RequestValidator.TryValidate(inspect, out var inspectError), inspectError);
        var legacy = Req(OperationId.ConvertVmDisk, new { path = @"C:\Lab\disk.vhdx", destinationPath = @"C:\Lab\out.vhdx", vhdType = "Fixed", switchToConverted = false });
        legacy.VmId = null;
        Assert.False(RequestValidator.TryValidate(legacy, out var vmError));
        Assert.Contains("GUID", vmError);
    }

    [Fact]
    public void Engine_status_query_is_host_level_argument_free_and_tolerates_null_arguments()
    {
        var none = Req(OperationId.GetImageConverterStatus);
        Assert.Null(none.Arguments);
        Assert.True(RequestValidator.TryValidate(none, out var error), error);
        var empty = Req(OperationId.GetImageConverterStatus, new { });
        Assert.True(RequestValidator.TryValidate(empty, out var emptyError), emptyError);
        var withArg = Req(OperationId.GetImageConverterStatus, new { enginePath = @"C:\Tools\qemu-img.exe" });
        Assert.False(RequestValidator.TryValidate(withArg, out var argError));
        Assert.Contains("不接受", argError);
        var withBool = Req(OperationId.GetImageConverterStatus, new { force = true });
        Assert.False(RequestValidator.TryValidate(withBool, out _));
        var convertNullArgs = new RequestEnvelope { RequestId = "image-test", Operation = OperationId.ConvertImageFile, VmId = null, Arguments = null };
        Assert.False(RequestValidator.TryValidate(convertNullArgs, out _));
    }

    [Fact]
    public void Preview_uses_qemu_img_terms_with_quoted_paths_and_never_touches_vms_or_the_source()
    {
        var args = Req(OperationId.ConvertImageFile, new { sourcePath = @"D:\Lab VMs\Data's disk.vmdk", destinationPath = @"E:\Out\New's disk.vhdx", targetFormat = "vhdx", verify = true }).Arguments;
        var text = PreviewBuilder.Build(OperationId.ConvertImageFile, null, args);
        Assert.Contains("qemu-img convert -f <检测到的源格式> -O 'vhdx'", text);
        Assert.DoesNotContain(" -p ", text);
        Assert.Contains("qemu-img info --output=json", text);
        Assert.Contains(".hsg-img-GUID.partial", text);
        Assert.Contains(@"'D:\Lab VMs\Data''s disk.vmdk'", text);
        Assert.Contains(@"'E:\Out\New''s disk.vhdx'", text);
        Assert.Contains("暂存", text);
        Assert.Contains("源文件保留", text);
        Assert.Contains("qemu-img compare", text);
        Assert.Contains("verify=true", text);
        Assert.Contains("不调用 Hyper-V", text);
        Assert.DoesNotContain("未进行完整内容比较", text);
        AssertNoForbiddenPreviewTokens(text);
        var withVm = PreviewBuilder.Build(OperationId.ConvertImageFile, Guid.NewGuid().ToString(), args);
        AssertNoForbiddenPreviewTokens(withVm);
    }

    [Fact]
    public void Preview_maps_vhd_to_qemu_vpc_and_states_when_no_deep_verify_happens()
    {
        var args = Req(OperationId.ConvertImageFile, new { sourcePath = @"D:\Lab\images\legacy source.vmdk", destinationPath = @"E:\Out\Legacy Copy.vhd", targetFormat = "vhd", verify = false }).Arguments;
        var text = PreviewBuilder.Build(OperationId.ConvertImageFile, null, args);
        Assert.Contains("qemu-img convert -f <检测到的源格式> -O 'vpc'", text);
        Assert.DoesNotContain(" -p ", text);
        Assert.Contains(".hsg-img-GUID.partial", text);
        Assert.Contains(@"'D:\Lab\images\legacy source.vmdk'", text);
        Assert.Contains(@"'E:\Out\Legacy Copy.vhd'", text);
        Assert.Contains("未进行完整内容比较", text);
        Assert.Contains("verify=false", text);
        Assert.DoesNotContain("qemu-img compare", text);
        AssertNoForbiddenPreviewTokens(text);
    }

    [Fact]
    public void Preview_for_engine_status_and_image_inspection_are_read_only_notes_without_vm_access()
    {
        var id = Guid.NewGuid().ToString();
        var statusText = PreviewBuilder.Build(OperationId.GetImageConverterStatus, id, null);
        Assert.Contains("只读", statusText);
        Assert.Contains("qemu-img --version", statusText);
        AssertNoForbiddenPreviewTokens(statusText);
        var inspectArgs = Req(OperationId.InspectImageFile, new { sourcePath = @"D:\Lab VMs\Data's.img" }).Arguments;
        var inspectText = PreviewBuilder.Build(OperationId.InspectImageFile, id, inspectArgs);
        Assert.Contains("只读", inspectText);
        Assert.Contains("qemu-img info", inspectText);
        Assert.Contains(@"'D:\Lab VMs\Data''s.img'", inspectText);
        AssertNoForbiddenPreviewTokens(inspectText);
    }

    [Fact]
    public void Engine_status_and_file_inspection_models_round_trip_through_json()
    {
        var status = new ImageConverterStatus { EngineName = "qemu-img", Available = true, EngineVersion = "9.1.0", Message = "已检测到 qemu-img", SourceFormats = new[] { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw", "img" }, TargetFormats = new[] { "vhdx", "vhd", "vdi", "vmdk", "qcow2", "raw" }, DeepVerificationAvailable = true };
        var statusJson = JsonSerializer.Serialize(status, JsonDefaults.Options);
        Assert.Contains(@"""engineName"":""qemu-img""", statusJson);
        Assert.Contains(@"""deepVerificationAvailable"":true", statusJson);
        var statusBack = JsonSerializer.Deserialize<ImageConverterStatus>(statusJson, JsonDefaults.Options)!;
        Assert.Equal("qemu-img", statusBack.EngineName); Assert.True(statusBack.Available); Assert.Equal("9.1.0", statusBack.EngineVersion); Assert.Equal("已检测到 qemu-img", statusBack.Message);
        Assert.Equal(new[] { "vhd", "vhdx", "vdi", "vmdk", "qcow2", "raw", "img" }, statusBack.SourceFormats); Assert.Equal(new[] { "vhdx", "vhd", "vdi", "vmdk", "qcow2", "raw" }, statusBack.TargetFormats);
        Assert.True(statusBack.DeepVerificationAvailable);
        var statusDefaults = new ImageConverterStatus();
        Assert.Equal("qemu-img", statusDefaults.EngineName); Assert.False(statusDefaults.Available); Assert.Equal("", statusDefaults.EngineVersion); Assert.Equal("", statusDefaults.Message); Assert.Empty(statusDefaults.SourceFormats); Assert.Empty(statusDefaults.TargetFormats); Assert.False(statusDefaults.DeepVerificationAvailable);
        var info = new ImageFileInfo { Path = @"D:\Lab\data.qcow2", Exists = true, Format = "qcow2", VirtualSizeBytes = 68719476736L, ActualSizeBytes = 28700000000L, HasBackingFile = true, Encrypted = false, Eligible = true, Reason = "可转换", EngineVersion = "9.1.0" };
        var infoBack = JsonSerializer.Deserialize<ImageFileInfo>(JsonSerializer.Serialize(info, JsonDefaults.Options), JsonDefaults.Options)!;
        Assert.Equal(@"D:\Lab\data.qcow2", infoBack.Path); Assert.True(infoBack.Exists); Assert.Equal("qcow2", infoBack.Format); Assert.Equal(68719476736L, infoBack.VirtualSizeBytes); Assert.Equal(28700000000L, infoBack.ActualSizeBytes); Assert.True(infoBack.HasBackingFile); Assert.False(infoBack.Encrypted); Assert.True(infoBack.Eligible); Assert.Equal("可转换", infoBack.Reason); Assert.Equal("9.1.0", infoBack.EngineVersion);
        var infoDefaults = new ImageFileInfo();
        Assert.Equal("", infoDefaults.Path); Assert.False(infoDefaults.Exists); Assert.Equal("", infoDefaults.Format); Assert.Equal(0L, infoDefaults.VirtualSizeBytes); Assert.Equal(0L, infoDefaults.ActualSizeBytes); Assert.False(infoDefaults.HasBackingFile); Assert.False(infoDefaults.Encrypted); Assert.False(infoDefaults.Eligible); Assert.Equal("", infoDefaults.Reason); Assert.Equal("", infoDefaults.EngineVersion);
    }

    [Fact]
    public void Conversion_result_round_trips_and_never_carries_a_vm_id()
    {
        var result = new ImageConversionResult { Message = "转换完成", SourcePath = @"D:\Lab VMs\data.vmdk", DestinationPath = @"E:\Out\data.vhdx", SourceFormat = "vmdk", TargetFormat = "vhdx", VirtualSizeBytes = 68719476736L, SourceActualBytes = 28700000000L, DestinationActualBytes = 26500000000L, SourceRetained = true, DeepVerified = true, EngineVersion = "9.1.0" };
        var json = JsonSerializer.Serialize(result, JsonDefaults.Options);
        Assert.Contains(@"""sourceRetained"":true", json);
        Assert.Contains(@"""deepVerified"":true", json);
        Assert.DoesNotContain("vmId", json, StringComparison.OrdinalIgnoreCase);
        var back = JsonSerializer.Deserialize<ImageConversionResult>(json, JsonDefaults.Options)!;
        Assert.Equal("转换完成", back.Message); Assert.Equal(result.SourcePath, back.SourcePath); Assert.Equal(result.DestinationPath, back.DestinationPath); Assert.Equal("vmdk", back.SourceFormat); Assert.Equal("vhdx", back.TargetFormat);
        Assert.Equal(68719476736L, back.VirtualSizeBytes); Assert.Equal(28700000000L, back.SourceActualBytes); Assert.Equal(26500000000L, back.DestinationActualBytes); Assert.True(back.SourceRetained); Assert.True(back.DeepVerified); Assert.Equal("9.1.0", back.EngineVersion);
        var defaults = new ImageConversionResult();
        Assert.Equal("", defaults.Message); Assert.Equal("", defaults.SourcePath); Assert.Equal("", defaults.DestinationPath); Assert.Equal("", defaults.SourceFormat); Assert.Equal("", defaults.TargetFormat); Assert.Equal(0L, defaults.VirtualSizeBytes); Assert.Equal(0L, defaults.SourceActualBytes); Assert.Equal(0L, defaults.DestinationActualBytes); Assert.False(defaults.SourceRetained); Assert.False(defaults.DeepVerified); Assert.Equal("", defaults.EngineVersion);
    }
}
