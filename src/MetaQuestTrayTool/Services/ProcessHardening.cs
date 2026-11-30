using System.IO;
using System.Runtime.InteropServices;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// SEC-013 process hardening that applies to every Meta Quest Tray Tool process (tray, session helper, Bridge Control).
/// <list type="bullet">
/// <item>The current directory is removed from the DLL search order (<c>SetDllDirectory("")</c>) before any native
/// library loads, so a DLL planted in a user folder the process happened to start in is never picked up.</item>
/// <item>The tray switches its current directory to its own installation folder. A process started by Explorer, a
/// terminal or a hand-over can otherwise inherit a user folder such as Downloads, and CreateProcess searches the current
/// directory before System32 for a bare program name.</item>
/// </list>
/// Our own P/Invokes load only from System32 (<c>DefaultDllImportSearchPaths</c> in AssemblyInfo), and every program
/// the tray starts by a fixed name uses its full System32 path (a source test enforces both).
/// Not done: <c>SetDefaultDllDirectories</c>, which would also drop PATH from every library load in the process; WPF,
/// audio, speech and shell-extension code loaded into the tray were not verified against it.
/// </summary>
internal static class ProcessHardening
{
    private static int _applied;

    public static bool CurrentDirectoryRemovedFromDllSearch { get; private set; }

    public static void ApplyEarly()
    {
        if (Interlocked.Exchange(ref _applied, 1) == 1)
        {
            return;
        }

        try
        {
            CurrentDirectoryRemovedFromDllSearch = SetDllDirectory(string.Empty);
        }
        catch (Exception ex) when (ex is EntryPointNotFoundException or DllNotFoundException)
        {
            CurrentDirectoryRemovedFromDllSearch = false;
        }
    }

    public static void UseApplicationFolderAsCurrentDirectory(Action<string> warn)
    {
        try
        {
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            warn("Could not switch the current directory to the installation folder: " + ex.Message);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetDllDirectory(string lpPathName);
}
