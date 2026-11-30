using ServiceBusExplorer.Core.Abstractions;

namespace ServiceBusExplorer.Api.Connections;

/// <summary>
/// The providers the API holds open, each with the id of the stored connection it was connected from, and which of
/// them is the active one: the one a request acts on when it names none. A provider that left the registry is
/// disconnected and disposed only once no request still uses it.
/// </summary>
public sealed class ProviderRegistry
{
    /// <summary>How many providers can be open at once.</summary>
    public const int MaxOpen = 10;

    private readonly Lock _lock = new();
    private readonly List<Entry> _open = [];
    private Entry? _active;

    /// <summary>Where a failure to disconnect or dispose a provider is logged, by its type.</summary>
    public ILogger? Logger { get; set; }

    /// <summary>The active provider and the id of its stored connection; both null when nothing is open, the id null when its stored connection was deleted.</summary>
    public (IMessagingProvider? Provider, string? ConnectionId) Active
    {
        get { lock (_lock) return (_active?.Provider, _active?.ConnectionId); }
    }

    /// <summary>The open providers, oldest first, each with the id of its stored connection.</summary>
    public IReadOnlyList<(string? ConnectionId, IMessagingProvider Provider)> Open
    {
        get { lock (_lock) return [.. _open.Select(entry => (entry.ConnectionId, entry.Provider))]; }
    }

    /// <summary>The open provider of a stored connection; null when that connection is not open.</summary>
    public IMessagingProvider? Get(string connectionId)
    {
        lock (_lock) return _open.LastOrDefault(entry => entry.ConnectionId == connectionId)?.Provider;
    }

    /// <summary>
    /// Makes a connected provider the active one. Without <paramref name="keepOthers"/> every other open provider is
    /// closed, which is what connecting has always done. With it the others stay open; a provider already open for
    /// the same connection is closed and replaced. False, and nothing changed, when <see cref="MaxOpen"/> are open
    /// already: the caller still owns the provider it brought.
    /// </summary>
    public async Task<bool> OpenAsync(string connectionId, IMessagingProvider provider, bool keepOthers = false)
    {
        List<Entry> leaving;
        lock (_lock)
        {
            leaving = keepOthers ? [.. _open.Where(entry => entry.ConnectionId == connectionId)] : [.. _open];
            if (_open.Count - leaving.Count >= MaxOpen) return false;

            foreach (var entry in leaving) _open.Remove(entry);
            _active = new Entry(provider, connectionId);
            _open.Add(_active);
        }

        foreach (var entry in leaving) await RetireAsync(entry);
        return true;
    }

    /// <summary>
    /// Closes the open provider of a stored connection; false when that connection is not open. When it was the
    /// active one, the provider opened last among the rest becomes active.
    /// </summary>
    public async Task<bool> CloseAsync(string connectionId)
    {
        Entry? leaving;
        lock (_lock)
        {
            leaving = _open.LastOrDefault(entry => entry.ConnectionId == connectionId);
            if (leaving is null) return false;
            Remove(leaving);
        }

        await RetireAsync(leaving);
        return true;
    }

    /// <summary>
    /// Closes one open provider, the very one given; false when it is not open any more. When it was the active one,
    /// the provider opened last among the rest becomes active.
    /// </summary>
    public async Task<bool> CloseAsync(IMessagingProvider provider)
    {
        Entry? leaving;
        lock (_lock)
        {
            leaving = _open.FirstOrDefault(entry => ReferenceEquals(entry.Provider, provider));
            if (leaving is null) return false;
            Remove(leaving);
        }

        await RetireAsync(leaving);
        return true;
    }

    /// <summary>Closes the active provider; false when nothing is open. The provider opened last among the rest becomes active.</summary>
    public async Task<bool> CloseActiveAsync()
    {
        Entry? leaving;
        lock (_lock)
        {
            leaving = _active;
            if (leaving is null) return false;
            Remove(leaving);
        }

        await RetireAsync(leaving);
        return true;
    }

