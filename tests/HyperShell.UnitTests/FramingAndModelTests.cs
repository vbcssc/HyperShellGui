using System.Buffers.Binary;
using System.Text;
using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class FramingAndModelTests
{
    [Fact] public async Task Framed_messages_preserve_unicode_and_order()
    {
        using var ms = new MemoryStream();
        await PipeFraming.WriteMessageAsync(ms, "{\"message\":\"启动成功\"}"); await PipeFraming.WriteMessageAsync(ms, "{\"ok\":true}"); ms.Position = 0;
        Assert.Equal("{\"message\":\"启动成功\"}", await PipeFraming.ReadMessageAsync(ms)); Assert.Equal("{\"ok\":true}", await PipeFraming.ReadMessageAsync(ms)); Assert.Null(await PipeFraming.ReadMessageAsync(ms));
    }

    [Fact] public async Task Framing_writes_little_endian_byte_length_prefix_excluding_header()
    {
        using var ms = new MemoryStream(); await PipeFraming.WriteMessageAsync(ms, "abc"); var bytes = ms.ToArray(); Assert.Equal(7, bytes.Length); Assert.Equal(3, BinaryPrimitives.ReadInt32LittleEndian(bytes)); Assert.Equal("abc", Encoding.UTF8.GetString(bytes, 4, 3));
    }

    [Theory] [InlineData(0)] [InlineData(-1)] [InlineData(8 * 1024 * 1024 + 1)] [InlineData(int.MaxValue)]
    public async Task Malformed_peer_length_is_rejected_before_allocation(int length)
    { using var ms = new MemoryStream(); var h = new byte[4]; BinaryPrimitives.WriteInt32LittleEndian(h, length); ms.Write(h); ms.Position = 0; await Assert.ThrowsAsync<InvalidDataException>(() => PipeFraming.ReadMessageAsync(ms)); }

    [Fact] public async Task Truncated_header_or_payload_throws()
    {
        await Assert.ThrowsAsync<EndOfStreamException>(() => PipeFraming.ReadMessageAsync(new MemoryStream(new byte[] { 1, 2 })));
        await Assert.ThrowsAsync<EndOfStreamException>(() => PipeFraming.ReadMessageAsync(new MemoryStream(new byte[] { 5, 0, 0, 0, 65 })));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PipeFraming.WriteMessageAsync(new MemoryStream(), ""));
        await Assert.ThrowsAsync<InvalidOperationException>(() => PipeFraming.WriteMessageAsync(new MemoryStream(), new string('x', PipeFraming.MaxFrameBytes + 1)));
    }

    [Fact] public async Task Cancellation_is_honored()
    { using var ms = new MemoryStream(); using var cts = new CancellationTokenSource(); cts.Cancel(); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PipeFraming.WriteMessageAsync(ms, "x", cts.Token)); await Assert.ThrowsAnyAsync<OperationCanceledException>(() => PipeFraming.ReadMessageAsync(ms, cts.Token)); }

    [Fact] public void Models_round_trip_as_camel_case_with_string_enums()
    {
        var id = Guid.NewGuid(); var model = new VmDetail { Id = id, Name = "演示-测试", State = VmPowerState.PausedCritical, RawState = "PausedCritical", Memory = new VmMemoryInfo { DynamicEnabled = true, StartupBytes = 1073741824, BufferPercent = 20 }, Notes = "中文 \"quoted\"" };
        var json = JsonSerializer.Serialize(model, JsonDefaults.Options); Assert.Contains("\"state\":\"PausedCritical\"", json); Assert.Contains("\"dynamicEnabled\":true", json); Assert.Contains("\"id\":\"" + id, json); Assert.Contains("\"memoryDemandBytes\"", json);
        var back = JsonSerializer.Deserialize<VmDetail>(json, JsonDefaults.Options)!; Assert.Equal(id, back.Id); Assert.Equal(VmPowerState.PausedCritical, back.State); Assert.Equal(model.Memory.StartupBytes, back.Memory.StartupBytes); Assert.Equal(model.Notes, back.Notes);
    }

    [Fact] public void Envelope_round_trip_keeps_typed_arguments()
    {
        var r = new RequestEnvelope { RequestId = "r1", Operation = OperationId.SetVmMemory, VmId = Guid.NewGuid().ToString(), Arguments = JsonSerializer.SerializeToElement(new { dynamic = true, startupMB = 1024 }).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) };
        var back = JsonSerializer.Deserialize<RequestEnvelope>(JsonSerializer.Serialize(r, JsonDefaults.Options), JsonDefaults.Options)!; Assert.Equal(OperationId.SetVmMemory, back.Operation); Assert.Equal("1024", ArgReader.Int(back.Arguments, "startupMB")?.ToString()); Assert.True(ArgReader.Bool(back.Arguments, "dynamic"));
    }

    [Fact] public void Host_metric_frame_with_iso_timestamp_deserializes_to_typed_result()
    {
        var vmId = Guid.NewGuid();
        var json = "{\"samples\":[{\"vmId\":\"" + vmId + "\",\"sample\":{\"timestamp\":\"2026-12-29T23:15:04.1234567+08:00\",\"cpuPercent\":null,\"assignedMemoryBytes\":134217728,\"demandMemoryBytes\":0,\"diskReadBytesPerSec\":null,\"diskWriteBytesPerSec\":12.5,\"networkBytesPerSec\":0,\"heartbeat\":\"OK\"}}]}";
        var result = JsonSerializer.Deserialize<MetricsResult>(json, JsonDefaults.Options)!; var row = Assert.Single(result.Samples); Assert.Equal(vmId, row.VmId); Assert.Equal(DateTimeOffset.Parse("2026-12-29T23:15:04.1234567+08:00"), row.Sample.Timestamp); Assert.Null(row.Sample.CpuPercent); Assert.Equal(12.5, row.Sample.DiskWriteBytesPerSec); Assert.Equal("OK", row.Sample.Heartbeat);
        var oldPS51ObjectShape = "{\"samples\":[{\"vmId\":\"" + vmId + "\",\"sample\":{\"timestamp\":{\"Ticks\":123},\"cpuPercent\":1}}]}";
        Assert.Throws<JsonException>(() => JsonSerializer.Deserialize<MetricsResult>(oldPS51ObjectShape, JsonDefaults.Options));
    }

}

