using System.Buffers.Binary;

namespace HyperShell.Contracts;

public static class PipeFraming
{
    public const int MaxFrameBytes = 8 * 1024 * 1024;

    public static async Task WriteMessageAsync(Stream stream, string json, CancellationToken ct = default)
    {
        var payload = System.Text.Encoding.UTF8.GetBytes(json);
        if (payload.Length == 0 || payload.Length > MaxFrameBytes) throw new InvalidOperationException("消息长度越界");
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<string?> ReadMessageAsync(Stream stream, CancellationToken ct = default)
    {
        var header = new byte[4];
        var first = await stream.ReadAsync(header.AsMemory(0, 1), ct).ConfigureAwait(false);
        if (first == 0) return null;
        await stream.ReadExactlyAsync(header.AsMemory(1, 3), ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length <= 0 || length > MaxFrameBytes) throw new InvalidDataException("消息长度无效");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        return System.Text.Encoding.UTF8.GetString(payload);
    }
}

