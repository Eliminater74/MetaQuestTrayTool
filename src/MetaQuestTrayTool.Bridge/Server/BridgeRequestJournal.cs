using System.Text.Json;
using MetaQuestTrayTool.Bridge.Protocol;

namespace MetaQuestTrayTool.Bridge.Server;

/// <summary>
/// Outcomes of mutating requests by request identifier, bounded in size and age. It makes retries safe (a
/// non-idempotent request is never executed twice for one identifier) and lets a client whose reply was lost, timed
/// out or abandoned learn what actually happened instead of assuming a rollback.
/// </summary>
public sealed class BridgeRequestJournal
{
    public const int Capacity = 256;
    public static readonly TimeSpan Retention = TimeSpan.FromMinutes(15);

    private readonly object _sync = new();
    private readonly Dictionary<Guid, Entry> _entries = new();
    private readonly LinkedList<Guid> _order = new();
    private readonly Func<DateTimeOffset> _utcNow;

    public BridgeRequestJournal(Func<DateTimeOffset>? utcNow = null) => _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);

    public sealed record Entry
    {
        public required Guid RequestId { get; init; }
        public required BridgeOperation Operation { get; init; }
        public required DateTimeOffset StartedUtc { get; init; }
        public bool Pending { get; init; } = true;
        public BridgeStatus? Status { get; init; }
        public bool Executed { get; init; }
        public string Message { get; init; } = string.Empty;
        public JsonElement? Payload { get; init; }
        public DateTimeOffset? CompletedUtc { get; init; }
    }

    public int Count
    {
        get
        {
            lock (_sync)
            {
                Prune();
                return _entries.Count;
            }
        }
    }

    /// <summary>
    /// Records a new request as pending. False (with the existing entry) when the identifier is still running or
    /// already executed a change: such a request is never run again. An identifier whose earlier attempt was refused
    /// before anything ran (changes off, busy, blocked) may be retried.
    /// </summary>
    public bool TryBegin(Guid requestId, BridgeOperation operation, out Entry existing)
    {
        lock (_sync)
        {
            Prune();
            if (_entries.TryGetValue(requestId, out existing!))
            {
                if (existing.Pending || existing.Executed)
                {
                    return false;
                }

                existing = new Entry { RequestId = requestId, Operation = operation, StartedUtc = _utcNow() };
                _entries[requestId] = existing;
                _order.Remove(requestId);
                _order.AddLast(requestId);
                return true;
            }

            if (_entries.Count >= Capacity)
            {
                // Oldest completed entry goes first; a pending one is kept so its outcome can still be recorded.
                var victim = _order.FirstOrDefault(id => !_entries[id].Pending);
                if (victim == Guid.Empty)
                {
                    victim = _order.First!.Value;
                }

                _order.Remove(victim);
                _entries.Remove(victim);
            }

            existing = new Entry { RequestId = requestId, Operation = operation, StartedUtc = _utcNow() };
            _entries[requestId] = existing;
            _order.AddLast(requestId);
            return true;
        }
    }

    public void Complete(Guid requestId, BridgeStatus status, bool executed, string message, JsonElement? payload)
    {
        lock (_sync)
        {
            if (!_entries.TryGetValue(requestId, out var entry))
            {
                return;
            }

            _entries[requestId] = entry with
            {
                Pending = false,
                Status = status,
                Executed = executed,
                Message = message,
                Payload = payload,
                CompletedUtc = _utcNow()
            };
        }
    }

    public bool TryGet(Guid requestId, out Entry entry)
    {
        lock (_sync)
        {
            Prune();
            return _entries.TryGetValue(requestId, out entry!);
        }
    }

    private void Prune()
    {
        var cutoff = _utcNow() - Retention;
        while (_order.First is { } first)
        {
            var entry = _entries[first.Value];
            if (entry.Pending || (entry.CompletedUtc ?? entry.StartedUtc) >= cutoff)
            {
                break;
            }

            _order.RemoveFirst();
            _entries.Remove(first.Value);
        }
    }
}
