namespace MatBiz.Web.Hosting;

/// <summary>
/// The body of a call with JSON: it passes on what comes and stops with a 400 at the escape <c>\u0000</c>, wherever it stands (a text, a key, a custom field). The character itself is no valid JSON
/// anyway. Nothing is kept: a large body costs no memory.
/// </summary>
internal sealed class NulBody(Stream inner) : Stream
{
    // how much of an escape was read: 0 nothing, 1 the backslash, 2 to 5 the "u" and the zeros behind it
    private int _state;

    /// <summary>Whether the escape was there.</summary>
    public bool Found { get; private set; }

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override int Read(byte[] buffer, int offset, int count) => Checked(buffer.AsSpan(offset, count), inner.Read(buffer, offset, count));

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var read = await inner.ReadAsync(buffer, cancellationToken);
        return Checked(buffer.Span, read);
    }

    public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => ReadAsync(buffer.AsMemory(offset, count), cancellationToken).AsTask();

    public override void Flush()
    {
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    private int Checked(ReadOnlySpan<byte> buffer, int read)
    {
        foreach (var b in buffer[..read])
        {
            _state = _state switch
            {
                0 => b == '\\' ? 1 : 0,

                // "\\u0000" is the text \u0000, not the character
                1 => b == 'u' ? 2 : 0,
                _ => b == '0' ? _state + 1 : b == '\\' ? 1 : 0,
            };
            if (_state == 6)
            {
                Found = true;
                throw new BadHttpRequestException("The body contains the character NUL.", StatusCodes.Status400BadRequest);
            }
        }

        return read;
    }
}
