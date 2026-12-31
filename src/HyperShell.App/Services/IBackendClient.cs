using HyperShell.Contracts;

namespace HyperShell.App.Services;

public interface IBackendClient : IAsyncDisposable
{
    string ModeName { get; }
    bool IsConnected { get; }
    Task ConnectAsync(CancellationToken ct = default);
    Task<ResponseEnvelope> SendAsync(RequestEnvelope request, CancellationToken ct = default);
}

public sealed class WorkerStartException : Exception
{
    public string Code { get; }
    public WorkerStartException(string code, string message) : base(message) { Code = code; }
}

