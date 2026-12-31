using System.Text.Json;
using HyperShell.Contracts;
using Xunit;

namespace HyperShell.UnitTests;

public class UsbForwardingContractTests
{
    static RequestEnvelope Req(OperationId op, object? args = null, string? vmId = null) => new() { RequestId = "usb-test", Operation = op, VmId = vmId ?? Guid.NewGuid().ToString(), Arguments = args is null ? null : JsonSerializer.SerializeToElement(args, JsonDefaults.Options).EnumerateObject().ToDictionary(p => p.Name, p => p.Value.Clone()) };
    static object EnableArgs(string host = "192.0.2.39", int port = 22, string user = "developer", string key = @"C:\Users\developer\.ssh\id_ed25519") => new { sshHost = host, sshPort = port, sshUser = user, keyPath = key };

    [Fact] public void Usb_operations_are_declared_with_explicit_risk_and_state()
    {
        Assert.Equal(OpKind.Read, OperationCatalog.Get(OperationId.GetVmUsbForwarding).Kind);
        foreach (var op in new[] { OperationId.EnableVmUsbForwarding, OperationId.DisableVmUsbForwarding, OperationId.AttachVmUsbDevice, OperationId.ReleaseVmUsbDevice }) Assert.Equal(OpKind.Write, OperationCatalog.Get(op).Kind);
        Assert.Equal(RiskLevel.Disruptive, OperationCatalog.Get(OperationId.AttachVmUsbDevice).Risk);
        Assert.Equal(new[] { "Running" }, OperationCatalog.Get(OperationId.EnableVmUsbForwarding).AllowedVmStates);
        Assert.Equal(new[] { "Running" }, OperationCatalog.Get(OperationId.AttachVmUsbDevice).AllowedVmStates);
    }

    [Fact] public void Enable_accepts_key_based_local_profile_without_password_fields()
    {
        Assert.True(RequestValidator.TryValidate(Req(OperationId.EnableVmUsbForwarding, EnableArgs()), out _));
        Assert.True(RequestValidator.TryValidate(Req(OperationId.EnableVmUsbForwarding, EnableArgs(key: @"D:\My Keys\lab ed25519")), out _));
        var missingVm = Req(OperationId.EnableVmUsbForwarding, EnableArgs()); missingVm.VmId = null; Assert.False(RequestValidator.TryValidate(missingVm, out var vmError)); Assert.Contains("GUID", vmError);
        Assert.False(RequestValidator.TryValidate(Req(OperationId.DisableVmUsbForwarding, new { force = true }), out var extra)); Assert.Contains("不接受", extra);
    }

    [Theory] [InlineData("192.0.2.39", 22, "developer", @"C:\Users\developer\.ssh\id_ed25519", true)]
    [InlineData("127.0.0.1", 22, "developer", @"C:\keys\id", false)] [InlineData("224.0.0.1", 22, "developer", @"C:\keys\id", false)] [InlineData("0.0.0.0", 22, "developer", @"C:\keys\id", false)]
    [InlineData("192.0.2.39 ; whoami", 22, "developer", @"C:\keys\id", false)] [InlineData("192.0.2.39", 0, "developer", @"C:\keys\id", false)] [InlineData("192.0.2.39", 65536, "developer", @"C:\keys\id", false)]
    [InlineData("192.0.2.39", 22, "root$(id)", @"C:\keys\id", false)] [InlineData("192.0.2.39", 22, "Bad User", @"C:\keys\id", false)] [InlineData("192.0.2.39", 22, "developer", "relative/id_ed25519", false)]
    [InlineData("192.0.2.39", 22, "developer", @"\\server\share\id", false)] [InlineData("192.0.2.39", 22, "developer", "C:\\keys\\id with quote\".txt", false)] [InlineData("192.0.2.39", 22, "developer", @"C:\keys\*.txt", false)] [InlineData("192.0.2.39", 22, "developer", @"C:\keys\..\other\id", false)]
    public void Enable_rejects_unsafe_ssh_fields(string host, int port, string user, string key, bool ok) => Assert.Equal(ok, RequestValidator.TryValidate(Req(OperationId.EnableVmUsbForwarding, EnableArgs(host, port, user, key)), out _));

    [Theory] [InlineData("3-4", true)] [InlineData("12-1.2.3", true)] [InlineData("3-4 --force", false)] [InlineData("3-4; calc", false)] [InlineData("--hardware-id", false)] [InlineData("", false)] [InlineData("1234-1", false)]
    public void Attach_only_accepts_a_numeric_usb_bus_id(string busId, bool ok) => Assert.Equal(ok, RequestValidator.TryValidate(Req(OperationId.AttachVmUsbDevice, new { busId }), out _));

    [Fact] public void Attach_rejects_free_form_ids_or_scripts_and_release_requires_guid()
    {
        Assert.False(RequestValidator.TryValidate(Req(OperationId.AttachVmUsbDevice, new { busId = "3-4", hardwareId = "18d1:0006" }), out _));
        Assert.True(RequestValidator.TryValidate(Req(OperationId.ReleaseVmUsbDevice, new { persistedGuid = "00000000-0000-4000-8000-000000000101" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReleaseVmUsbDevice, new { persistedGuid = "not-a-guid" }), out _));
        Assert.False(RequestValidator.TryValidate(Req(OperationId.ReleaseVmUsbDevice, new { persistedGuid = "00000000-0000-4000-8000-000000000101", all = true }), out _));
    }

}
