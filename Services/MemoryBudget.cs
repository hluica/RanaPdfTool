namespace RanaPdfTool.Services;

/// <summary>Async byte accounting shared by all concurrent image conversions.</summary>
public sealed class MemoryBudget(long capacityBytes)
{
    private readonly object _gate = new();
    private readonly LinkedList<Waiter> _waiters = new();
    private long _available = capacityBytes;
    private long _reserved;

    public long CapacityBytes { get; } = capacityBytes;
    public long ReservedBytes
    {
        get
        {
            lock (_gate)
                return _reserved;
        }
    }
    public long PeakReservedBytes { get; private set; }

    /// <summary>Synchronous reservation for sequential work; fails instead of waiting.</summary>
    public IDisposable Acquire(long bytes)
    {
        if (bytes < 0)
            throw new ArgumentOutOfRangeException(nameof(bytes));
        lock (_gate)
        {
            if (bytes > CapacityBytes)
                throw new RanaPdfTool.Errors.MemoryBudgetExceededException(bytes, CapacityBytes);
            if (_waiters.Count != 0 || _available < bytes)
                throw new InvalidOperationException("The memory budget is busy.");
            Reserve(bytes);
            return new Lease(this, bytes);
        }
    }

    public async ValueTask<IDisposable> AcquireAsync(long bytes, CancellationToken cancellationToken)
    {
        if (bytes < 0)
            throw new ArgumentOutOfRangeException(nameof(bytes));
        cancellationToken.ThrowIfCancellationRequested();

        lock (_gate)
        {
            if (bytes > CapacityBytes)
                throw new RanaPdfTool.Errors.MemoryBudgetExceededException(bytes, CapacityBytes);
            if (_waiters.Count == 0 && _available >= bytes)
            {
                Reserve(bytes);
                return new Lease(this, bytes);
            }
        }

        var waiter = new Waiter(bytes);
        LinkedListNode<Waiter> node;
        lock (_gate)
            node = _waiters.AddLast(waiter);

        using (cancellationToken.Register(() =>
        {
            bool removed = false;
            lock (_gate)
            {
                if (node.List != null)
                {
                    _waiters.Remove(node);
                    removed = true;
                }
            }
            if (removed)
                _ = waiter.Completion.TrySetCanceled(cancellationToken);
        }))
        {
            _ = await waiter.Completion.Task.ConfigureAwait(false);
        }

        return new Lease(this, bytes);
    }

    private void Reserve(long bytes)
    {
        _available -= bytes;
        _reserved += bytes;
        if (_reserved > PeakReservedBytes)
            PeakReservedBytes = _reserved;
    }

    private void Release(long bytes)
    {
        lock (_gate)
        {
            _available += bytes;
            _reserved -= bytes;
            while (_waiters.First is { } first && first.Value.Bytes <= _available)
            {
                var waiter = first.Value;
                _waiters.RemoveFirst();
                Reserve(waiter.Bytes);
                _ = waiter.Completion.TrySetResult(true);
            }
        }
    }

    private sealed class Waiter(long bytes)
    {
        public long Bytes { get; } = bytes;
        public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private sealed class Lease(MemoryBudget owner, long bytes) : IDisposable
    {
        private int _released;
        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
                owner.Release(bytes);
        }
    }
}
