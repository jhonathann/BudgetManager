namespace BudgetManager.Ui.Tests.Updates;

/// <summary>
/// A download's body: these bytes, then nothing more ever arrives (a connection that stalls), or more, forever. A
/// stalled read can ignore its token once it has started, as Android's network stream does.
/// </summary>
internal sealed class StallingStream(byte[] first, bool endless = false, bool ignoresToken = false) : Stream
{
    private readonly TaskCompletionSource _never = new();
    private int _sent;

    /// <summary>Completes once a read is stalled.</summary>
    public TaskCompletionSource Stalled { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => false;

    public override long Length => throw new NotSupportedException();

    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        if (_sent < first.Length || endless)
        {
            var count = Math.Min(buffer.Length, first.Length - (_sent % first.Length));
            first.AsMemory(_sent % first.Length, count).CopyTo(buffer);
            _sent += count;
            return count;
        }

        Stalled.TrySetResult();
        if (ignoresToken)
        {
            await _never.Task;
        }

        await Task.Delay(Timeout.Infinite, cancellationToken);
        return 0;
    }

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    public override void Flush() => throw new NotSupportedException();

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
}
