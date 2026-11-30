using System.Reflection;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.Monitoring;
using ServiceBusExplorer.Core.Abstractions;
using ServiceBusExplorer.Core.Models;
using ServiceBusExplorer.Core.Providers.Azure;
using ServiceBusExplorer.Core.Providers.RabbitMQ;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>
/// The poll behind the monitoring screen: its period and the floor under it, a tick skipped while the previous poll
/// runs, the bound on subscription reads running at once, the counts each snapshot carries, and what a failing
/// broker call leaves in the store.
/// </summary>
public class MonitoringBackgroundServiceTests
{
    /// <summary>
    /// A connected provider whose list calls are answered by the test, with the topic name of each subscriptions call.
    /// </summary>
    public class FakeBroker : DispatchProxy
    {
        public Func<string, object?[], object?> Answer { get; set; } = (_, _) => null;
        public IProviderCapabilities Capabilities { get; set; } = AzureProviderCapabilities.Instance;

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) => targetMethod!.Name switch
        {
            "get_IsConnected" => true,
            "get_Capabilities" => Capabilities,
            var name => Answer(name, args ?? [])
        };

        public static (IMessagingProvider Provider, FakeBroker Fake) Create(Func<string, object?[], object?> answer)
        {
            var provider = Create<IMessagingProvider, FakeBroker>();
            var fake = (FakeBroker)(object)provider;
            fake.Answer = answer;
            return (provider, fake);
        }
    }

    private static IConfiguration Config(string? seconds) =>
        new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { [MonitoringBackgroundService.IntervalKey] = seconds }).Build();

    private static MonitoringBackgroundService Service(MonitoringStore store, Func<IMessagingProvider?> current, string? seconds = null) =>
        new(store, NullLogger.Instance, Config(seconds), current);

    private static Task<IEnumerable<IQueueEntity>> Queues(params QueueInfo[] queues) => Task.FromResult<IEnumerable<IQueueEntity>>(queues);

    private static Task<IEnumerable<ITopicEntity>> Topics(params string[] names) =>
        Task.FromResult<IEnumerable<ITopicEntity>>(names.Select(n => new TopicInfo { Name = n }).ToList());

    private static Task<IEnumerable<SubscriptionInfo>> Subscriptions(params SubscriptionInfo[] subscriptions) =>
        Task.FromResult<IEnumerable<SubscriptionInfo>>(subscriptions);

    [Theory]
    [InlineData("5")]
    [InlineData("29")]
    [InlineData("0")]
    [InlineData("-60")]
    [InlineData("every minute")]
    [InlineData(null)]
    public void The_interval_floor_prevents_hammering_a_production_namespace_a_configured_period_below_30_seconds_polls_every_30(string? configured)
    {
        var service = Service(new MonitoringStore(), () => null, configured);

        Assert.Equal(TimeSpan.FromSeconds(30), service.Interval);
    }

    [Theory]
    [InlineData("30", 30)]
    [InlineData("300", 300)]
    [InlineData("7200", 3600)]
    public void A_configured_period_at_or_above_the_floor_is_the_period_up_to_one_hour(string configured, int expectedSeconds)
    {
        var service = Service(new MonitoringStore(), () => null, configured);

        Assert.Equal(TimeSpan.FromSeconds(expectedSeconds), service.Interval);
    }

    [Fact]
    public async Task A_tick_while_the_previous_poll_has_not_finished_is_skipped_and_the_next_tick_after_it_finished_polls()
    {
        var gate = new TaskCompletionSource();
        var queueReads = 0;
        var (provider, _) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Interlocked.Increment(ref queueReads) == 1
                ? gate.Task.ContinueWith(_ => (IEnumerable<IQueueEntity>)new List<IQueueEntity> { new QueueInfo { Name = "orders" } })
                : Queues(new QueueInfo { Name = "orders" }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        });
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        var first = service.StartCycle(CancellationToken.None);
        var second = service.StartCycle(CancellationToken.None);
        var readsWhileRunning = queueReads;
        gate.SetResult();
        await service.Cycle;
        var third = service.StartCycle(CancellationToken.None);
        await service.Cycle;

        Assert.Equal((true, false, true), (first, second, third));
        Assert.Equal(1, readsWhileRunning);
        Assert.Equal(2, queueReads);
        Assert.Equal(2, store.GetHistory(120).Length);
    }

    [Fact]
    public async Task Bounded_parallelism_no_more_than_four_topics_have_their_subscriptions_read_at_once_and_every_topic_is_read()
    {
        var topics = Enumerable.Range(1, 10).Select(i => $"topic-{i:00}").ToArray();
        var gate = new TaskCompletionSource();
        using var entered = new SemaphoreSlim(0);
        var maxLock = new object();
        var inFlight = 0;
        var maxInFlight = 0;

        async Task<IEnumerable<SubscriptionInfo>> ReadSubscriptions(string topic)
        {
            var now = Interlocked.Increment(ref inFlight);
            lock (maxLock) maxInFlight = Math.Max(maxInFlight, now);
            entered.Release();
            try
            {
                await gate.Task;
                return new List<SubscriptionInfo> { new() { Name = $"{topic}-sub" } };
            }
            finally
            {
                Interlocked.Decrement(ref inFlight);
            }
        }

        var (provider, _) = FakeBroker.Create((name, args) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Queues(),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(topics),
            nameof(IMessagingProvider.GetSubscriptionsAsync) => ReadSubscriptions((string)args[0]!),
            _ => null
        });
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        service.StartCycle(CancellationToken.None);
        for (var i = 0; i < MonitoringBackgroundService.MaxConcurrentSubscriptionReads; i++)
            Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(5)), $"only {i} subscription reads started");
        gate.SetResult();
        await service.Cycle;

        Assert.Equal(4, maxInFlight);
        var snapshot = store.GetLatest();
        Assert.NotNull(snapshot);
        Assert.Equal(topics, snapshot.Subscriptions.Select(s => s.TopicName));
        Assert.Equal(topics.Select(t => $"{t}-sub"), snapshot.Subscriptions.Select(s => s.Name));
    }

    [Fact]
    public async Task The_snapshot_carries_the_missing_counts_transfer_dead_letter_for_queues_and_subscriptions_and_no_scheduled_count_for_a_subscription()
    {
        var (provider, _) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Queues(new QueueInfo
            {
                Name = "orders", ActiveMessageCount = 11, DeadLetterMessageCount = 13, TransferMessageCount = 15,
                ScheduledMessageCount = 12, TransferDeadLetterMessageCount = 14
            }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics("events"),
            nameof(IMessagingProvider.GetSubscriptionsAsync) => Subscriptions(new SubscriptionInfo
            {
                Name = "audit", ActiveMessageCount = 1, DeadLetterMessageCount = 2, TransferMessageCount = 3,
                ScheduledMessageCount = 99, TransferDeadLetterMessageCount = 4
            }),
            _ => null
        });
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        var snapshot = store.GetLatest();
        Assert.NotNull(snapshot);
        var queue = Assert.Single(snapshot.Queues);
        Assert.Equal(("orders", 11L, 13L, 15L, (long?)12, (long?)14),
            (queue.Name, queue.ActiveMessageCount, queue.DeadLetterMessageCount, queue.TransferMessageCount, queue.ScheduledMessageCount, queue.TransferDeadLetterMessageCount));
        var subscription = Assert.Single(snapshot.Subscriptions);
        Assert.Equal(("events", "audit", 1L, 2L, 3L, (long?)null, (long?)4),
            (subscription.TopicName, subscription.Name, subscription.ActiveMessageCount, subscription.DeadLetterMessageCount, subscription.TransferMessageCount, subscription.ScheduledMessageCount, subscription.TransferDeadLetterMessageCount));
    }

    [Fact]
    public async Task The_snapshot_of_a_broker_that_counts_what_was_processed_carries_the_acknowledged_deliveries_of_every_queue_and_their_rate_per_minute()
    {
        var (provider, fake) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Task.FromResult<IEnumerable<IQueueEntity>>(
            [
                new ServiceBusExplorer.Core.Providers.RabbitMQ.Models.RabbitMQQueueInfo { Name = "orders", AcknowledgedMessageCount = 48_000, AcknowledgedPerSecond = 0.5 },
                new ServiceBusExplorer.Core.Providers.RabbitMQ.Models.RabbitMQQueueInfo { Name = "billing", AcknowledgedMessageCount = 310, AcknowledgedPerSecond = 0.25 },
                new ServiceBusExplorer.Core.Providers.RabbitMQ.Models.RabbitMQQueueInfo { Name = "idle" },
            ]),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        });
        fake.Capabilities = RabbitMQProviderCapabilities.Instance;
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        var processed = store.GetLatest()!.Processed;
        Assert.NotNull(processed);
        Assert.Equal((48_310L, 45.0), (processed.Acknowledged, processed.PerMinute));
    }

    [Theory]
    [InlineData(true, 48_310L)]
    [InlineData(false, null)]
    public async Task Each_poll_that_stored_a_snapshot_records_one_reading_of_the_totals_and_a_poll_that_failed_records_none(bool countsProcessed, long? acknowledged)
    {
        var fail = false;
        var (provider, fake) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) when fail => throw new InvalidOperationException("broker down"),
            nameof(IMessagingProvider.GetQueuesAsync) => Task.FromResult<IEnumerable<IQueueEntity>>(
            [
                new ServiceBusExplorer.Core.Providers.RabbitMQ.Models.RabbitMQQueueInfo { Name = "orders", ActiveMessageCount = 7, DeadLetterMessageCount = 2, AcknowledgedMessageCount = 48_000 },
                new ServiceBusExplorer.Core.Providers.RabbitMQ.Models.RabbitMQQueueInfo { Name = "billing", ActiveMessageCount = 1, AcknowledgedMessageCount = 310 },
            ]),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics("events"),
            nameof(IMessagingProvider.GetSubscriptionsAsync) => Subscriptions(new SubscriptionInfo { Name = "audit", ActiveMessageCount = 4, DeadLetterMessageCount = 5 }),
            _ => null
        });
        if (countsProcessed) fake.Capabilities = RabbitMQProviderCapabilities.Instance;
        var history = new FakeHistoryStore();
        var recorder = new ServiceBusExplorer.Api.History.HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, history, NullLogger<ServiceBusExplorer.Api.History.HistoryService>.Instance);
        recorder.Change(true, 7);
        var store = new MonitoringStore();
        var service = new MonitoringBackgroundService(store, NullLogger.Instance, Config(null), () => provider, history: recorder);

        service.StartCycle(CancellationToken.None);
        await service.Cycle;
        fail = true;
        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        var reading = Assert.Single(history.Readings);
        Assert.Equal((12L, 7L, (long?)null), (reading.Active, reading.DeadLetter, reading.Acknowledged));
        Assert.Equal(acknowledged, store.GetLatest()!.Processed?.Acknowledged);
        Assert.Equal(store.GetLatest()!.Timestamp, reading.At);
    }

    [Fact]
    public async Task The_second_poll_records_what_each_queue_acknowledged_since_the_first_and_a_new_connection_starts_again_with_no_number()
    {
        var counts = new Dictionary<string, long> { ["orders"] = 48_000, ["billing"] = 310 };
        Func<string, object?[], object?> answer = (name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Task.FromResult<IEnumerable<IQueueEntity>>(
                [.. counts.Select(c => new ServiceBusExplorer.Core.Providers.RabbitMQ.Models.RabbitMQQueueInfo { Name = c.Key, AcknowledgedMessageCount = c.Value })]),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        };
        var (first, firstFake) = FakeBroker.Create(answer);
        var (second, secondFake) = FakeBroker.Create(answer);
        firstFake.Capabilities = secondFake.Capabilities = RabbitMQProviderCapabilities.Instance;
        var current = first;
        var history = new FakeHistoryStore();
        var recorder = new ServiceBusExplorer.Api.History.HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, history, NullLogger<ServiceBusExplorer.Api.History.HistoryService>.Instance);
        recorder.Change(true, 7);
        var service = new MonitoringBackgroundService(new MonitoringStore(), NullLogger.Instance, Config(null), () => current, history: recorder);

        async Task PollAsync()
        {
            service.StartCycle(CancellationToken.None);
            await service.Cycle;
        }

        await PollAsync();
        counts["orders"] = 48_025;
        counts["billing"] = 4;
        counts["new"] = 900;
        await PollAsync();
        current = second;
        await PollAsync();

        Assert.Equal([null, 29L, null], history.Readings.Select(r => r.Acknowledged));
    }

    private static IMessagingProvider Broker(string queue, long active, Func<bool>? fail = null, Func<Task>? hold = null) =>
        FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) when fail?.Invoke() == true => throw new InvalidOperationException("broker down"),
            nameof(IMessagingProvider.GetQueuesAsync) => hold is null ? Queues(new QueueInfo { Name = queue, ActiveMessageCount = active }) : Held(hold, queue, active),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        }).Item1;

    private static async Task<IEnumerable<IQueueEntity>> Held(Func<Task> hold, string queue, long active)
    {
        await hold();
        return [new QueueInfo { Name = queue, ActiveMessageCount = active }];
    }

    private static (MonitoringBackgroundService Service, MonitoringStore Store, FakeHistoryStore History, List<(string? ConnectionId, IMessagingProvider Provider)> Open) Polls(params (string Id, IMessagingProvider Provider)[] open)
    {
        var history = new FakeHistoryStore();
        var recorder = new ServiceBusExplorer.Api.History.HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, history, NullLogger<ServiceBusExplorer.Api.History.HistoryService>.Instance);
        recorder.Change(true, 7);
        var store = new MonitoringStore();
        var list = open.Select(o => ((string?)o.Id, o.Provider)).ToList();
        return (new MonitoringBackgroundService(store, NullLogger.Instance, Config(null), () => [.. list], history: recorder), store, history, list);
    }

    [Fact]
    public async Task Every_open_broker_is_polled_into_its_own_snapshots_and_its_own_readings()
    {
        var (a, b) = (Broker("orders-a", 3), Broker("orders-b", 5));
        var (service, store, history, _) = Polls(("a", a), ("b", b));

        Assert.True(service.StartCycle(CancellationToken.None));
        await service.Cycle;

        Assert.Equal(["orders-a"], store.GetLatest(a)!.Queues.Select(q => q.Name));
        Assert.Equal(["orders-b"], store.GetLatest(b)!.Queues.Select(q => q.Name));
        Assert.Equal([("a", 3L), ("b", 5L)], history.Readings.Select(r => (r.Connection, r.Active)).OrderBy(r => r.Connection));
        Assert.Null(store.GetLatest(Broker("other", 1)));
    }

    [Fact]
    public async Task A_broker_whose_poll_fails_records_its_own_failure_and_the_other_has_a_fresh_snapshot_and_none()
    {
        var (a, b) = (Broker("orders-a", 3, fail: () => true), Broker("orders-b", 5));
        var (service, store, _, _) = Polls(("a", a), ("b", b));

        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        Assert.Null(store.GetLatest(a));
        Assert.NotNull(store.LastFailureAtOf(a));
        Assert.NotNull(store.GetLatest(b));
        Assert.Null(store.LastFailureAtOf(b));
    }

    [Fact]
    public async Task A_broker_that_is_slow_to_answer_does_not_delay_the_poll_of_another_and_only_its_own_tick_is_skipped()
    {
        var gate = new TaskCompletionSource();
        var (slow, quick) = (Broker("orders-slow", 3, hold: () => gate.Task), Broker("orders-quick", 5));
        var (service, store, _, _) = Polls(("slow", slow), ("quick", quick));

        service.StartCycle(CancellationToken.None);
        for (var i = 0; i < 250 && store.GetLatest(quick) is null; i++) await Task.Delay(20);
        var quickPolledWhileSlowRuns = store.GetLatest(quick) is not null && store.GetLatest(slow) is null;
        var secondTick = service.StartCycle(CancellationToken.None);
        for (var i = 0; i < 250 && store.GetHistory(quick, 10).Length < 2; i++) await Task.Delay(20);
        var quickPolls = store.GetHistory(quick, 10).Length;
        gate.SetResult();
        for (var i = 0; i < 250 && store.GetLatest(slow) is null; i++) await Task.Delay(20);

        Assert.True(quickPolledWhileSlowRuns);
        Assert.False(secondTick, "the tick skipped the broker still being read");
        Assert.Equal(2, quickPolls);
        Assert.Single(store.GetHistory(slow, 10));
    }

    [Fact]
    public async Task A_broker_that_was_closed_has_its_snapshots_forgotten_and_is_polled_no_more_and_the_other_goes_on()
    {
        var (a, b) = (Broker("orders-a", 3), Broker("orders-b", 5));
        var (service, store, history, open) = Polls(("a", a), ("b", b));
        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        open.RemoveAll(o => ReferenceEquals(o.Provider, a));
        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        Assert.Null(store.GetLatest(a));
        Assert.Empty(store.GetHistory(a, 10));
        Assert.Equal(2, store.GetHistory(b, 10).Length);
        Assert.Equal(["a", "b", "b"], history.Readings.Select(r => r.Connection).Order());
    }

    [Fact]
    public void The_store_keeps_at_most_120_snapshots_of_each_broker_the_newest()
    {
        var store = new MonitoringStore();
        var (a, b) = (new object(), new object());
        for (var i = 0; i < 130; i++) store.Add(new MonitoringSnapshot { Source = a, Timestamp = DateTimeOffset.UnixEpoch.AddSeconds(i) });
        store.Add(new MonitoringSnapshot { Source = b, Timestamp = DateTimeOffset.UnixEpoch });

        Assert.Equal(120, store.GetHistory(a, 500).Length);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(10), store.GetHistory(a, 500)[0].Timestamp);
        Assert.Equal(DateTimeOffset.UnixEpoch.AddSeconds(129), store.GetLatest(a)!.Timestamp);
        Assert.Single(store.GetHistory(b, 500));
    }

    [Fact]
    public void What_was_acknowledged_between_two_polls_is_counted_queue_by_queue()
    {
        static Dictionary<string, long> Of(params (string, long)[] queues) => queues.ToDictionary(q => q.Item1, q => q.Item2);

        Assert.Equal(125, MonitoringBackgroundService.Since(Of(("a", 100), ("b", 50)), Of(("a", 200), ("b", 75))));
        Assert.Equal(30 + 500, MonitoringBackgroundService.Since(Of(("a", 1_000), ("b", 0)), Of(("a", 30), ("b", 500))));
        Assert.Equal(0, MonitoringBackgroundService.Since(Of(("a", 100)), Of(("b", 500))));
        Assert.Equal(7, MonitoringBackgroundService.Since(Of(("a", 100), ("gone", 48_000)), Of(("a", 107), ("came", 31_000))));
        Assert.Null(MonitoringBackgroundService.Since(null, Of(("a", 1))));
        Assert.Null(MonitoringBackgroundService.Since(Of(("a", 1)), null));
    }

    [Fact]
    public async Task The_snapshot_of_a_broker_that_does_not_count_what_was_processed_says_so_with_null_never_a_zero()
    {
        var (provider, _) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Queues(new QueueInfo { Name = "orders", ActiveMessageCount = 3 }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        });
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        var snapshot = store.GetLatest();
        Assert.NotNull(snapshot);
        Assert.Null(snapshot.Processed);
    }

    [Fact]
    public async Task A_count_the_provider_declares_it_does_not_have_is_null_in_the_snapshot_never_a_zero()
    {
        var (provider, fake) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Queues(new QueueInfo { Name = "orders", ActiveMessageCount = 3 }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics("events"),
            nameof(IMessagingProvider.GetSubscriptionsAsync) => Subscriptions(new SubscriptionInfo { Name = "audit", ActiveMessageCount = 1 }),
            _ => null
        });
        fake.Capabilities = RabbitMQProviderCapabilities.Instance;
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        service.StartCycle(CancellationToken.None);
        await service.Cycle;

        var snapshot = store.GetLatest();
        Assert.NotNull(snapshot);
        var queue = Assert.Single(snapshot.Queues);
        Assert.Equal((3L, (long?)null, (long?)null), (queue.ActiveMessageCount, queue.ScheduledMessageCount, queue.TransferDeadLetterMessageCount));
        var subscription = Assert.Single(snapshot.Subscriptions);
        Assert.Equal((1L, (long?)null, (long?)null), (subscription.ActiveMessageCount, subscription.ScheduledMessageCount, subscription.TransferDeadLetterMessageCount));
    }

    public static TheoryData<string, Exception> FailingCalls => new()
    {
        { nameof(IMessagingProvider.GetQueuesAsync), new InvalidOperationException("broker said no") },
        { nameof(IMessagingProvider.GetTopicsAsync), new TimeoutException("the broker did not answer") },
        { nameof(IMessagingProvider.GetSubscriptionsAsync), new TaskCanceledException("the request timed out") }
    };

    [Theory]
    [MemberData(nameof(FailingCalls))]
    public async Task A_poll_whose_enumeration_throws_or_times_out_adds_no_snapshot_records_the_failure_and_the_next_poll_still_runs(string failingCall, Exception failure)
    {
        var failNow = true;
        var (provider, _) = FakeBroker.Create((name, args) =>
        {
            if (failNow && name == failingCall)
                return name switch
                {
                    nameof(IMessagingProvider.GetQueuesAsync) => Task.FromException<IEnumerable<IQueueEntity>>(failure),
                    nameof(IMessagingProvider.GetTopicsAsync) => Task.FromException<IEnumerable<ITopicEntity>>(failure),
                    _ => (string)args[0]! == "events-3"
                        ? Task.FromException<IEnumerable<SubscriptionInfo>>(failure)
                        : Subscriptions(new SubscriptionInfo { Name = "audit" })
                };
            return name switch
            {
                nameof(IMessagingProvider.GetQueuesAsync) => Queues(new QueueInfo { Name = "orders" }),
                nameof(IMessagingProvider.GetTopicsAsync) => Topics("events-1", "events-2", "events-3"),
                nameof(IMessagingProvider.GetSubscriptionsAsync) => Subscriptions(new SubscriptionInfo { Name = "audit" }),
                _ => null
            };
        });
        var store = new MonitoringStore();
        var service = Service(store, () => provider);

        service.StartCycle(CancellationToken.None);
        await service.Cycle;
        var afterFailure = (store.GetLatest(), store.LastFailureAt.HasValue);

        failNow = false;
        Assert.True(service.StartCycle(CancellationToken.None));
        await service.Cycle;

        Assert.Equal(((MonitoringSnapshot?)null, true), afterFailure);
        var snapshot = store.GetLatest();
        Assert.NotNull(snapshot);
        Assert.Equal(3, snapshot.Subscriptions.Count);
        Assert.Null(store.LastFailureAt);
    }

    [Fact]
    public async Task A_poll_that_finishes_after_the_connection_changed_adds_nothing_of_the_previous_broker()
    {
        var gate = new TaskCompletionSource();
        var (previous, _) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => gate.Task.ContinueWith(_ => (IEnumerable<IQueueEntity>)new List<IQueueEntity> { new QueueInfo { Name = "old-orders" } }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        });
        IMessagingProvider? current = previous;
        var store = new MonitoringStore();
        var service = Service(store, () => current);

        service.StartCycle(CancellationToken.None);
        current = null;
        gate.SetResult();
        await service.Cycle;

        Assert.Null(store.GetLatest());
        Assert.Null(store.LastFailureAt);
    }

    [Fact]
    public async Task A_connection_change_during_a_poll_cancels_the_reads_of_the_previous_broker_and_polls_the_new_one_at_once()
    {
        var gate = new TaskCompletionSource();
        using var entered = new SemaphoreSlim(0);
        var previousReads = 0;
        async Task<IEnumerable<SubscriptionInfo>> HeldRead()
        {
            Interlocked.Increment(ref previousReads);
            entered.Release();
            await gate.Task;
            return new List<SubscriptionInfo>();
        }

        var previousTopics = Enumerable.Range(1, 10).Select(i => $"old-{i:00}").ToArray();
        var (previous, _) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Queues(new QueueInfo { Name = "old-orders" }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(previousTopics),
            nameof(IMessagingProvider.GetSubscriptionsAsync) => HeldRead(),
            _ => null
        });
        var (next, _) = FakeBroker.Create((name, _) => name switch
        {
            nameof(IMessagingProvider.GetQueuesAsync) => Queues(new QueueInfo { Name = "new-orders" }),
            nameof(IMessagingProvider.GetTopicsAsync) => Topics(),
            _ => null
        });
        IMessagingProvider? current = previous;
        var store = new MonitoringStore();
        var service = Service(store, () => current);

        service.StartCycle(CancellationToken.None);
        var previousCycle = service.Cycle;
        for (var i = 0; i < MonitoringBackgroundService.MaxConcurrentSubscriptionReads; i++)
            Assert.True(await entered.WaitAsync(TimeSpan.FromSeconds(5)), $"only {i} subscription reads started");
        current = next;
        Assert.True(service.StartCycle(CancellationToken.None), "the tick after the connection changed was skipped");
        await service.Cycle.WaitAsync(TimeSpan.FromSeconds(5));
        var newQueues = store.GetLatest()?.Queues.Select(q => q.Name).ToList();
        gate.SetResult();
        await previousCycle;

        Assert.Equal(["new-orders"], newQueues);
        Assert.Equal(4, previousReads);
        Assert.Equal(["new-orders"], store.GetLatest()!.Queues.Select(q => q.Name));
        Assert.Null(store.LastFailureAt);
    }

    /// <summary>
    /// A clock the test moves by hand. It keeps the one timer the poll creates, with the due time and period it was
    /// given, and fires its callback once per period that <see cref="Advance"/> passes.
    /// </summary>
    internal sealed class ManualTimeProvider : TimeProvider
    {
        private readonly object _gate = new();
        private DateTimeOffset _now = new(2026, 11, 13, 9, 0, 0, TimeSpan.Zero);
        private ManualTimer? _timer;

        public (TimeSpan DueTime, TimeSpan Period)? Created { get; private set; }

        public override DateTimeOffset GetUtcNow() { lock (_gate) return _now; }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            lock (_gate)
            {
                Created = (dueTime, period);
                return _timer = new ManualTimer(this, callback, state, dueTime, period);
            }
        }

        public void Advance(TimeSpan by)
        {
            ManualTimer? timer;
            var fires = 0;
            lock (_gate)
            {
                _now += by;
                timer = _timer;
                if (timer is null) return;
                while (timer.Next is { } next && next <= _now)
                {
                    fires++;
                    timer.Next = timer.Period > TimeSpan.Zero && timer.Period != Timeout.InfiniteTimeSpan ? next + timer.Period : null;
                }
            }
            for (var i = 0; i < fires; i++) timer.Fire();
        }

        private sealed class ManualTimer(ManualTimeProvider clock, TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period) : ITimer
        {
            public DateTimeOffset? Next = dueTime == Timeout.InfiniteTimeSpan ? null : clock.GetUtcNow() + dueTime;
            public TimeSpan Period = period;

            public void Fire() => callback(state);

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock._gate)
                {
                    clock.Created = (dueTime, period);
                    Next = dueTime == Timeout.InfiniteTimeSpan ? null : clock._now + dueTime;
                    Period = period;
                }
                return true;
            }

            public void Dispose() => Next = null;
            public ValueTask DisposeAsync() { Dispose(); return ValueTask.CompletedTask; }
        }
    }

    [Fact]
    public async Task The_interval_floor_prevents_hammering_a_production_namespace_ninety_seconds_of_a_running_service_poll_once_at_start_and_once_per_30_seconds_never_more()
    {
        var topics = Enumerable.Range(1, 1000).Select(i => $"topic-{i:0000}").ToArray();
        var subscriptions = Enumerable.Range(1, 10).Select(i => new SubscriptionInfo { Name = $"sub-{i:00}" }).ToList();
        int queueReads = 0, topicReads = 0, subscriptionReads = 0;
        var (provider, _) = FakeBroker.Create((name, _) =>
        {
            switch (name)
            {
                case nameof(IMessagingProvider.GetQueuesAsync): Interlocked.Increment(ref queueReads); return Queues(new QueueInfo { Name = "orders" });
                case nameof(IMessagingProvider.GetTopicsAsync): Interlocked.Increment(ref topicReads); return Topics(topics);
                case nameof(IMessagingProvider.GetSubscriptionsAsync): Interlocked.Increment(ref subscriptionReads); return Task.FromResult<IEnumerable<SubscriptionInfo>>(subscriptions);
                default: return null;
            }
        });
        var clock = new ManualTimeProvider();
        var store = new MonitoringStore();
        var service = new MonitoringBackgroundService(store, NullLogger.Instance, Config("5"), () => provider, clock);

        async Task PolledAsync(int cycles)
        {
            var deadline = DateTime.UtcNow.AddSeconds(10);
            while (store.GetHistory(120).Length < cycles || !service.Cycle.IsCompleted)
            {
                Assert.True(DateTime.UtcNow < deadline, $"poll {cycles} did not finish");
                await Task.Yield();
            }
        }

        await service.StartAsync(CancellationToken.None);
        try
        {
            await PolledAsync(1);
            for (var tick = 1; tick <= 3; tick++)
            {
                clock.Advance(TimeSpan.FromSeconds(30));
                await PolledAsync(1 + tick);
            }
        }
        finally
        {
            await service.StopAsync(CancellationToken.None);
        }

        Assert.Equal((TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30)), clock.Created);
        Assert.Equal((4, 4, 4000), (queueReads, topicReads, subscriptionReads));
        Assert.Equal(4, store.GetHistory(120).Length);
        Assert.Equal(10_000, store.GetLatest()!.Subscriptions.Count);
    }
}
