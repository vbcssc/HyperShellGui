using System.Diagnostics;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using HyperShell.Contracts;
using HyperShell.Images;

namespace HyperShell.Worker;

internal static class Program
{
    static readonly string LogDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "HyperShellGui", "logs");
    static readonly object LogLock = new();
    static void Log(string message)
    {
        try
        {
            Directory.CreateDirectory(LogDir); lock (LogLock) File.AppendAllText(Path.Combine(LogDir, "worker.log"), $"{DateTimeOffset.Now:O} {message}{Environment.NewLine}", Encoding.UTF8);
        }
        catch { }
    }

    static async Task<int> Main(string[] args)
    {
        Dictionary<string, string> opts = new(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i + 1 < args.Length; i += 2) opts[args[i]] = args[i + 1];
        if (!opts.TryGetValue("--pipe", out var pipeName) || !opts.TryGetValue("--token", out var token) || !opts.TryGetValue("--ui-pid", out var pidText) || !int.TryParse(pidText, out var pid)) return 2;
        if (pipeName.Length is < 16 or > 120 || token.Length < 32) return 3;
        Process parent;
        try { parent = Process.GetProcessById(pid); if (parent.HasExited) return 4; } catch { return 4; }
        HostEngine? engine = null; QemuImageEngine? imageEngine = null;
        try
        {
            using var server = new NamedPipeServerStream(pipeName, PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            var accept = server.WaitForConnectionAsync();
            if (await Task.WhenAny(accept, Task.Delay(TimeSpan.FromSeconds(45))) != accept) { Log("accept timeout"); return 5; }
            await accept;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
            var helloRaw = await PipeFraming.ReadMessageAsync(server, timeout.Token);
            if (helloRaw is null) return 6;
            var hello = JsonSerializer.Deserialize<HelloMessage>(helloRaw, JsonDefaults.Options);
            var expected = Encoding.UTF8.GetBytes(token); var actual = Encoding.UTF8.GetBytes(hello?.Token ?? "");
            if (hello is null || hello.Type != "hello" || hello.Protocol != JsonDefaults.ProtocolVersion || !CryptographicOperations.FixedTimeEquals(expected, actual)) { Log("handshake rejected"); await SendControl(server, new { type = "error", errorCode = "HANDSHAKE_REJECTED", errorMessage = "助手握手被拒绝" }); return 7; }
            Log("handshake accepted; starting PowerShell host");
            engine = new HostEngine();
            await engine.StartAsync(CancellationToken.None);
            Log("PowerShell host ready"); imageEngine = new QemuImageEngine(Path.Combine(AppContext.BaseDirectory, "qemu", "qemu-img.exe"), ExpectedQemuImgSha256);
            await PipeFraming.WriteMessageAsync(server, JsonSerializer.Serialize(new { type = "ready", protocol = JsonDefaults.ProtocolVersion }, JsonDefaults.Options));
            var engineRef = engine;
            _ = Task.Run(async () => { try { await parent.WaitForExitAsync(); } catch { } engineRef.Dispose(); Environment.Exit(0); });
            while (true)
            {
                string? raw;
                try { raw = await PipeFraming.ReadMessageAsync(server); } catch (EndOfStreamException) { break; } catch (IOException) { break; }
                if (raw is null) break;
                RequestEnvelope? request = null; ResponseEnvelope response;
                try
                {
                    request = JsonSerializer.Deserialize<RequestEnvelope>(raw, JsonDefaults.Options);
                    if (request is null) throw new JsonException("empty request");
                    if (!RequestValidator.TryValidate(request, out var validationError)) { response = Error(request.RequestId, "VALIDATION_FAILED", validationError); }
                    else response = await DispatchAsync(engine, imageEngine!, request);
                }
                catch (JsonException ex) { response = Error(request?.RequestId ?? "", "VALIDATION_FAILED", "请求格式无效：" + ex.Message); }
                catch (Exception ex) { Log("worker request failure " + ex.GetType().Name + ": " + ex.Message); response = Error(request?.RequestId ?? "", "WORKER_ERROR", "助手内部错误：" + ex.Message); }
                await PipeFraming.WriteMessageAsync(server, JsonSerializer.Serialize(response, JsonDefaults.Options));
            }
            return 0;
        }
        catch (Exception ex) { Log("fatal " + ex.GetType().Name + ": " + ex.Message); return 8; }
        finally { engine?.Dispose(); parent.Dispose(); }
    }

    static async Task SendControl(Stream s, object message) { try { await PipeFraming.WriteMessageAsync(s, JsonSerializer.Serialize(message, JsonDefaults.Options)); } catch { } }
    static ResponseEnvelope Error(string id, string code, string message, bool unknown = false, string? details = null) => new() { RequestId = id, Success = false, ErrorCode = code, ErrorMessage = message, OutcomeUnknown = unknown, TechnicalDetails = details };

    const string ExpectedQemuImgSha256 = "d248c5850385c93e74eeb6d33b86052733d03f4c73c89513757998de0ca00f9a";

    static ResponseEnvelope ImageError(string id, ImageEngineException ex) => Error(id, ex.Code, ex.Message);

    static async Task<ResponseEnvelope> DispatchImageAsync(QemuImageEngine engine, RequestEnvelope request)
    {
        try
        {
            object data;
            switch (request.Operation)
            {
                case OperationId.GetImageConverterStatus: data = await engine.GetStatusAsync(); break;
                case OperationId.InspectImageFile: data = await engine.InspectAsync(ArgReader.String(request.Arguments, "sourcePath") ?? ""); break;
                case OperationId.ConvertImageFile:
                    data = await engine.ConvertAsync(ArgReader.String(request.Arguments, "sourcePath") ?? "", ArgReader.String(request.Arguments, "destinationPath") ?? "", ArgReader.String(request.Arguments, "targetFormat") ?? "", ArgReader.Bool(request.Arguments, "verify") ?? true); break;
                default: return Error(request.RequestId, "VALIDATION_FAILED", "未知映像操作");
            }
            return new ResponseEnvelope { RequestId = request.RequestId, Success = true, Data = JsonSerializer.SerializeToElement(data, JsonDefaults.Options) };
        }
        catch (ImageEngineException ex) { Log("image operation " + request.Operation + " failed " + ex.Code + ": " + ex.Message); return ImageError(request.RequestId, ex); }
        catch (OperationCanceledException) { return Error(request.RequestId, "IMAGE_CANCELLED", "映像操作已取消；不完整的目标不会作为成功结果。"); }
        catch (Exception ex) { Log("image operation failure " + ex.GetType().Name + ": " + ex.Message); return Error(request.RequestId, "IMAGE_ENGINE_ERROR", "映像转换助手内部错误：" + ex.Message); }
    }

    static async Task<ResponseEnvelope> DispatchAsync(HostEngine engine, QemuImageEngine imageEngine, RequestEnvelope request)
    {
        if (request.Operation is OperationId.GetImageConverterStatus or OperationId.InspectImageFile or OperationId.ConvertImageFile) return await DispatchImageAsync(imageEngine, request);
        var hostRequest = JsonSerializer.Serialize(new { id = request.RequestId, op = request.Operation.ToString(), vmId = request.VmId, args = request.Arguments }, JsonDefaults.Options);
        HostReply? reply;
        var timeout = request.Operation is OperationId.ReclaimVmDiskSpace or OperationId.ConvertVmDisk ? TimeSpan.FromHours(6) : TimeSpan.FromMinutes(30);
        try { reply = await engine.CallAsync(hostRequest, timeout); }
        catch (OperationCanceledException) { return Error(request.RequestId, "TIMEOUT_UNCONFIRMED", "PowerShell 宿主长时间未返回，操作可能已由 Hyper-V 接受。请稍后刷新真实状态，不要盲目重复写操作。", true); }
        catch (Exception ex) { return Error(request.RequestId, "BACKEND_UNAVAILABLE", "Hyper-V PowerShell 宿主不可用：" + ex.Message); }
        if (reply is null) return Error(request.RequestId, "BACKEND_UNAVAILABLE", "PowerShell 宿主意外关闭，无法确认操作结果。", RequestValidator.TryValidate(request, out _));
        if (reply.Id != request.RequestId) return Error(request.RequestId, "BACKEND_ERROR", "PowerShell 宿主响应关联失败，结果不确定。", true);
        return new ResponseEnvelope { RequestId = request.RequestId, Success = reply.Ok, ErrorCode = reply.Ok ? null : (reply.ErrorCode ?? "BACKEND_ERROR"), ErrorMessage = reply.Ok ? null : reply.ErrorMessage, TechnicalDetails = reply.TechnicalDetails, Data = reply.Data, OutcomeUnknown = reply.OutcomeUnknown };
    }
}

