using MetaQuestTrayTool.Bridge.Dashboard;

namespace MetaQuestTrayTool.Services;

/// <summary>
/// Grants dashboard actions only against the latest bounded library response on one authenticated overlay server.
/// The tray's session manager still validates current inventory, capability, association and lifecycle state.
/// </summary>
public sealed class DashboardLibraryAccess(Func<DashboardLibraryQuery, DashboardLibrarySnapshot> snapshot,
    Func<DashboardLibraryCommand, bool> dispatch, Func<DateTimeOffset>? utcNow = null)
{
    private static readonly TimeSpan Lease = TimeSpan.FromSeconds(6);
    private readonly Func<DateTimeOffset> _now = utcNow ?? (() => DateTimeOffset.UtcNow);
    private DashboardLibrarySnapshot? _issued;
    private DateTimeOffset _issuedAt;

    public DashboardLibrarySnapshot Read(DashboardLibraryQuery query)
    {
        Clear();
        var value = snapshot(query);
        var session = value.Session is { } running
            ? running with { GameName = Limit(running.GameName, 96), Status = Limit(running.Status, 64), Detail = LimitOptional(running.Detail, 128) }
            : null;
        _issued = new(query,
            Math.Clamp(value.PageCount, 0, DashboardWire.LibraryMaxPageIndex + 1),
            Math.Clamp(value.ProfilePageCount, 0, DashboardWire.LibraryMaxPageIndex + 1),
            value.Games.Take(DashboardWire.LibraryPageSize).Select(game => game with
            {
                Name = Limit(game.Name, 96),
                Storefront = Limit(game.Storefront, 32),
                LaunchDetail = LimitOptional(game.LaunchDetail, 128),
                ProfileName = LimitOptional(game.ProfileName, 72)
            }).ToArray(),
            value.Profiles.Take(DashboardWire.ProfilePageSize).Select(profile => profile with { Name = Limit(profile.Name, 72) }).ToArray(),
            session, LimitOptional(value.Notice, 128));
        _issuedAt = _now();
        return _issued;
    }

    public void Clear() => _issued = null;

    public bool TryDispatch(DashboardLibraryCommand command)
    {
        var elapsed = _now() - _issuedAt;
        if (_issued is not { } library || elapsed < TimeSpan.Zero || elapsed >= Lease)
        {
            Clear();
            return false;
        }

        if (command.Operation == DashboardLibraryOperation.CancelLaunch)
            return library.Session is { CanCancel: true } session && session.Id == command.TargetId && dispatch(command);
        var game = library.Games.FirstOrDefault(row => row.Id == command.TargetId);
        if (game is null)
            return false;

        var permitted = command.Operation switch
        {
            DashboardLibraryOperation.SelectGame => true,
            DashboardLibraryOperation.SetFavorite => !game.Favorite,
            DashboardLibraryOperation.ClearFavorite => game.Favorite,
            DashboardLibraryOperation.SetProfile => library.Profiles.Any(profile => profile.Id == command.ProfileId),
            DashboardLibraryOperation.ClearProfile => game.ProfileId is not null,
            DashboardLibraryOperation.Launch => game.Installed && game.CanLaunch && AllowsDefaultLaunch(game, command.ProfileId),
            DashboardLibraryOperation.LaunchWithProfile or DashboardLibraryOperation.LaunchWithoutProfile =>
                game.Installed && game.CanLaunch && game.ProfilePolicy == DashboardGameProfilePolicy.Ask &&
                game.ProfileId is { } associated && associated == command.ProfileId,
            _ => false
        };
        return permitted && dispatch(command);
    }

    private static bool AllowsDefaultLaunch(DashboardGame game, Guid? expected) =>
        game.ProfileId is not { } associated ? expected is null : game.ProfilePolicy switch
        {
            DashboardGameProfilePolicy.Never => expected is null,
            DashboardGameProfilePolicy.Automatic => expected == associated,
            _ => false
        };

    private static string Limit(string text, int length)
    {
        var limited = text[..Math.Min(text.Length, length)];
        return limited.Any(char.IsControl)
            ? new string(limited.Select(ch => char.IsControl(ch) ? ' ' : ch).ToArray())
            : limited;
    }

    private static string? LimitOptional(string? text, int length) => text is null ? null : Limit(text, length);
}
