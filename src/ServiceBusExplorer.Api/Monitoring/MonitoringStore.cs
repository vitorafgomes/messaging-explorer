using System.Collections.Concurrent;

namespace ServiceBusExplorer.Api.Monitoring;

/// <summary>
/// The snapshots the Monitoring poll collected, kept apart for each provider they were read from, at most
/// <see cref="MaxEntries"/> each, with when the last poll of each failed.
/// </summary>
public class MonitoringStore
{
    private const int MaxEntries = 120;
    private static readonly object Unnamed = new();
    private readonly ConcurrentDictionary<object, Bucket> _buckets = new(ReferenceEqualityComparer.Instance);
    private volatile object _writtenLast = Unnamed;

    /// <summary>Keeps a snapshot with the others of the provider it was read from.</summary>
    public void Add(MonitoringSnapshot snapshot)
    {
        var source = snapshot.Source ?? Unnamed;
        _writtenLast = source;
        Of(source).Add(snapshot);
    }

    /// <summary>Records that a poll of a provider failed; the next snapshot of it clears that.</summary>
    public void RecordFailure(object? source, DateTimeOffset at)
    {
        var key = source ?? Unnamed;
        _writtenLast = key;
        Of(key).Fail(at);
    }

    /// <summary>Records that a poll failed, for the provider written for last.</summary>
    public void RecordFailure(DateTimeOffset at) => RecordFailure(_writtenLast, at);

    /// <summary>When the last poll of a provider failed; null once a later poll succeeded or none failed.</summary>
    public DateTimeOffset? LastFailureAtOf(object? source) => Find(source)?.LastFailureAt;

    /// <summary>When the last poll failed, for the provider a snapshot was kept for last.</summary>
    public DateTimeOffset? LastFailureAt => LastFailureAtOf(_writtenLast);

    /// <summary>The newest snapshot of a provider; null when none was kept for it.</summary>
    public MonitoringSnapshot? GetLatest(object? source) => Find(source)?.Latest();

    /// <summary>The newest snapshot of the provider one was kept for last.</summary>
    public MonitoringSnapshot? GetLatest() => GetLatest(_writtenLast);

    /// <summary>The newest <paramref name="count"/> snapshots of a provider, oldest first.</summary>
    public MonitoringSnapshot[] GetHistory(object? source, int count) => Find(source)?.History(count) ?? [];

    /// <summary>The newest <paramref name="count"/> snapshots of the provider one was kept for last.</summary>
    public MonitoringSnapshot[] GetHistory(int count) => GetHistory(_writtenLast, count);

    /// <summary>Forgets everything kept for a provider.</summary>
    public void Forget(object source) => _buckets.TryRemove(source, out _);

    /// <summary>Forgets everything.</summary>
    public void Clear() => _buckets.Clear();

    private Bucket Of(object source) => _buckets.GetOrAdd(source, _ => new Bucket());

    private Bucket? Find(object? source) => _buckets.TryGetValue(source ?? Unnamed, out var bucket) ? bucket : null;

    private sealed class Bucket
    {
        private readonly Lock _lock = new();
        private readonly Queue<MonitoringSnapshot> _snapshots = new();
        private DateTimeOffset? _lastFailureAt;

        public DateTimeOffset? LastFailureAt
        {
            get { lock (_lock) return _lastFailureAt; }
        }

        public void Add(MonitoringSnapshot snapshot)
        {
            lock (_lock)
            {
                _snapshots.Enqueue(snapshot);
                while (_snapshots.Count > MaxEntries) _snapshots.Dequeue();
                _lastFailureAt = null;
            }
        }

        public void Fail(DateTimeOffset at)
        {
            lock (_lock) _lastFailureAt = at;
        }

        public MonitoringSnapshot? Latest()
        {
            lock (_lock) return _snapshots.Count > 0 ? _snapshots.Last() : null;
        }

        public MonitoringSnapshot[] History(int count)
        {
            lock (_lock) return [.. _snapshots.Skip(Math.Max(0, _snapshots.Count - count))];
        }
    }
}
