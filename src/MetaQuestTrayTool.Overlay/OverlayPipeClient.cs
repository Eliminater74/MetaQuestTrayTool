#nullable enable
using System.IO.Pipes;
using System.Security.Principal;
using System.Text;
using MetaQuestTrayTool.Bridge.Security;

namespace MetaQuestTrayTool.Overlay;

public enum OverlayPipeOutcome
{
    /// <summary>The verified tray answered.</summary>
    Ok,

    /// <summary>No endpoint (the tray's overlay pipe is not running).</summary>
    Unavailable,

    /// <summary>Something else serves the pipe name. Nothing was sent to it, the token least of all.</summary>
    Untrusted,

    /// <summary>The verified tray did not answer in time, or the connection broke.</summary>
    Failed
}

/// <summary>One exchange's result. <see cref="Detail"/> never contains the token or the command.</summary>
public sealed record OverlayPipeResult(OverlayPipeOutcome Outcome, string Reply, string Detail);

/// <summary>
/// SEC-012: the companion's side of the overlay pipe. Before a single byte is written, the endpoint is checked with
/// the bridge's verifier: served from this Windows session, by the tray's own <c>MetaQuestTrayTool.exe</c>, and owned
/// by Administrators / SYSTEM (elevated tray) or by this user (unelevated tray). A process that takes the pipe name
/// therefore never receives the token. The connection offers identification-level impersonation only, and every step
/// has a time limit.
/// </summary>
public static class OverlayPipeClient
{
    // Bounds the reply including four monitor metadata rows and worst-case escaped, local window labels.
    public const int MaxReplyBytes = 24 * 1024;

    /// <summary>The tray executable a companion in <paramref name="companionDirectory"/> trusts: <c>..\MetaQuestTrayTool.exe</c> from <c>overlay\</c>, else beside it.</summary>
    public static string ExpectedTrayPath(string companionDirectory)
    {
        var directory = Path.GetFullPath(companionDirectory).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        var root = string.Equals(Path.GetFileName(directory), "overlay", StringComparison.OrdinalIgnoreCase)
            ? Path.GetDirectoryName(directory)!
            : directory;
        return Path.Combine(root, "MetaQuestTrayTool.exe");
    }

    /// <summary>The verification decision on what Windows reported about the endpoint (pure, for tests).</summary>
    public static (bool Trusted, string Reason) Verify(BridgeEndpointFacts endpoint, BridgeTokenIdentity self, string expectedTrayPath)
    {
        var (trust, reason) = BridgeEndpointVerifier.Evaluate(endpoint, self, expectedTrayPath);
        return (trust != BridgeEndpointTrust.Untrusted, reason);
    }

    public static OverlayPipeResult Send(string pipeName, string token, string command, string expectedTrayPath,
        TimeSpan connectTimeout, TimeSpan ioTimeout, CancellationToken cancellationToken = default)
    {
        var line = OverlayInteraction.AuthLine(token, command);
        using var pipe = new NamedPipeClientStream(".", pipeName, PipeDirection.InOut, PipeOptions.Asynchronous, TokenImpersonationLevel.Identification);
        try
        {
            pipe.ConnectAsync((int)connectTimeout.TotalMilliseconds, cancellationToken).GetAwaiter().GetResult();
        }
        catch (TimeoutException)
        {
            return new(OverlayPipeOutcome.Unavailable, string.Empty, "the tray's overlay pipe is not available");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new(OverlayPipeOutcome.Unavailable, string.Empty, "the tray's overlay pipe refused the connection (" + ex.GetType().Name + ")");
        }

        using (pipe)
        {
            BridgeTokenIdentity self;
            BridgeEndpointFacts facts;
            try
            {
                self = BridgeTokenInspector.CurrentProcess();
                facts = BridgeEndpointVerifier.Inspect(pipe.SafePipeHandle);
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException)
            {
                return new(OverlayPipeOutcome.Untrusted, string.Empty, "the endpoint could not be identified; nothing was sent");
            }

            var (trusted, reason) = Verify(facts, self, expectedTrayPath);
            if (!trusted)
            {
                return new(OverlayPipeOutcome.Untrusted, string.Empty, reason + "; nothing was sent");
            }

            try
            {
                using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                cts.CancelAfter(ioTimeout);
                var bytes = Encoding.UTF8.GetBytes(line + "\n");
                pipe.WriteAsync(bytes, cts.Token).AsTask().GetAwaiter().GetResult();
                pipe.FlushAsync(cts.Token).GetAwaiter().GetResult();
                var reply = ReadLine(pipe, cts.Token);
                return reply is null
                    ? new(OverlayPipeOutcome.Failed, string.Empty, "the tray did not answer")
                    : new(OverlayPipeOutcome.Ok, reply, "verified tray: " + reason);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return new(OverlayPipeOutcome.Failed, string.Empty, $"the tray did not answer within {ioTimeout.TotalSeconds:0.#} s");
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException)
            {
                return new(OverlayPipeOutcome.Failed, string.Empty, "the connection to the tray broke (" + ex.GetType().Name + ")");
            }
        }
    }

    private static string? ReadLine(Stream stream, CancellationToken token)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[1024];
        while (buffer.Length <= MaxReplyBytes)
        {
            var read = stream.ReadAsync(chunk, token).AsTask().GetAwaiter().GetResult();
            if (read == 0)
            {
                return buffer.Length == 0 ? null : Encoding.UTF8.GetString(buffer.ToArray());
            }

            var newline = Array.IndexOf(chunk, (byte)'\n', 0, read);
            var length = newline < 0 ? read : newline;
            if (buffer.Length + length > MaxReplyBytes)
                return null;

            buffer.Write(chunk, 0, length);
            if (newline >= 0)
            {
                return Encoding.UTF8.GetString(buffer.ToArray()).TrimEnd('\r');
            }
        }

        return null;
    }
}

/// <summary>
/// How long the companion waits after a failed exchange before trying again: 1 s, doubling to 30 s, so a missing or
/// untrusted endpoint is not hammered every frame. A success resets it.
/// </summary>
public sealed class OverlayPipeBackoff
{
    public static readonly TimeSpan First = TimeSpan.FromSeconds(1);
    public static readonly TimeSpan Maximum = TimeSpan.FromSeconds(30);

    private readonly Func<DateTime> _utcNow;
    private TimeSpan _delay = TimeSpan.Zero;
    private DateTime _nextAttempt = DateTime.MinValue;

    public OverlayPipeBackoff(Func<DateTime>? utcNow = null) => _utcNow = utcNow ?? (() => DateTime.UtcNow);

    public bool MayTry => _utcNow() >= _nextAttempt;

    public TimeSpan RetryIn
    {
        get
        {
            var remaining = _nextAttempt - _utcNow();
            return remaining > TimeSpan.Zero ? remaining : TimeSpan.Zero;
        }
    }

    public TimeSpan CurrentDelay => _delay;

    public void Record(OverlayPipeOutcome outcome)
    {
        if (outcome == OverlayPipeOutcome.Ok)
        {
            _delay = TimeSpan.Zero;
            _nextAttempt = DateTime.MinValue;
            return;
        }

        _delay = _delay == TimeSpan.Zero ? First : TimeSpan.FromTicks(Math.Min(_delay.Ticks * 2, Maximum.Ticks));
        _nextAttempt = _utcNow() + _delay;
    }
}
