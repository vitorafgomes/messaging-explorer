using ServiceBusExplorer.Api.Controllers;
using ServiceBusExplorer.Api.History;
using ServiceBusExplorer.Core.Abstractions;

namespace ServiceBusExplorer.Api.Monitoring;

/// <summary>
/// Polls the counts of every queue and subscription of the connected broker on a fixed period and keeps them in
/// <see cref="MonitoringStore"/>. A tick that finds the previous poll still running is skipped.
/// </summary>
public class MonitoringBackgroundService : BackgroundService
{
    /// <summary>The configuration key of the period, in whole seconds.</summary>
    public const string IntervalKey = "Monitoring:PollIntervalSeconds";

    /// <summary>The shortest period: a shorter configured value is raised to it.</summary>
    public static readonly TimeSpan IntervalFloor = TimeSpan.FromSeconds(30);

    /// <summary>The longest period: a longer configured value is lowered to it.</summary>
    public static readonly TimeSpan IntervalCeiling = TimeSpan.FromHours(1);

    /// <summary>
    /// How many topics have their subscriptions listed at once. Each is one management request to the namespace;
    /// four keeps a poll of a namespace with many topics from running one round trip after another while never
    /// holding more than four management requests open against a production namespace.
    /// </summary>
    public const int MaxConcurrentSubscriptionReads = 4;

    private readonly MonitoringStore _store;
    private readonly ILogger _logger;
    private readonly Func<IReadOnlyList<(string? ConnectionId, IMessagingProvider Provider)>> _open;
    private readonly TimeProvider _timeProvider;
    private readonly HistoryService? _history;
    private readonly Dictionary<IMessagingProvider, Poll> _polls = new(ReferenceEqualityComparer.Instance);
    private Task _startedLast = Task.CompletedTask;

    public MonitoringBackgroundService(MonitoringStore store, ILogger<MonitoringBackgroundService> logger, IConfiguration configuration, HistoryService? history = null)
        : this(store, logger, configuration, () => ConnectionsController.Registry.Open, TimeProvider.System, history)
    {
    }

    internal MonitoringBackgroundService(MonitoringStore store, ILogger logger, IConfiguration configuration, Func<IMessagingProvider?> currentProvider, TimeProvider? timeProvider = null, HistoryService? history = null)
        : this(store, logger, configuration, () => currentProvider() is { } provider ? [(ConnectionsController.GetCurrent().ConnectionId, provider)] : [], timeProvider, history)
    {
    }

    internal MonitoringBackgroundService(MonitoringStore store, ILogger logger, IConfiguration configuration, Func<IReadOnlyList<(string? ConnectionId, IMessagingProvider Provider)>> open, TimeProvider? timeProvider = null, HistoryService? history = null)
    {
        _history = history;
        _timeProvider = timeProvider ?? TimeProvider.System;
        _store = store;
        _logger = logger;
        _open = open;
        Interval = ReadInterval(configuration);
    }

    /// <summary>The poll of one open provider: the one running or run last, and what its queues had acknowledged then.</summary>
    private sealed class Poll
    {
        public Task Cycle { get; set; } = Task.CompletedTask;
        public CancellationTokenSource? Cancellation { get; set; }
        public Dictionary<string, long>? Acknowledged { get; set; }
        public string? ConnectionId { get; set; }
    }

    /// <summary>The period of the poll's timer.</summary>
    public TimeSpan Interval { get; }

    /// <summary>The polls the last tick started, one per open provider; completed when none of them is running.</summary>
    internal Task Cycle => _startedLast;

