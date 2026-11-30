using System.Buffers.Binary;
using System.Text;
using MetaQuestTrayTool.Bridge.Protocol;

namespace MetaQuestTrayTool.Bridge.Client;

/// <summary>One deliberately invalid request and the refusal the backend must give.</summary>
public sealed record BridgeProbeResult(string Name, BridgeStatus Expected, BridgeStatus Actual, string Message)
{
    public bool Passed => Expected == Actual;
}

/// <summary>
/// Sends requests the backend must refuse, so the desktop demonstration can show the boundary working. None of them
/// can change anything: each is rejected by parsing, the protocol check, the allowlist or the confirmation rule
/// before any handler runs. The restart probe carries no confirmation and is refused either for that or, earlier,
/// because changes are turned off or the tray is not elevated; it never reaches the restart.
/// </summary>
public static class BridgeSelfTest
{
    public static async Task<IReadOnlyList<BridgeProbeResult>> RunAsync(BridgeClient client, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(client);
        var results = new List<BridgeProbeResult>();
        var reply = TimeSpan.FromSeconds(10);
        var current = BridgeProtocol.BuildPreamble(BridgeProtocol.CurrentVersion);

        async Task Probe(string name, BridgeStatus expected, byte[] preamble, byte[]? frame, bool raw = false)
        {
            var exchange = await client.ExchangeAsync(preamble, frame, reply, cancellationToken, raw).ConfigureAwait(false);
            results.Add(new BridgeProbeResult(name, expected, exchange.Status, exchange.Message));
        }

        await Probe("Operation outside the allowlist (\"ExecuteCommand\")", BridgeStatus.InvalidRequest, current,
            Utf8($"{{\"ProtocolVersion\":{BridgeProtocol.CurrentVersion},\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"ExecuteCommand\",\"Payload\":{{\"Command\":\"cmd.exe /c whoami\"}}}}")).ConfigureAwait(false);

        await Probe("Malformed JSON", BridgeStatus.InvalidRequest, current, Utf8("{\"ProtocolVersion\":1,")).ConfigureAwait(false);

        await Probe("Unknown member smuggled into a request", BridgeStatus.InvalidRequest, current,
            Utf8($"{{\"ProtocolVersion\":{BridgeProtocol.CurrentVersion},\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"QueryBackendStatus\",\"$type\":\"System.Diagnostics.Process\"}}")).ConfigureAwait(false);

        var oversized = new byte[Transport.BridgeFraming.HeaderLength];
        BinaryPrimitives.WriteInt32LittleEndian(oversized, 1024 * 1024);
        await Probe("Oversized request (1 MiB declared)", BridgeStatus.MessageTooLarge, current, oversized, raw: true).ConfigureAwait(false);

        await Probe("Unsupported protocol version (99)", BridgeStatus.IncompatibleProtocol, BridgeProtocol.BuildPreamble(99), null).ConfigureAwait(false);

        await Probe("Setting value outside the allowlist (a file path)", BridgeStatus.InvalidRequest, current,
            Request(BridgeOperation.ApplyApprovedSetting, "{\"Setting\":\"OpenXrActiveRuntime\",\"Value\":\"C:\\\\Users\\\\Public\\\\evil.json\",\"Confirmed\":true}")).ConfigureAwait(false);

        await Probe("Setting outside the allowlist", BridgeStatus.InvalidRequest, current,
            Request(BridgeOperation.ReadApprovedSetting, "{\"Setting\":\"HKLM\\\\SOFTWARE\\\\Anything\"}")).ConfigureAwait(false);

        // Refused before any handler runs: changes off, Observe Only, not elevated, or (all of those passing) no confirmation.
        var restart = await client.ExchangeAsync(current, Request(BridgeOperation.RestartRuntimeService, "{\"Confirmed\":false}"), reply, cancellationToken).ConfigureAwait(false);
        var refusedEarly = restart.Status is BridgeStatus.ChangesNotAllowed or BridgeStatus.BlockedObserveOnly or BridgeStatus.AdministratorRequired;
        results.Add(new BridgeProbeResult(
            "OVRService restart without confirmation",
            refusedEarly ? restart.Status : BridgeStatus.ConfirmationRequired,
            restart.Status,
            restart.Message));
        return results;
    }

    private static byte[] Request(BridgeOperation operation, string payloadJson) => Utf8(
        $"{{\"ProtocolVersion\":{BridgeProtocol.CurrentVersion},\"RequestId\":\"{Guid.NewGuid()}\",\"Operation\":\"{operation}\",\"Payload\":{payloadJson},\"ClientName\":\"self-test\"}}");

    private static byte[] Utf8(string text) => Encoding.UTF8.GetBytes(text);
}
