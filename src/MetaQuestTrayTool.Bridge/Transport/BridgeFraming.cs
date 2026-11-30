using System.Buffers.Binary;

namespace MetaQuestTrayTool.Bridge.Transport;

/// <summary>Why a frame could not be read.</summary>
public enum FrameReadError
{
    None,
    EndOfStream,
    TooLarge,
    Empty,
    TimedOut
}

/// <summary>
/// Length-prefixed frames: a 4-byte little-endian length, then that many bytes. The length is checked against the
/// caller's limit before any buffer is allocated, so an oversized or hostile length costs four bytes of reading.
/// Every read and write is bounded by a timeout through cancellation (the pipe is opened for overlapped I/O, so
/// cancellation really interrupts the operation).
/// </summary>
public static class BridgeFraming
{
    public const int HeaderLength = 4;

    public static async Task WriteFrameAsync(Stream stream, ReadOnlyMemory<byte> payload, int maxLength, TimeSpan timeout, CancellationToken cancellationToken)
    {
        if (payload.Length == 0 || payload.Length > maxLength)
        {
            throw new ArgumentOutOfRangeException(nameof(payload), "Frame length outside the protocol limit.");
        }

        var header = new byte[HeaderLength];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        await stream.WriteAsync(header, cts.Token).ConfigureAwait(false);
        await stream.WriteAsync(payload, cts.Token).ConfigureAwait(false);
        await stream.FlushAsync(cts.Token).ConfigureAwait(false);
    }

    public static async Task<(FrameReadError Error, byte[]? Payload)> ReadFrameAsync(Stream stream, int maxLength, TimeSpan timeout, CancellationToken cancellationToken)
    {
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        cts.CancelAfter(timeout);
        try
        {
            var header = new byte[HeaderLength];
            if (!await ReadExactlyAsync(stream, header, cts.Token).ConfigureAwait(false))
            {
                return (FrameReadError.EndOfStream, null);
            }

            var length = BinaryPrimitives.ReadInt32LittleEndian(header);
            if (length == 0)
            {
                return (FrameReadError.Empty, null);
            }

            if (length < 0 || length > maxLength)
            {
                return (FrameReadError.TooLarge, null);
            }

            var payload = new byte[length];
            return await ReadExactlyAsync(stream, payload, cts.Token).ConfigureAwait(false)
                ? (FrameReadError.None, payload)
                : (FrameReadError.EndOfStream, null);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return (FrameReadError.TimedOut, null);
        }
    }

    /// <summary>Reads exactly <paramref name="buffer"/>.Length bytes; false when the stream ends first.</summary>
    public static async Task<bool> ReadExactlyAsync(Stream stream, Memory<byte> buffer, CancellationToken cancellationToken)
    {
        var total = 0;
        while (total < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer[total..], cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return false;
            }

            total += read;
        }

        return true;
    }
}
