using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Bridge.Security;

/// <summary>Why the backend refused a connecting client.</summary>
public enum BridgeClientRejection
{
    None,

    /// <summary>Windows could not give the backend the client's token (anonymous or no impersonation rights).</summary>
    IdentityUnavailable,
    Anonymous,
    NetworkLogon,
    DifferentUser,
    DifferentSession,
    LowIntegrity,
    AppContainer,
    RestrictedToken,

    /// <summary>
    /// The client process image is not one of this application's executables. Advisory defense in depth only: a
    /// client can misreport its process ID, and same-user code can run inside an allowed process.
    /// </summary>
    ImageNotAllowed
}

/// <summary>What the backend learned about one connected client from Windows.</summary>
public sealed record BridgeClientFacts
{
    public BridgeTokenIdentity? Token { get; init; }

    /// <summary>From GetNamedPipeClientProcessId. Advisory: the client end can set this attribute.</summary>
    public int ProcessId { get; init; }

    public string? ImagePath { get; init; }

    /// <summary>Win32 error when the token could not be captured.</summary>
    public int IdentityError { get; init; }
}

/// <summary>
/// The backend's client authorization rules. The token is what Windows captured when the client opened the pipe;
/// the process ID and image are used only as an extra, spoofable filter.
/// </summary>
public static class BridgeClientAuthorization
{
    public static BridgeClientRejection Evaluate(BridgeClientFacts client, BridgeTokenIdentity backend, Func<string?, bool> imageAllowed)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentNullException.ThrowIfNull(backend);
        ArgumentNullException.ThrowIfNull(imageAllowed);
        var token = client.Token;
        if (token is null)
        {
            return client.IdentityError == BridgeNative.ErrorCantOpenAnonymous
                ? BridgeClientRejection.Anonymous
                : BridgeClientRejection.IdentityUnavailable;
        }

        if (token.Anonymous)
        {
            return BridgeClientRejection.Anonymous;
        }

        if (token.NetworkLogon)
        {
            return BridgeClientRejection.NetworkLogon;
        }

        if (token.User != backend.User)
        {
            return BridgeClientRejection.DifferentUser;
        }

        if (token.SessionId != backend.SessionId)
        {
            return BridgeClientRejection.DifferentSession;
        }

        if (token.AppContainer)
        {
            return BridgeClientRejection.AppContainer;
        }

        if (token.Restricted)
        {
            return BridgeClientRejection.RestrictedToken;
        }

        if (token.IntegrityRid < IntegrityLevels.Medium)
        {
            return BridgeClientRejection.LowIntegrity;
        }

        return imageAllowed(client.ImagePath) ? BridgeClientRejection.None : BridgeClientRejection.ImageNotAllowed;
    }

    /// <summary>Message for the refused client. Describes the client's own situation only, nothing about the backend.</summary>
    public static string Describe(BridgeClientRejection rejection) => rejection switch
    {
        BridgeClientRejection.IdentityUnavailable => "The backend could not identify this client. Connect with identification-level impersonation.",
        BridgeClientRejection.Anonymous => "Anonymous clients are not accepted.",
        BridgeClientRejection.NetworkLogon => "Remote clients are not accepted.",
        BridgeClientRejection.DifferentUser => "This client runs as a different Windows user than the tray.",
        BridgeClientRejection.DifferentSession => "This client runs in a different Windows session than the tray.",
        BridgeClientRejection.LowIntegrity => "Low-integrity (sandboxed) clients are not accepted.",
        BridgeClientRejection.AppContainer => "AppContainer clients are not accepted.",
        BridgeClientRejection.RestrictedToken => "Clients with a restricted token are not accepted.",
        BridgeClientRejection.ImageNotAllowed => "Only Meta Quest Tray Tool's own programs may use the bridge.",
        _ => string.Empty
    };

    /// <summary>
    /// Accepts an executable that sits in <paramref name="appDirectory"/> or below it (the overlay companion lives in
    /// <c>overlay\</c>). Path comparison is on full paths; an unreadable path is refused.
    /// </summary>
    public static Func<string?, bool> UnderDirectory(string appDirectory)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(appDirectory);
        var root = Path.GetFullPath(appDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
        return path =>
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return false;
            }

            try
            {
                var full = Path.GetFullPath(path);
                return full.StartsWith(root, StringComparison.OrdinalIgnoreCase)
                       && full.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
            {
                return false;
            }
        };
    }

    /// <summary>
    /// Captures the connected client's identity: impersonate (identification level), open the thread token as self,
    /// revert. Must be called synchronously on one thread after at least one byte was read from the pipe. If the
    /// thread cannot be reverted the process is terminated rather than left running with a client's token.
    /// </summary>
    public static BridgeClientFacts CaptureClient(SafePipeHandle pipe)
    {
        ArgumentNullException.ThrowIfNull(pipe);
        BridgeTokenIdentity? token = null;
        var identityError = 0;
        if (!BridgeNative.ImpersonateNamedPipeClient(pipe))
        {
            identityError = Marshal.GetLastWin32Error();
        }
        else
        {
            try
            {
                if (BridgeNative.OpenThreadToken(BridgeNative.GetCurrentThread(), BridgeNative.TokenQuery, openAsSelf: true, out var threadToken))
                {
                    using (threadToken)
                    {
                        token = BridgeTokenInspector.FromToken(threadToken);
                    }
                }
                else
                {
                    identityError = Marshal.GetLastWin32Error();
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                identityError = BridgeNative.ErrorCannotImpersonate;
                token = null;
            }
            finally
            {
                if (!BridgeNative.RevertToSelf())
                {
                    Environment.FailFast("The privileged bridge could not stop impersonating a client.");
                }
            }
        }

        var processId = BridgeNative.GetNamedPipeClientProcessId(pipe, out var pid) ? (int)pid : 0;
        return new BridgeClientFacts
        {
            Token = token,
            IdentityError = identityError,
            ProcessId = processId,
            ImagePath = processId > 0 ? BridgeProcessInfo.TryGetImagePath(processId) : null
        };
    }
}

