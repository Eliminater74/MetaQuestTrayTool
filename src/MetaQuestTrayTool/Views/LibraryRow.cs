using System.ComponentModel;
using System.Runtime.CompilerServices;
using MetaQuestTrayTool.Models;
using MetaQuestTrayTool.Services;

namespace MetaQuestTrayTool.Views;

/// <summary>
/// One row of the Steam &amp; Meta library list: the original cover art, name and "Steam · process" line, plus the
/// favorite mark from the shared PCVR library preferences. It wraps the shared inventory's LibraryGame, so cover art
/// resolved for one window is reused by the next one.
/// </summary>
public sealed class LibraryRow : INotifyPropertyChanged
{
    private string? _processName;
    private bool _favorite;

    internal LibraryRow(PcvrLibraryEntry? entry, LibraryGame game)
    {
        Entry = entry;
        Game = game;
        Game.PropertyChanged += GameChanged;
    }

    /// <summary>Stops listening to the shared inventory object when the window closes or the row is replaced.</summary>
    internal void Detach() => Game.PropertyChanged -= GameChanged;

    private void GameChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(LibraryGame.ArtworkPath))
            OnPropertyChanged(nameof(ArtworkPath));
    }

    internal PcvrLibraryEntry? Entry { get; }
    public LibraryGame Game { get; }
    public string Name => Game.Name;
    public string PlatformGlyph => Game.PlatformGlyph;
    public string? ArtworkPath => Game.ArtworkPath;
    public string Detail => GameLibraryPresentation.Detail(Game, _processName);
    public string FavoriteMark => _favorite ? "  ★" : string.Empty;

    public bool IsFavorite
    {
        get => _favorite;
        set
        {
            if (_favorite == value)
                return;
            _favorite = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(FavoriteMark));
        }
    }

    /// <summary>Process name found after the scan (the inventory scan does not walk install folders).</summary>
    public string? ProcessName
    {
        get => string.IsNullOrWhiteSpace(Game.ProcessName) ? _processName : Game.ProcessName;
        set
        {
            if (_processName == value)
                return;
            _processName = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(Detail));
        }
    }

    public override string ToString() => $"{Name}  ·  {Detail}";

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
