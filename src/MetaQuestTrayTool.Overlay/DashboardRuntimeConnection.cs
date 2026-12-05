#nullable enable
namespace MetaQuestTrayTool.Overlay;

/// <summary>One native session at a time. Attempts are spaced even when the runtime exits immediately.</summary>
public sealed class DashboardRuntimeConnection<T>(Func<T?> connect) : IDisposable where T : class, IDisposable
{
    private const int RetryMilliseconds = 2000;
    private T? _session;
    private long _retryAt;
    private bool _disposed;

    public T? Update(long now)
    {
        if (_disposed || _session is not null || now < _retryAt)
            return _session;

        _retryAt = now + RetryMilliseconds;
        return _session = connect();
    }

    public void Disconnect(long now)
    {
        _retryAt = now + RetryMilliseconds;
        DisposeSession();
    }

    public void Dispose()
    {
        _disposed = true;
        DisposeSession();
    }

    private void DisposeSession()
    {
        var session = _session;
        _session = null;
        session?.Dispose();
    }
}
