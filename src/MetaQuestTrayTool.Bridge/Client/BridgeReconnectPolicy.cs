namespace MetaQuestTrayTool.Bridge.Client;

/// <summary>
/// Conservative polling for clients that show live status. A reachable backend is polled at
/// <see cref="ConnectedInterval"/>; each failure doubles the wait up to <see cref="MaximumInterval"/>. A client never
/// starts the backend or a privileged process when a poll fails, so there is no reconnect loop that could prompt UAC.
/// </summary>
public static class BridgeReconnectPolicy
{
    public static readonly TimeSpan ConnectedInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan FirstRetryInterval = TimeSpan.FromSeconds(5);
    public static readonly TimeSpan MaximumInterval = TimeSpan.FromSeconds(60);

    public static TimeSpan Next(TimeSpan current, bool succeeded)
    {
        if (succeeded)
        {
            return ConnectedInterval;
        }

        if (current < FirstRetryInterval)
        {
            return FirstRetryInterval;
        }

        var doubled = TimeSpan.FromTicks(Math.Min(current.Ticks * 2, MaximumInterval.Ticks));
        return doubled < FirstRetryInterval ? FirstRetryInterval : doubled;
    }

    /// <summary>Whether a state means "keep polling at the connected interval".</summary>
    public static bool IsHealthy(BridgeConnectionState state) =>
        state is BridgeConnectionState.Connected or BridgeConnectionState.AuthorizationRequired;
}
