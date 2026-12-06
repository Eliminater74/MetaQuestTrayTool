using System.Globalization;

namespace MetaQuestTrayTool.Bridge.Dashboard;

public enum DashboardLibraryFilter { All, Favorites, Recent }

public enum DashboardGameProfilePolicy { Never, Ask, Automatic }

public sealed record DashboardLibraryQuery(DashboardLibraryFilter Filter = DashboardLibraryFilter.All,
    int Page = 0, int ProfilePage = 0);

public sealed record DashboardGame(Guid Id, string Name, string Storefront, bool Installed, bool CanLaunch,
    string? LaunchDetail, bool Favorite, Guid? ProfileId, string? ProfileName, DashboardGameProfilePolicy ProfilePolicy);

public sealed record DashboardGameProfile(Guid Id, string Name);

public sealed record DashboardGameSession(Guid Id, string GameName, string Status, string? Detail, bool CanCancel, bool CanReturn);

public sealed record DashboardLibrarySnapshot(DashboardLibraryQuery Query, int PageCount, int ProfilePageCount,
    IReadOnlyList<DashboardGame> Games, IReadOnlyList<DashboardGameProfile> Profiles, DashboardGameSession? Session = null,
    string? Notice = null);

public enum DashboardLibraryOperation
{
    SelectGame, Launch, LaunchWithProfile, LaunchWithoutProfile, CancelLaunch, SetFavorite, ClearFavorite, SetProfile, ClearProfile
}

public sealed record DashboardLibraryCommand(DashboardLibraryOperation Operation, Guid TargetId, Guid? ProfileId = null);

public sealed record DashboardSteamScene(uint AppId, int ProcessId);
public enum DashboardSteamSceneState { Offline, Idle, Uncertain, Game }

public static partial class DashboardWire
{
    public const int LibraryPageSize = 4;
    public const int ProfilePageSize = 4;
    public const int LibraryMaxPageIndex = 9999;
    private const string LibraryStatus = Request + "library";
    private const string LibraryRequest = LibraryStatus + " ";
    private const string LibraryCommand = Request + "library-exec ";
    private const string SceneStatus = " scene ";

    public static string WriteLibraryRequest(DashboardLibraryQuery query)
    {
        var filter = query.Filter switch
        {
            DashboardLibraryFilter.All => "all",
            DashboardLibraryFilter.Favorites => "favorites",
            DashboardLibraryFilter.Recent => "recent",
            _ => throw new ArgumentOutOfRangeException(nameof(query))
        };
        if (query.Page is < 0 or > LibraryMaxPageIndex || query.ProfilePage is < 0 or > LibraryMaxPageIndex)
            throw new ArgumentOutOfRangeException(nameof(query));
        return FormattableString.Invariant($"{LibraryRequest}{filter} {query.Page} {query.ProfilePage}");
    }

    public static DashboardLibraryQuery? ReadLibraryRequest(string command)
    {
        if (command == LibraryStatus)
            return new();
        if (!command.StartsWith(LibraryRequest, StringComparison.Ordinal))
            return null;
        var fields = command[LibraryRequest.Length..].Split(' ');
        if (fields.Length != 3 || !ReadUnsigned(fields[1], out var page) || page > LibraryMaxPageIndex
            || !ReadUnsigned(fields[2], out var profilePage) || profilePage > LibraryMaxPageIndex)
            return null;
        return fields[0] switch
        {
            "all" => new(DashboardLibraryFilter.All, (int)page, (int)profilePage),
            "favorites" => new(DashboardLibraryFilter.Favorites, (int)page, (int)profilePage),
            "recent" => new(DashboardLibraryFilter.Recent, (int)page, (int)profilePage),
            _ => null
        };
    }

    public static string WriteLibraryCommand(DashboardLibraryCommand command)
    {
        var operation = command.Operation switch
        {
            DashboardLibraryOperation.SelectGame => "select",
            DashboardLibraryOperation.Launch => "launch",
            DashboardLibraryOperation.LaunchWithProfile => "launch-with-profile",
            DashboardLibraryOperation.LaunchWithoutProfile => "launch-without-profile",
            DashboardLibraryOperation.CancelLaunch => "cancel-launch",
            DashboardLibraryOperation.SetFavorite => "set-favorite",
            DashboardLibraryOperation.ClearFavorite => "clear-favorite",
            DashboardLibraryOperation.SetProfile => "set-profile",
            DashboardLibraryOperation.ClearProfile => "clear-profile",
            _ => throw new ArgumentOutOfRangeException(nameof(command))
        };
        if (!HasValidIds(command.Operation, command.TargetId, command.ProfileId))
            throw new ArgumentException("Invalid library command identifiers.", nameof(command));
        return LibraryCommand + operation + " " + command.TargetId.ToString("N") +
            (command.ProfileId is { } profile ? " " + profile.ToString("N") : string.Empty);
    }