/// <summary>Process queries shared by both ends.</summary>
public static class BridgeProcessInfo
{
    public static string? TryGetImagePath(int processId)
    {
        if (processId <= 0)
        {
            return null;
        }

        using var process = BridgeNative.OpenProcess(BridgeNative.ProcessQueryLimitedInformation, false, processId);
        if (process.IsInvalid)
        {
            return null;
        }

        var buffer = new char[32768];
        var size = buffer.Length;
        return BridgeNative.QueryFullProcessImageName(process, 0, buffer, ref size) ? new string(buffer, 0, size) : null;
    }

    public static int? TryGetSessionId(int processId) =>
        processId > 0 && BridgeNative.ProcessIdToSessionId((uint)processId, out var session) ? (int)session : null;

    /// <summary>Win32 message for an error code, for diagnostics.</summary>
    public static string Win32Message(int error) => new Win32Exception(error).Message + " (" + error + ")";
}

/// <summary>How far a client trusts the endpoint it connected to.</summary>
public enum BridgeEndpointTrust
{
    /// <summary>Owned by Administrators or SYSTEM, run by the expected backend image in this session.</summary>
    ElevatedBackend = 1,

    /// <summary>Owned by this user and run by the expected backend image in this session; privileged operations unavailable.</summary>
    UnelevatedBackend,

    /// <summary>Anything else: the client sends nothing further.</summary>
    Untrusted
}

/// <summary>What a client learned about the endpoint from Windows before sending its request.</summary>
public sealed record BridgeEndpointFacts
{
    public int ServerProcessId { get; init; }
    public int? ServerSessionId { get; init; }
    public string? ServerImagePath { get; init; }
    public SecurityIdentifier? Owner { get; init; }
}

/// <summary>
/// The client's check of the endpoint, made before it sends its request, so a process that squats the pipe name
/// receives at most the eight-byte preamble and is never believed.
/// </summary>
public static class BridgeEndpointVerifier
{
    private static readonly SecurityIdentifier Administrators = new(WellKnownSidType.BuiltinAdministratorsSid, null);
    private static readonly SecurityIdentifier LocalSystem = new(WellKnownSidType.LocalSystemSid, null);

    public static (BridgeEndpointTrust Trust, string Reason) Evaluate(
        BridgeEndpointFacts endpoint,
        BridgeTokenIdentity client,
        string expectedBackendImagePath)
    {
        ArgumentNullException.ThrowIfNull(endpoint);
        ArgumentNullException.ThrowIfNull(client);
        if (endpoint.ServerProcessId <= 0)
        {
            return (BridgeEndpointTrust.Untrusted, "the endpoint's server process could not be identified");
        }

        if (endpoint.ServerSessionId is not { } session || session != client.SessionId)
        {
            return (BridgeEndpointTrust.Untrusted, "the endpoint is served from another Windows session");
        }

        if (!SamePath(endpoint.ServerImagePath, expectedBackendImagePath))
        {
            return (BridgeEndpointTrust.Untrusted, "the endpoint is served by a program other than Meta Quest Tray Tool");
        }

        if (endpoint.Owner is null)
        {
            return (BridgeEndpointTrust.Untrusted, "the endpoint's owner could not be read");
        }

        if (endpoint.Owner == Administrators || endpoint.Owner == LocalSystem)
        {
            return (BridgeEndpointTrust.ElevatedBackend, "elevated backend verified (endpoint owned by " + (endpoint.Owner == LocalSystem ? "SYSTEM" : "Administrators") + ")");
        }

        if (endpoint.Owner == client.User)
        {
            return (BridgeEndpointTrust.UnelevatedBackend, "backend verified by session and program; it is not elevated");
        }

        return (BridgeEndpointTrust.Untrusted, "the endpoint is owned by another account");
    }

    internal static bool SamePath(string? actual, string? expected)
    {
        if (string.IsNullOrWhiteSpace(actual) || string.IsNullOrWhiteSpace(expected))
        {
            return false;
        }

        try
        {
            return string.Equals(Path.GetFullPath(actual), Path.GetFullPath(expected), StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }
    }

    /// <summary>Reads the facts for a connected client handle.</summary>
    public static BridgeEndpointFacts Inspect(SafePipeHandle pipe)
    {
        var pid = BridgeNative.GetNamedPipeServerProcessId(pipe, out var serverPid) ? (int)serverPid : 0;
        int? session = BridgeNative.GetNamedPipeServerSessionId(pipe, out var serverSession) ? (int)serverSession : null;
        SecurityIdentifier? owner = null;
        try
        {
            owner = BridgePipeSecurity.ReadDescriptor(pipe, includeLabel: false).Owner;
        }
        catch (BridgeEndpointException)
        {
            owner = null;
        }

        return new BridgeEndpointFacts
        {
            ServerProcessId = pid,
            ServerSessionId = session,
            ServerImagePath = BridgeProcessInfo.TryGetImagePath(pid),
            Owner = owner
        };
    }
}
