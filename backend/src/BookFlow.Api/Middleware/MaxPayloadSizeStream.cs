namespace BookFlow.Api.Middleware;

/// <summary>
/// A stream wrapper that enforces an upper bound on the number of bytes read from the request body.
/// Protects against chunked or streaming JSON payloads exceeding the permitted payload size (1 MB).
/// </summary>
public class MaxPayloadSizeStream : Stream
{
    private readonly Stream _innerStream;
    private readonly long _maxSizeBytes;
    private long _totalBytesRead;

    public MaxPayloadSizeStream(Stream innerStream, long maxSizeBytes)
    {
        _innerStream = innerStream ?? throw new ArgumentNullException(nameof(innerStream));
        _maxSizeBytes = maxSizeBytes;
    }

    public override bool CanRead => _innerStream.CanRead;
    public override bool CanSeek => _innerStream.CanSeek;
    public override bool CanWrite => _innerStream.CanWrite;
    public override long Length => _innerStream.Length;

    public override long Position
    {
        get => _innerStream.Position;
        set => _innerStream.Position = value;
    }

    public override void Flush() => _innerStream.Flush();
    public override Task FlushAsync(CancellationToken cancellationToken) => _innerStream.FlushAsync(cancellationToken);

    public override int Read(byte[] buffer, int offset, int count)
    {
        var read = _innerStream.Read(buffer, offset, count);
        CheckLimit(read);
        return read;
    }

    public override async Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken)
    {
        var read = await _innerStream.ReadAsync(buffer.AsMemory(offset, count), cancellationToken);
        CheckLimit(read);
        return read;
    }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await _innerStream.ReadAsync(buffer, cancellationToken);
        CheckLimit(read);
        return read;
    }

    private void CheckLimit(int bytesRead)
    {
        _totalBytesRead += bytesRead;
        if (_totalBytesRead > _maxSizeBytes)
        {
            throw new BadHttpRequestException(
                "The request payload exceeds the maximum allowed size of 1 MB.",
                StatusCodes.Status413PayloadTooLarge);
        }
    }

    public override long Seek(long offset, SeekOrigin origin) => _innerStream.Seek(offset, origin);
    public override void SetLength(long value) => _innerStream.SetLength(value);
    public override void Write(byte[] buffer, int offset, int count) => _innerStream.Write(buffer, offset, count);
    public override Task WriteAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) =>
        _innerStream.WriteAsync(buffer, offset, count, cancellationToken);
    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) =>
        _innerStream.WriteAsync(buffer, cancellationToken);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _innerStream.Dispose();
        }
        base.Dispose(disposing);
    }
}
