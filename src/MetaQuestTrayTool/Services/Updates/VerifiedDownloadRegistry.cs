using System.Collections.Concurrent;
using System.IO;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services.Updates;

/// <summary>
/// Installers this process downloaded and verified. Only a file registered here can be launched, and a change of
/// update channel removes (and deletes) every download that is no longer eligible, so a Beta or Experimental
/// installer fetched earlier can never be installed after switching back to Stable.
/// </summary>
public sealed class VerifiedDownloadRegistry
{
    private readonly ConcurrentDictionary<string, VerifiedInstaller> _downloads = new(StringComparer.OrdinalIgnoreCase);
    private readonly Action<string> _delete;

    public VerifiedDownloadRegistry(Action<string>? delete = null)
    {
        _delete = delete ?? GitHubReleaseClient.DeleteDownload;
    }

    public int Count => _downloads.Count;

    public void Add(VerifiedInstaller installer)
    {
        ArgumentNullException.ThrowIfNull(installer);
        _downloads[Path.GetFullPath(installer.Path)] = installer;
    }

    public bool TryGet(string path, out VerifiedInstaller installer) =>
        _downloads.TryGetValue(Path.GetFullPath(path), out installer!);

    /// <summary>Forgets a download and deletes its file.</summary>
    public void Discard(string path)
    {
        var full = Path.GetFullPath(path);
        _downloads.TryRemove(full, out _);
        _delete(full);
    }

    /// <summary>Removes and deletes every download whose channel is not eligible for <paramref name="selected"/>.</summary>
    public IReadOnlyList<VerifiedInstaller> DiscardIneligible(ReleaseChannel selected)
    {
        var removed = new List<VerifiedInstaller>();
        foreach (var (path, installer) in _downloads.ToArray())
        {
            if (ReleaseChannels.IsEligible(selected, installer.Release.Channel) || !_downloads.TryRemove(path, out _))
            {
                continue;
            }

            _delete(path);
            removed.Add(installer);
        }

        return removed;
    }
}