internal sealed class HelloMessage { public string Type { get; set; } = ""; public string Token { get; set; } = ""; public string Protocol { get; set; } = ""; }
internal sealed class HostReply { public string Id { get; set; } = ""; public bool Ok { get; set; } public string? ErrorCode { get; set; } public string? ErrorMessage { get; set; } public string? TechnicalDetails { get; set; } public JsonElement? Data { get; set; } public bool OutcomeUnknown { get; set; } }

internal sealed class HostEngine : IDisposable
{
    readonly SemaphoreSlim _gate = new(1, 1);
    Process? _process; StreamWriter? _stdin; StreamReader? _stdout; Task? _stderrDrain;

    public async Task StartAsync(CancellationToken ct)
    {
        var exe = Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
        var script = Path.Combine(AppContext.BaseDirectory, "HyperShell.Host.ps1");
        if (!File.Exists(exe)) throw new FileNotFoundException("找不到 Windows PowerShell 5.1", exe);
        if (!File.Exists(script)) throw new FileNotFoundException("找不到 PowerShell 宿主脚本", script);
        var psi = new ProcessStartInfo(exe) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true, StandardOutputEncoding = new UTF8Encoding(false), StandardErrorEncoding = new UTF8Encoding(false) };
        psi.ArgumentList.Add("-NoLogo"); psi.ArgumentList.Add("-NoProfile"); psi.ArgumentList.Add("-NonInteractive"); psi.ArgumentList.Add("-ExecutionPolicy"); psi.ArgumentList.Add("Bypass"); psi.ArgumentList.Add("-File"); psi.ArgumentList.Add(script);
        _process = new Process { StartInfo = psi, EnableRaisingEvents = true };
        if (!_process.Start()) throw new InvalidOperationException("无法启动 Windows PowerShell");
        _stdin = _process.StandardInput; _stdout = _process.StandardOutput; _stdin.AutoFlush = true; _stderrDrain = Task.Run(async () => { try { while (await _process.StandardError.ReadLineAsync() is not null) { } } catch { } });
        var readyLine = await _stdout.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(40), ct);
        if (readyLine is null) throw new InvalidOperationException("PowerShell 宿主未发送就绪状态");
        using var doc = JsonDocument.Parse(readyLine); var root = doc.RootElement;
        if (!root.TryGetProperty("ready", out var r) || !r.GetBoolean()) { string msg = root.TryGetProperty("errorMessage", out var em) ? em.GetString() ?? "" : "模块加载失败"; throw new InvalidOperationException(msg); }
    }

    public async Task<HostReply?> CallAsync(string requestJson, TimeSpan timeout)
    {
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_process is null || _process.HasExited || _stdin is null || _stdout is null) throw new InvalidOperationException("PowerShell 宿主未运行");
            await _stdin.WriteLineAsync(requestJson).ConfigureAwait(false);
            using var timeoutCts = new CancellationTokenSource(timeout);
            var line = await _stdout.ReadLineAsync().WaitAsync(timeout, timeoutCts.Token).ConfigureAwait(false);
            if (line is null) return null;
            return JsonSerializer.Deserialize<HostReply>(line, JsonDefaults.Options);
        }
        catch (Exception ex) when (ex is TimeoutException or OperationCanceledException) { Dispose(); throw new OperationCanceledException(); }
        finally { _gate.Release(); }
    }

    public void Dispose()
    {
        try { if (_stdin is not null) _stdin.Close(); } catch { }
        try { if (_process is { HasExited: false }) { if (!_process.WaitForExit(1200)) _process.Kill(); } } catch { }
        try { _process?.Dispose(); } catch { } _process = null; _stdin = null; _stdout = null;
    }
}

