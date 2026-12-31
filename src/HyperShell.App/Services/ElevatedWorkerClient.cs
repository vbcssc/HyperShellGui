using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text.Json;
using HyperShell.Contracts;

namespace HyperShell.App.Services;

public sealed class ElevatedWorkerClient : IBackendClient
{
    readonly SemaphoreSlim _gate = new(1, 1);
    NamedPipeClientStream? _pipe;
    Process? _worker;
    public string ModeName => "本机 Hyper-V · 管理员助手";
    public bool IsConnected { get; private set; }

    public async Task ConnectAsync(CancellationToken ct = default)
    {
        if (IsConnected) return;
        var dir = AppContext.BaseDirectory;
        var workerExe = Path.Combine(dir, "HyperShell.Worker.exe");
        if (!File.Exists(workerExe)) throw new WorkerStartException("WORKER_MISSING", "发布目录中缺少 HyperShell.Worker.exe，请重新构建或使用 --demo 体验界面。");
        var pipeName = "HyperShellGui-" + Guid.NewGuid().ToString("N");
        var token = Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)).Replace("+", "A").Replace("/", "B").TrimEnd('=');
        try
        {
            // The GUI manifest requests elevation up front; the helper inherits that same elevated token without a second UAC prompt.
            var psi = new ProcessStartInfo(workerExe) { UseShellExecute = false, CreateNoWindow = true, Arguments = $"--pipe {pipeName} --token {token} --ui-pid {Environment.ProcessId}", WorkingDirectory = dir, WindowStyle = ProcessWindowStyle.Hidden };
            _worker = Process.Start(psi) ?? throw new WorkerStartException("WORKER_START", "无法启动管理员助手进程。");
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { throw new WorkerStartException("UAC_DECLINED", "未获得管理员授权。点击“重试连接”可再次请求 UAC；界面不会在未授权时假装已连接。"); }
        catch (Win32Exception ex) { throw new WorkerStartException("WORKER_START", "启动管理员助手失败：" + ex.Message); }

        var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
        try
        {
            using var connectCts = CancellationTokenSource.CreateLinkedTokenSource(ct); connectCts.CancelAfter(TimeSpan.FromSeconds(180));
            await pipe.ConnectAsync(connectCts.Token).ConfigureAwait(false);
            await PipeFraming.WriteMessageAsync(pipe, JsonSerializer.Serialize(new { type = "hello", token, protocol = JsonDefaults.ProtocolVersion }, JsonDefaults.Options), connectCts.Token).ConfigureAwait(false);
            var raw = await PipeFraming.ReadMessageAsync(pipe, connectCts.Token).ConfigureAwait(false) ?? throw new WorkerStartException("WORKER_START", "管理员助手在握手时关闭了连接。");
            using var doc = JsonDocument.Parse(raw); var root = doc.RootElement;
            var type = root.TryGetProperty("type", out var t) ? t.GetString() : null;
            if (type != "ready") { var msg = root.TryGetProperty("errorMessage", out var em) ? em.GetString() : "握手失败"; throw new WorkerStartException("WORKER_START", msg ?? "管理员助手握手失败。"); }
            _pipe = pipe; IsConnected = true;
        }
        catch (OperationCanceledException) { SafeClose(pipe); throw new WorkerStartException("WORKER_TIMEOUT", "等待管理员助手连接超时。请确认 UAC 窗口是否仍在等待。"); }
        catch (IOException ex) { SafeClose(pipe); throw new WorkerStartException("WORKER_START", "连接管理员助手失败：" + ex.Message); }
    }

    static void SafeClose(IDisposable resource) { try { resource.Dispose(); } catch { } }

    public async Task<ResponseEnvelope> SendAsync(RequestEnvelope request, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(request.RequestId)) request.RequestId = Guid.NewGuid().ToString("N");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!IsConnected || _pipe is null) return Fail(request.RequestId, "NOT_CONNECTED", "尚未连接管理员助手。");
            try
            {
                await PipeFraming.WriteMessageAsync(_pipe, JsonSerializer.Serialize(request, JsonDefaults.Options), ct).ConfigureAwait(false);
                var raw = await PipeFraming.ReadMessageAsync(_pipe, ct).ConfigureAwait(false);
                if (raw is null) { IsConnected = false; return Fail(request.RequestId, "NOT_CONNECTED", "管理员助手已断开。点击“重试连接”。"); }
                return JsonSerializer.Deserialize<ResponseEnvelope>(raw, JsonDefaults.Options) ?? Fail(request.RequestId, "WORKER_ERROR", "管理员助手返回了空响应。");
            }
            catch (IOException ex) { IsConnected = false; return Fail(request.RequestId, "NOT_CONNECTED", "与管理员助手的连接已断开：" + ex.Message); }
            catch (JsonException ex) { return Fail(request.RequestId, "WORKER_ERROR", "无法解析管理员助手响应：" + ex.Message); }
        }
        finally { _gate.Release(); }
    }

    static ResponseEnvelope Fail(string id, string code, string message) => new() { RequestId = id, Success = false, ErrorCode = code, ErrorMessage = message };

    public async ValueTask DisposeAsync()
    {
        IsConnected = false; try { _pipe?.Dispose(); } catch { } _pipe = null;
        if (_worker is not null) { try { await _worker.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false); } catch { } try { _worker.Dispose(); } catch { } _worker = null; }
        _gate.Dispose();
    }
}