    /// <summary>Closes every open provider.</summary>
    public async Task CloseAllAsync()
    {
        List<Entry> leaving;
        lock (_lock)
        {
            leaving = [.. _open];
            _open.Clear();
            _active = null;
        }

        foreach (var entry in leaving) await RetireAsync(entry);
    }

    /// <summary>
    /// Makes the open provider of a stored connection the active one and closes nothing; false when that connection
    /// is not open. The id is matched exactly.
    /// </summary>
    public bool Activate(string connectionId)
    {
        lock (_lock)
        {
            var entry = _open.LastOrDefault(open => string.Equals(open.ConnectionId, connectionId, StringComparison.Ordinal));
            if (entry is null) return false;
            _active = entry;
            return true;
        }
    }

    /// <summary>Forgets the id of a stored connection that was deleted; its provider stays open with no id.</summary>
    public void Detach(string connectionId)
    {
        lock (_lock)
        {
            foreach (var entry in _open.Where(entry => entry.ConnectionId == connectionId)) entry.ConnectionId = null;
        }
    }

    /// <summary>
    /// Says a request uses the active provider until the lease is disposed, so a close meanwhile waits for it; null
    /// when nothing is open.
    /// </summary>
    public ProviderLease? Lease()
    {
        lock (_lock) return _active is null ? null : Take(_active);
    }

    /// <summary>
    /// Says a request uses the open provider of a stored connection until the lease is disposed; null when that
    /// connection is not open. The id is matched exactly.
    /// </summary>
    public ProviderLease? Lease(string connectionId)
    {
        lock (_lock) return _open.LastOrDefault(entry => string.Equals(entry.ConnectionId, connectionId, StringComparison.Ordinal)) is { } entry ? Take(entry) : null;
    }

    private ProviderLease Take(Entry entry)
    {
        entry.Leases++;
        return new ProviderLease(this, entry);
    }

    private void Remove(Entry entry)
    {
        _open.Remove(entry);
        if (ReferenceEquals(_active, entry)) _active = _open.LastOrDefault();
    }

    private async Task RetireAsync(Entry entry)
    {
        lock (_lock)
        {
            entry.Retired = true;
            if (entry.Leases > 0 || entry.Disposed) return;
            entry.Disposed = true;
        }

        await DisposeAsync(entry.Provider);
    }

    private async Task ReleaseAsync(Entry entry)
    {
        lock (_lock)
        {
            entry.Leases--;
            if (entry.Leases > 0 || !entry.Retired || entry.Disposed) return;
            entry.Disposed = true;
        }

        await DisposeAsync(entry.Provider);
    }

    private async Task DisposeAsync(IMessagingProvider provider)
    {
        try
        {
            await provider.DisconnectAsync();
            await provider.DisposeAsync();
        }
        catch (Exception ex)
        {
            Logger?.LogWarning("Error disposing a messaging provider ({ExceptionType})", ex.GetType().Name);
        }
    }

    internal sealed class Entry(IMessagingProvider provider, string? connectionId)
    {
        public IMessagingProvider Provider { get; } = provider;
        public string? ConnectionId { get; set; } = connectionId;
        public int Leases { get; set; }
        public bool Retired { get; set; }
        public bool Disposed { get; set; }
    }

    /// <summary>One request's hold on an open provider; disposing it lets a close that waited go on.</summary>
    public sealed class ProviderLease : IAsyncDisposable
    {
        private readonly ProviderRegistry registry;
        private readonly Entry entry;
        private int _released;

        internal ProviderLease(ProviderRegistry registry, Entry entry)
        {
            this.registry = registry;
            this.entry = entry;
            Provider = entry.Provider;
            ConnectionId = entry.ConnectionId;
        }

        /// <summary>The provider held.</summary>
        public IMessagingProvider Provider { get; }

        /// <summary>The id of its stored connection when the lease was taken; null when that connection was deleted.</summary>
        public string? ConnectionId { get; }

        /// <inheritdoc />

        public ValueTask DisposeAsync() =>
            Interlocked.Exchange(ref _released, 1) == 0 ? new ValueTask(registry.ReleaseAsync(entry)) : ValueTask.CompletedTask;
    }
}