    /// <summary>
    /// The configured period in whole seconds, kept between <see cref="IntervalFloor"/> and
    /// <see cref="IntervalCeiling"/>; the floor when the value is absent or not a whole number.
    /// </summary>
    public static TimeSpan ReadInterval(IConfiguration configuration)
    {
        if (!int.TryParse(configuration[IntervalKey], out var seconds))
            return IntervalFloor;

        var configured = TimeSpan.FromSeconds(seconds);
        if (configured < IntervalFloor) return IntervalFloor;
        return configured > IntervalCeiling ? IntervalCeiling : configured;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        _logger.LogInformation("Monitoring polls every {Interval}", Interval);
        using var timer = new PeriodicTimer(Interval, _timeProvider);
        do
        {
            StartCycle(stoppingToken);
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }

    /// <summary>
    /// Starts a poll of every open provider, each on its own, so a slow broker never delays another. A provider whose
    /// previous poll has not finished is skipped this tick, and false is returned. A provider that is no longer open
    /// has its running poll cancelled and its snapshots forgotten.
    /// </summary>
    internal bool StartCycle(CancellationToken stoppingToken)
    {
        var open = _open();

        foreach (var gone in _polls.Keys.Where(provider => !open.Any(o => ReferenceEquals(o.Provider, provider))).ToList())
        {
            var poll = _polls[gone];
            if (!poll.Cycle.IsCompleted)
            {
                _logger.LogInformation("Connection changed during a monitoring poll; cancelling it");
                var cancelled = poll.Cancellation!;
                cancelled.Cancel();
                _ = poll.Cycle.ContinueWith(_ => cancelled.Dispose(), TaskScheduler.Default);
            }
            else
            {
                poll.Cancellation?.Dispose();
            }

            _logger.LogInformation("Provider changed, clearing monitoring store");
            _polls.Remove(gone);
            _store.Forget(gone);
        }

        var skipped = false;
        var started = new List<Task>();
        foreach (var (connectionId, provider) in open)
        {
            if (!_polls.TryGetValue(provider, out var poll)) _polls[provider] = poll = new Poll();
            poll.ConnectionId = connectionId;
            if (!poll.Cycle.IsCompleted)
            {
                _logger.LogWarning("Monitoring poll skipped: the previous poll is still running after {Interval}", Interval);
                skipped = true;
                continue;
            }

            poll.Cancellation?.Dispose();
            poll.Cancellation = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
            poll.Cycle = RunCycleAsync(provider, poll, poll.Cancellation.Token);
            started.Add(poll.Cycle);
        }

        if (!skipped || started.Count > 0) _startedLast = Task.WhenAll(started);
        return !skipped;
    }

    private bool StillOpen(IMessagingProvider provider) => _open().Any(open => ReferenceEquals(open.Provider, provider));

    private async Task RunCycleAsync(IMessagingProvider provider, Poll poll, CancellationToken cancellationToken)
    {
        if (!provider.IsConnected)
            return;

        try
        {
            var (snapshot, acknowledged) = await CollectAsync(provider, cancellationToken);
            if (!StillOpen(provider))
                return;

            _store.Add(snapshot);
            _history?.Record(new HistoryCountReading(
                snapshot.Timestamp,
                poll.ConnectionId ?? string.Empty,
                snapshot.Queues.Sum(q => q.ActiveMessageCount) + snapshot.Subscriptions.Sum(s => s.ActiveMessageCount),
                snapshot.Queues.Sum(q => q.DeadLetterMessageCount) + snapshot.Subscriptions.Sum(s => s.DeadLetterMessageCount),
                Since(poll.Acknowledged, acknowledged)));
            poll.Acknowledged = acknowledged;
            _logger.LogDebug("Monitoring snapshot collected: {QueueCount} queues, {SubCount} subscriptions",
                snapshot.Queues.Count, snapshot.Subscriptions.Count);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            _logger.LogError(ex, "Error collecting monitoring snapshot");
            if (StillOpen(provider))
                _store.RecordFailure(provider, DateTimeOffset.UtcNow);
        }
    }

    /// <summary>
    /// What the queues acknowledged between two polls, queue by queue: the difference of a queue that both polls
    /// listed, or all it shows when its count fell, since it began counting again. A queue only one poll listed adds
    /// nothing. Null when the broker does not count it or no poll came before.
    /// </summary>
    internal static long? Since(IReadOnlyDictionary<string, long>? before, IReadOnlyDictionary<string, long>? now)
    {
        if (before is null || now is null) return null;
        return now.Sum(queue => before.TryGetValue(queue.Key, out var counted) ? (queue.Value >= counted ? queue.Value - counted : queue.Value) : 0);
    }

    private static async Task<(MonitoringSnapshot Snapshot, Dictionary<string, long>? Acknowledged)> CollectAsync(IMessagingProvider provider, CancellationToken cancellationToken)
    {
        var capabilities = provider.Capabilities;
        var queues = (await provider.GetQueuesAsync()).ToList();
        var topics = (await provider.GetTopicsAsync()).Select(t => t.Name).ToList();

        var perTopic = new List<MonitoringSubscriptionDto>[topics.Count];
        var options = new ParallelOptions { MaxDegreeOfParallelism = MaxConcurrentSubscriptionReads, CancellationToken = cancellationToken };
        await Parallel.ForEachAsync(Enumerable.Range(0, topics.Count), options, async (i, _) =>
        {
            var subscriptions = await provider.GetSubscriptionsAsync(topics[i]);
            perTopic[i] = subscriptions.Select(s => MonitoringSubscriptionDto.FromSubscription(topics[i], s, capabilities)).ToList();
        });

        var snapshot = new MonitoringSnapshot
        {
            Source = provider,
            Timestamp = DateTimeOffset.UtcNow,
            Queues = queues.Select(q => MonitoringEntityDto.FromQueue(q, capabilities)).ToList(),
            Subscriptions = perTopic.SelectMany(s => s).ToList(),
            Processed = capabilities.SupportsProcessedCounts
                ? new MonitoringProcessed(queues.Sum(q => q.AcknowledgedMessageCount ?? 0), queues.Sum(q => q.AcknowledgedPerSecond ?? 0) * 60)
                : null
        };
        var acknowledged = capabilities.SupportsProcessedCounts
            ? queues.GroupBy(q => q.Name).ToDictionary(q => q.Key, q => q.Sum(queue => queue.AcknowledgedMessageCount ?? 0))
            : null;
        return (snapshot, acknowledged);
    }
}
