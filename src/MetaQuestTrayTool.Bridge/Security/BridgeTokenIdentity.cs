using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32.SafeHandles;

namespace MetaQuestTrayTool.Bridge.Security;

/// <summary>Mandatory integrity levels (RID of the S-1-16-x label SID).</summary>
public static class IntegrityLevels
{
    public const int Untrusted = 0x0000;
    public const int Low = 0x1000;
    public const int Medium = 0x2000;
    public const int MediumPlus = 0x2100;
    public const int High = 0x3000;
    public const int System = 0x4000;

    public static string Describe(int rid) => rid switch
    {
        >= System => "System",
        >= High => "High",
        >= MediumPlus => "Medium Plus",
        >= Medium => "Medium",
        >= Low => "Low",
        _ => "Untrusted"
    };
}

/// <summary>
/// What a Windows token says about its holder. For a bridge client this is read from the token Windows captured
/// when the client opened the pipe, never from anything the client sent.
/// </summary>
public sealed record BridgeTokenIdentity
{
    public required SecurityIdentifier User { get; init; }
    public required int SessionId { get; init; }
    public required int IntegrityRid { get; init; }
    public required bool Elevated { get; init; }
    public bool AppContainer { get; init; }
    public bool Restricted { get; init; }

    /// <summary>The token carries the NETWORK (S-1-5-2) group: a remote logon.</summary>
    public bool NetworkLogon { get; init; }

    /// <summary>The token is the anonymous logon or carries the anonymous group.</summary>
    public bool Anonymous { get; init; }

    public string IntegrityLevel => IntegrityLevels.Describe(IntegrityRid);

    /// <summary>Short, privacy-safe description for logs (no account name).</summary>
    public string Describe() =>
        $"session {SessionId}, {IntegrityLevel} integrity, {(Elevated ? "elevated" : "not elevated")}"
        + (AppContainer ? ", AppContainer" : string.Empty)
        + (Restricted ? ", restricted" : string.Empty)
        + (NetworkLogon ? ", network logon" : string.Empty)
        + (Anonymous ? ", anonymous" : string.Empty);
}

/// <summary>Reads <see cref="BridgeTokenIdentity"/> from tokens through GetTokenInformation.</summary>
public static class BridgeTokenInspector
{
    private const int TokenUser = 1;
    private const int TokenGroups = 2;
    private const int TokenSessionId = 12;
    private const int TokenElevation = 20;
    private const int TokenRestrictedSids = 11;
    private const int TokenIntegrityLevel = 25;
    private const int TokenIsAppContainer = 29;

    private static readonly SecurityIdentifier NetworkSid = new(WellKnownSidType.NetworkSid, null);
    private static readonly SecurityIdentifier AnonymousSid = new(WellKnownSidType.AnonymousSid, null);

    /// <summary>The identity of this process (the backend or the client itself).</summary>
    public static BridgeTokenIdentity CurrentProcess()
    {
        using var process = new SafeProcessHandle(BridgeNative.GetCurrentProcess(), ownsHandle: false);
        if (!BridgeNative.OpenProcessToken(process, BridgeNative.TokenQuery, out var token))
        {
            throw new InvalidOperationException("The process token could not be opened (Win32 " + Marshal.GetLastWin32Error() + ").");
        }

        using (token)
        {
            return FromToken(token);
        }
    }

    public static BridgeTokenIdentity FromToken(SafeAccessTokenHandle token)
    {
        var user = ReadSid(token, TokenUser);
        var groups = ReadGroups(token);
        return new BridgeTokenIdentity
        {
            User = user,
            SessionId = ReadInt32(token, TokenSessionId),
            IntegrityRid = ReadIntegrityRid(token),
            Elevated = ReadInt32(token, TokenElevation) != 0,
            // Restricting SIDs mark a genuinely restricted token (sandboxes, write-restricted tokens). Not
            // TokenHasRestrictions: that is non-zero for every UAC-filtered administrator token, i.e. for the
            // ordinary unelevated desktop this bridge exists to serve.
            Restricted = ReadGroupCount(token, TokenRestrictedSids) > 0,
            AppContainer = TryReadInt32(token, TokenIsAppContainer, out var appContainer) && appContainer != 0,
            NetworkLogon = groups.Contains(NetworkSid),
            Anonymous = user == AnonymousSid || groups.Contains(AnonymousSid)
        };
    }

    private static int ReadIntegrityRid(SafeAccessTokenHandle token)
    {
        var label = ReadSid(token, TokenIntegrityLevel);
        var value = label.Value;
        var last = value.LastIndexOf('-');
        return last >= 0 && int.TryParse(value[(last + 1)..], out var rid) ? rid : IntegrityLevels.Untrusted;
    }

    private static SecurityIdentifier ReadSid(SafeAccessTokenHandle token, int informationClass)
    {
        // TOKEN_USER and TOKEN_MANDATORY_LABEL both start with SID_AND_ATTRIBUTES, whose first field is the SID pointer.
        return WithInformation(token, informationClass, buffer => new SecurityIdentifier(Marshal.ReadIntPtr(buffer)));
    }

    private static HashSet<SecurityIdentifier> ReadGroups(SafeAccessTokenHandle token) =>
        WithInformation(token, TokenGroups, buffer =>
        {
            var count = Marshal.ReadInt32(buffer);
            var entrySize = IntPtr.Size * 2;
            var first = IntPtr.Size;
            var groups = new HashSet<SecurityIdentifier>();
            for (var i = 0; i < count; i++)
            {
                var sid = Marshal.ReadIntPtr(buffer, first + (i * entrySize));
                if (sid != IntPtr.Zero)
                {
                    groups.Add(new SecurityIdentifier(sid));
                }
            }

            return groups;
        });

    private static int ReadGroupCount(SafeAccessTokenHandle token, int informationClass)
    {
        _ = BridgeNative.GetTokenInformation(token, informationClass, IntPtr.Zero, 0, out var length);
        if (length <= 0)
        {
            // No list at all: nothing restricts the token.
            return 0;
        }

        return WithInformation(token, informationClass, buffer => Marshal.ReadInt32(buffer));
    }

    private static int ReadInt32(SafeAccessTokenHandle token, int informationClass) =>
        TryReadInt32(token, informationClass, out var value)
            ? value
            : throw new InvalidOperationException("Token information " + informationClass + " could not be read (Win32 " + Marshal.GetLastWin32Error() + ").");

    private static bool TryReadInt32(SafeAccessTokenHandle token, int informationClass, out int value)
    {
        var buffer = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            if (!BridgeNative.GetTokenInformation(token, informationClass, buffer, sizeof(int), out _))
            {
                value = 0;
                return false;
            }

            value = Marshal.ReadInt32(buffer);
            return true;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    private static T WithInformation<T>(SafeAccessTokenHandle token, int informationClass, Func<IntPtr, T> read)
    {
        _ = BridgeNative.GetTokenInformation(token, informationClass, IntPtr.Zero, 0, out var length);
        if (length <= 0 || length > 64 * 1024)
        {
            throw new InvalidOperationException("Token information " + informationClass + " has no usable size (Win32 " + Marshal.GetLastWin32Error() + ").");
        }

        var buffer = Marshal.AllocHGlobal(length);
        try
        {
            if (!BridgeNative.GetTokenInformation(token, informationClass, buffer, length, out _))
            {
                throw new InvalidOperationException("Token information " + informationClass + " could not be read (Win32 " + Marshal.GetLastWin32Error() + ").");
            }

            return read(buffer);
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }
}
