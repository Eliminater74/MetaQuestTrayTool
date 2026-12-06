using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Security.Principal;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal sealed class SteamClientLaunch
{
    private readonly Func<string, FileStream?> _openTrustedClient;
    private readonly Func<string, bool> _steamPeerVerified;
    private readonly Func<string, string, string, string?> _startUnelevated;

    internal SteamClientLaunch() : this(OpenTrustedClient, VerifySteamPeers,
        (file, args, directory) => UnelevatedProcessLauncher.TryStartStrictlyUnelevated(file, args, directory, out var detail)
            ? null : detail)
    {
    }

    internal SteamClientLaunch(Func<string, FileStream?> openTrustedClient, Func<string, bool> steamPeerVerified,
        Func<string, string, string, string?> startUnelevated)
    {
        _openTrustedClient = openTrustedClient;
        _steamPeerVerified = steamPeerVerified;
        _startUnelevated = startUnelevated;
    }

    internal string? Check(string steamRoot) => UseClient(steamRoot, arguments: null);

    /// <summary>Steam's own request to start an installed game the way Steam would (desktop-only titles).</summary>
    internal static string RunUri(string appId) => $"steam://run/{appId}";

    internal void DispatchRun(string steamRoot, string appId, Action? beforeStart = null)
    {
        if (!PcvrLaunchProviders.IsSteamAppId(appId))
            throw new InvalidOperationException("The Steam game launch identity is invalid.");

        if (UseClient(steamRoot, $"-- \"{RunUri(appId)}\"", beforeStart) is { } issue)
            throw new InvalidOperationException(issue);
    }

    internal void Dispatch(string steamRoot, string appId, SteamVrMode mode, Action? beforeStart = null)
    {
        if (!PcvrLaunchProviders.IsSteamAppId(appId) || !Enum.IsDefined(mode))
            throw new InvalidOperationException("The Steam game launch identity is invalid.");

        var launchUri = SteamVrLibraryManifest.LaunchUri(appId, mode);
        if (UseClient(steamRoot, $"-- \"{launchUri}\"", beforeStart) is { } issue)
            throw new InvalidOperationException(issue);
    }

    private string? UseClient(string steamRoot, string? arguments, Action? beforeStart = null)
    {
        var directory = PcvrProviderPaths.LocalPath(steamRoot);
        if (directory is null)
            return "Steam's client installation path could not be verified.";

        var executable = Path.Combine(directory, "steam.exe");
        if (!_steamPeerVerified(executable))
            return "Exit Steam and reopen it as a normal user. An existing Steam client's identity or elevation could not be verified.";

        using var trustedClient = _openTrustedClient(executable);
        if (trustedClient is null)
            return "Steam's client executable did not pass Valve publisher verification.";

        if (arguments is null)
            return null;

        // Steam forwards registered commands to its existing client. Verify that peer again before dispatch.
        if (!_steamPeerVerified(executable))
            return "An elevated or unverified Steam client is running. Reopen Steam as a normal user and retry.";

        beforeStart?.Invoke();
        return _startUnelevated(executable, arguments, directory) is { } failure
            ? $"Steam could not start as a normal user. {failure}" : null;
    }

    private static bool VerifySteamPeers(string executable)
    {
        using var current = Process.GetCurrentProcess();
        using var identity = WindowsIdentity.GetCurrent();
        if (identity.User is not { } user)
            return false;

        var processes = Process.GetProcessesByName("steam");
        try
        {
            foreach (var process in processes)
            {
                if (process.HasExited || process.SessionId != current.SessionId)
                    continue;

                if (!UnelevatedProcessLauncher.IsVerifiedUnelevated(process, user)
                    || !string.Equals(PcvrProviderPaths.LocalPath(process.MainModule?.FileName), executable,
                        StringComparison.OrdinalIgnoreCase))
                    return false;
            }
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or UnauthorizedAccessException)
        {
            return false;
        }
        finally
        {
            foreach (var process in processes)
                process.Dispose();
        }
    }

    private static FileStream? OpenTrustedClient(string executable)
    {
        var root = Path.GetPathRoot(executable)!;
        FileStream? stream = null;
        try
        {
            if (!PcvrProviderPaths.IsUnredirected(executable, root) || new DriveInfo(root).DriveType != DriveType.Fixed)
                return null;

            // Keep the verified file open without write/delete sharing until Windows takes the image.
            stream = File.Open(executable, FileMode.Open, FileAccess.Read, FileShare.Read);
            if (!HasTrustedSignature(executable, stream.SafeFileHandle.DangerousGetHandle()))
                return null;

            using var certificate = X509Certificate.CreateFromSignedFile(executable);
            using var signer = new X509Certificate2(certificate);
            if (!signer.GetNameInfo(X509NameType.SimpleName, forIssuer: false).Equals("Valve Corp.", StringComparison.Ordinal))
                return null;

            var trusted = stream;
            stream = null;
            return trusted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException)
        {
            return null;
        }
        finally { stream?.Dispose(); }
    }

    private static bool HasTrustedSignature(string executable, IntPtr handle)
    {
        var file = new WinTrustFile { Size = (uint)Marshal.SizeOf<WinTrustFile>(), Path = executable, File = handle };
        var info = new WinTrustData
        {
            Size = (uint)Marshal.SizeOf<WinTrustData>(),
            UiChoice = 2,                       // WTD_UI_NONE
            UnionChoice = 1,                    // WTD_CHOICE_FILE
            StateAction = 1,                    // WTD_STATEACTION_VERIFY
            ProviderFlags = 0x1000 | 0x2000,     // WTD_CACHE_ONLY_URL_RETRIEVAL | WTD_DISABLE_MD2_MD4
            File = Marshal.AllocHGlobal(Marshal.SizeOf<WinTrustFile>())
        };
        var action = new Guid("00AAC56B-CD44-11D0-8CC2-00C04FC295EE"); // WINTRUST_ACTION_GENERIC_VERIFY_V2
        try
        {
            Marshal.StructureToPtr(file, info.File, fDeleteOld: false);
            try { return WinVerifyTrust(new IntPtr(-1), in action, ref info) == 0; }
            finally
            {
                info.StateAction = 2;           // WTD_STATEACTION_CLOSE
                _ = WinVerifyTrust(new IntPtr(-1), in action, ref info);
                Marshal.DestroyStructure<WinTrustFile>(info.File);
            }
        }
        finally { Marshal.FreeHGlobal(info.File); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WinTrustFile
    {
        public uint Size;
        [MarshalAs(UnmanagedType.LPWStr)] public string Path;
        public IntPtr File, KnownSubject;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WinTrustData
    {
        public uint Size;
        public IntPtr PolicyCallbackData, SipClientData;
        public uint UiChoice, RevocationChecks, UnionChoice;
        public IntPtr File;
        public uint StateAction;
        public IntPtr StateData, UrlReference;
        public uint ProviderFlags, UiContext;
        public IntPtr SignatureSettings;
    }

    [DllImport("wintrust.dll", ExactSpelling = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int WinVerifyTrust(IntPtr hwnd, in Guid action, ref WinTrustData data);
}