    public static DashboardLibraryCommand? ReadLibraryCommand(string command)
    {
        if (!command.StartsWith(LibraryCommand, StringComparison.Ordinal))
            return null;
        var fields = command[LibraryCommand.Length..].Split(' ');
        if (fields.Length is < 2 or > 3 || !ReadId(fields[1], out var target))
            return null;
        Guid? profile = null;
        if (fields.Length == 3)
        {
            if (!ReadId(fields[2], out var id))
                return null;
            profile = id;
        }
        DashboardLibraryOperation? operation = fields[0] switch
        {
            "select" => DashboardLibraryOperation.SelectGame,
            "launch" => DashboardLibraryOperation.Launch,
            "launch-with-profile" => DashboardLibraryOperation.LaunchWithProfile,
            "launch-without-profile" => DashboardLibraryOperation.LaunchWithoutProfile,
            "cancel-launch" => DashboardLibraryOperation.CancelLaunch,
            "set-favorite" => DashboardLibraryOperation.SetFavorite,
            "clear-favorite" => DashboardLibraryOperation.ClearFavorite,
            "set-profile" => DashboardLibraryOperation.SetProfile,
            "clear-profile" => DashboardLibraryOperation.ClearProfile,
            _ => null
        };
        return operation is { } known && HasValidIds(known, target, profile) ? new(known, target, profile) : null;
    }

    public static string WriteStatusScene(string status, DashboardSteamScene? scene, DashboardSteamSceneState state) => status + SceneStatus +
        (state switch
        {
            DashboardSteamSceneState.Game when scene is { AppId: > 0, ProcessId: > 0 } => FormattableString.Invariant($"{scene.AppId} {scene.ProcessId}"),
            DashboardSteamSceneState.Idle => "none",
            DashboardSteamSceneState.Offline => "offline",
            _ => "uncertain"
        });

    public static bool TryReadStatusScene(string command, out string status, out DashboardSteamScene? scene, out DashboardSteamSceneState state)
    {
        status = command;
        scene = null;
        state = DashboardSteamSceneState.Offline;
        if (!command.StartsWith(Request, StringComparison.Ordinal))
            return false;
        var separator = command.IndexOf(SceneStatus, StringComparison.Ordinal);
        if (separator < 0)
            return false;
        var value = command[(separator + SceneStatus.Length)..];
        if (value is not ("none" or "offline" or "uncertain"))
        {
            var fields = value.Split(' ');
            if (fields.Length != 2 || !ReadUnsigned(fields[0], out var appId) || appId == 0
                || !ReadUnsigned(fields[1], out var pid) || pid is 0 or > int.MaxValue)
                return false;
            scene = new(appId, (int)pid);
        }
        state = value switch
        {
            "offline" => DashboardSteamSceneState.Offline,
            "none" => DashboardSteamSceneState.Idle,
            "uncertain" => DashboardSteamSceneState.Uncertain,
            _ => DashboardSteamSceneState.Game
        };
        status = command[..separator];
        return true;
    }

    public static DashboardSteamScene? ReadSteamScene(uint pid, string appKey)
    {
        const string prefix = "steam.app.";
        return pid is > 0 and <= int.MaxValue && appKey.StartsWith(prefix, StringComparison.Ordinal)
            && ReadUnsigned(appKey.AsSpan(prefix.Length), out var appId) && appId > 0 ? new(appId, (int)pid) : null;
    }

    private static bool ReadUnsigned(ReadOnlySpan<char> value, out uint number)
    {
        number = 0;
        if (value.Length is 0 or > 10 || (value.Length > 1 && value[0] == '0'))
            return false;
        foreach (var digit in value)
        {
            if (digit is < '0' or > '9')
                return false;
        }
        return uint.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out number);
    }

    private static bool ReadId(string value, out Guid id)
    {
        id = default;
        return value.Length == 32 && Guid.TryParseExact(value, "N", out id) && id != Guid.Empty;
    }

    private static bool HasValidIds(DashboardLibraryOperation operation, Guid target, Guid? profile) =>
        target != Guid.Empty && profile != Guid.Empty && (operation switch
        {
            DashboardLibraryOperation.Launch => true,
            DashboardLibraryOperation.LaunchWithProfile or DashboardLibraryOperation.LaunchWithoutProfile
                or DashboardLibraryOperation.SetProfile => profile.HasValue,
            _ => profile is null
        });
}
