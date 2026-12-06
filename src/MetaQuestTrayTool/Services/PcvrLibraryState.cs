using System.IO;
using System.Text.Json;
using MetaQuestTrayTool.Models;

namespace MetaQuestTrayTool.Services;

internal enum PcvrGameProfileMode { Never, Ask, Automatic }
internal enum PcvrGameLaunchChoice { Default, WithProfile, WithoutProfile }

internal sealed record PcvrLibraryPreference(bool Favorite = false, Guid? ProfileId = null, PcvrGameProfileMode Mode = PcvrGameProfileMode.Never)
{
    public PcvrGameProfileMode EffectiveMode => ProfileId is null || !Enum.IsDefined(Mode) ? PcvrGameProfileMode.Never : Mode;

    public bool Accepts(PcvrGameLaunchChoice choice, Guid? confirmedProfileId) => EffectiveMode switch
    {
        PcvrGameProfileMode.Ask => (choice is PcvrGameLaunchChoice.WithProfile or PcvrGameLaunchChoice.WithoutProfile) && ProfileId == confirmedProfileId,
        PcvrGameProfileMode.Automatic => choice == PcvrGameLaunchChoice.Default && ProfileId == confirmedProfileId,
        _ => choice == PcvrGameLaunchChoice.Default && confirmedProfileId is null
    };
}

internal sealed record PcvrGameHistory(
    Guid Id, string Key, string GameName, string Storefront, PcvrGameSessionStage Stage,
    DateTimeOffset? Started, DateTimeOffset? Ended, bool External);

internal sealed class PcvrLibraryState
{
    private const int HistoryLimit = 100;
    private readonly string _path;
    private readonly object _gate = new();
    private readonly Action<string> _warn;
    private Document _document;

    public PcvrLibraryState(string path, Action<string> warn)
    {
        _path = path;
        _warn = warn;
        _document = Load();
    }

    public PcvrLibraryPreference Get(string key)
    {
        lock (_gate) return _document.Preferences.GetValueOrDefault(key) ?? new();
    }

    public void Set(string key, Func<PcvrLibraryPreference, PcvrLibraryPreference> change)
    {
        lock (_gate)
        {
            var previous = _document.Preferences.GetValueOrDefault(key) ?? new();
            var updated = change(previous);
            if (previous == updated)
                return;
            var preferences = new Dictionary<string, PcvrLibraryPreference>(_document.Preferences, StringComparer.Ordinal) { [key] = updated };
            Save(_document with { Preferences = preferences });
        }
    }

    public IReadOnlyList<PcvrGameHistory> History { get { lock (_gate) return _document.History; } }

    public void Record(PcvrGameSession session)
    {
        var row = new PcvrGameHistory(session.Id, session.Target.Key, session.Target.Game.Name,
            session.Target.Game.PlatformLabel, session.Stage, session.Started, session.Ended, session.External);
        lock (_gate)
        {
            var history = _document.History.Where(previous => previous.Id != row.Id).Prepend(row).Take(HistoryLimit).ToArray();
            Save(_document with { History = history });
        }
    }

    private Document Load()
    {
        try
        {
            if (!File.Exists(_path))
                return new([], []);
            var info = new FileInfo(_path);
            if (info.Length > 2_000_000)
                throw new InvalidDataException("Library state exceeds its size limit.");
            var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(_path));
            if (document?.Preferences is null || document.History is null)
                throw new InvalidDataException("Library state is incomplete.");
            return document with
            {
                History = document.History.Where(row => row is not null && row.Id != Guid.Empty && !string.IsNullOrWhiteSpace(row.Key))
                    .Select(row => row.Stage == PcvrGameSessionStage.Running ? row with { Stage = PcvrGameSessionStage.Interrupted } : row)
                    .Take(HistoryLimit).ToArray()
            };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            _warn("Could not read game library preferences/history. " + ex.Message);
            return new([], []);
        }
    }

    private void Save(Document document)
    {
        SettingsService.WriteDurable(_path, JsonSerializer.Serialize(document));
        _document = document;
    }

    private sealed record Document(Dictionary<string, PcvrLibraryPreference> Preferences, IReadOnlyList<PcvrGameHistory> History);
}
