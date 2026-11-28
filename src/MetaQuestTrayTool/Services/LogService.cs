using System.Collections.ObjectModel;
using System.IO;
using System.Text.RegularExpressions;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

public sealed class LogService
{
    private const int MaxEntries = 400;
    private const long MaxFileBytes = 5 * 1024 * 1024;
    private readonly object _sync = new();
    private static readonly object FileSync = new();

    /// <summary>
    /// Set for a secondary process that shares app.log (the unelevated session helper, a second instance that is
    /// about to exit). Every line it writes then names the process, so its exit line is not read as the tray's.
    /// </summary>
    public static string? ProcessTag { get; set; }
    private static readonly Regex SensitiveValue = new(
        @"(?<label>\b(?:serial|fingerprint|ssid|wi(?:fi|[-\u2010-\u2015]?fi)(?:\s+ssid)?)(?:\s*[:=]\s*|\s+))(?<value>""[^""]*""|\u201c[^\u201d]*\u201d|(?!<)[^\s,;)\]]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    public ObservableCollection<LogEntry> Entries { get; } = [];

    public event EventHandler<LogEntry>? EntryAdded;

    public void Info(string message) => Add("INFO", message);
    public void Warn(string message) => Add("WARN", message);

    public void Error(string message, Exception? exception = null)
    {
        var detail = exception is null ? message : $"{message} {exception.GetType().Name}: {exception.Message}";
        Add("ERROR", detail);
    }

    /// <summary>Clears the in-memory log and truncates the on-disk log file.</summary>
    public void Clear()
    {
        void Wipe()
        {
            lock (_sync)
            {
                Entries.Clear();
            }

            try
            {
                lock (FileSync)
                {
                    AppPaths.EnsureAppDataDirectory();
                    File.WriteAllText(AppPaths.LogFile, string.Empty);
                }
            }
            catch
            {
                // Logging must never crash the tray app.
            }
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Wipe();
        }
        else
        {
            dispatcher.Invoke(Wipe);
        }
    }

    /// <summary>
    /// Writes the file line on the calling thread (so a worker that logs while the UI thread waits for it, as the
    /// exit path does for an OVRService recovery, never blocks) and updates the in-memory list on the UI thread.
    /// </summary>
    private void Add(string level, string message)
    {
        var tag = ProcessTag;
        var entry = new LogEntry
        {
            Level = level,
            Message = RedactSensitiveData(string.IsNullOrWhiteSpace(tag) ? message : $"[{tag}] {message}")
        };

        lock (FileSync)
        {
            try
            {
                AppPaths.EnsureAppDataDirectory();
                RotateLogIfNeeded();
                File.AppendAllText(AppPaths.LogFile, entry + Environment.NewLine);
            }
            catch
            {
                // Logging must never crash the tray app.
            }
        }

        void Append()
        {
            lock (_sync)
            {
                Entries.Add(entry);
                while (Entries.Count > MaxEntries)
                {
                    Entries.RemoveAt(0);
                }
            }

            EntryAdded?.Invoke(this, entry);
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher is null || dispatcher.CheckAccess())
        {
            Append();
            return;
        }

        try
        {
            dispatcher.BeginInvoke(Append);
        }
        catch
        {
            // Dispatcher shutting down: the file already has the line.
        }
    }

    /// <summary>
    /// Registered headset / device identifiers become stable per-run tokens wherever they appear (fingerprints,
    /// banners, exception text); then labeled values (serial, fingerprint, SSID) that are still raw become
    /// &lt;redacted&gt;. A token after a label is kept so lines stay correlatable.
    /// </summary>
    internal static string RedactSensitiveData(string message) =>
        SensitiveValue.Replace(SensitiveIdentifiers.Redact(message), match => match.Groups["label"].Value + "<redacted>");

    private static void RotateLogIfNeeded()
    {
        if (!File.Exists(AppPaths.LogFile)
            || new FileInfo(AppPaths.LogFile).Length < MaxFileBytes)
        {
            return;
        }

        var backup = AppPaths.LogFile + ".1";
        var older = AppPaths.LogFile + ".2";
        File.Delete(older);
        if (File.Exists(backup))
        {
            File.Move(backup, older);
        }

        File.Move(AppPaths.LogFile, backup);
    }
}
