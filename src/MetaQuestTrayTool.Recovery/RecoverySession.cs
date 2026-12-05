using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using MetaQuestTrayTool.Bridge.Recovery;
using MetaQuestTrayTool.Bridge.Security;
using MetaQuestTrayTool.Bridge.Transport;

namespace MetaQuestTrayTool.Recovery;

internal static class RecoverySession
{
    internal static Mutex? TryOwnWindow(BridgeTokenIdentity identity)
    {
        // Local objects are already scoped to the Windows session. Keep the handle for the life of the window.
        var mutex = new Mutex(initiallyOwned: false, @"Local\MetaQuestTrayTool.Recovery." + identity.User.Value, out var created);
        if (created)
            return mutex;
        mutex.Dispose();
        return null;
    }

    internal static async Task<NamedPipeClientStream?> ConnectAsync(Stream bootstrap, BridgeTokenIdentity self,
        string build, string expectedTray, CancellationToken token)
    {
        if (self.Elevated || self.IntegrityRid is < IntegrityLevels.Medium or >= IntegrityLevels.High
            || self.AppContainer || self.Restricted || self.NetworkLogon || self.Anonymous)
            return null;
        var ticket = await RecoveryLaunchWire.ReadAsync(bootstrap, RecoveryLaunchWire.Timeout, token).ConfigureAwait(false);
        if (ticket is null || !ticket.IsUsable(build, self.SessionId, DateTimeOffset.UtcNow))
            return null;

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        var remaining = RecoveryLaunchWire.Timeout - (DateTimeOffset.UtcNow - ticket.IssuedAtUtc);
        if (remaining <= TimeSpan.Zero)
            return null;
        deadline.CancelAfter(remaining);
        NamedPipeClientStream? client = null;
        var authenticated = false;
        try
        {
            while ((client = BridgePipeSecurity.OpenLocalClient(ticket.PipeName, out var error)) is null)
            {
                if (error != 231) // ERROR_PIPE_BUSY
                    return null;
                await Task.Delay(40, deadline.Token).ConfigureAwait(false);
            }
            var endpoint = BridgeEndpointVerifier.Inspect(client.SafePipeHandle);
            if (endpoint.ServerProcessId != ticket.HostPid
                || BridgeEndpointVerifier.Evaluate(endpoint, self, expectedTray).Trust == BridgeEndpointTrust.Untrusted)
                return null;

            await RecoveryLaunchWire.WriteAsync(client, ticket, deadline.Token).ConfigureAwait(false);
            var proof = new byte[32];
            authenticated = await BridgeFraming.ReadExactlyAsync(client, proof, deadline.Token).ConfigureAwait(false)
                && CryptographicOperations.FixedTimeEquals(proof, RecoveryLaunchWire.ServerProof(ticket.Secret));
            return authenticated ? client : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            return null;
        }
        finally
        {
            if (!authenticated)
                client?.Dispose();
        }
    }
}
