using System.Net.Http.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.Monitoring;
using ServiceBusExplorer.Core.Abstractions;
using ServiceBusExplorer.Core.Models;
using ServiceBusExplorer.Core.Providers.RabbitMQ;
using ServiceBusExplorer.Core.Providers.RabbitMQ.Models;

namespace ServiceBusExplorer.IntegrationTests;

/// <summary>
/// What the RabbitMQ provider does correctly today, against a real broker.
/// </summary>
[Collection(RabbitMqCollection.Name)]
public sealed class RabbitMQProviderTests(RabbitMqFixture fixture) : IAsyncLifetime
{
    private readonly List<string> _queues = [];
    private readonly List<string> _exchanges = [];
    private RabbitMQProvider _provider = null!;

    public async Task InitializeAsync() => _provider = await fixture.ConnectAsync();

    public async Task DisposeAsync()
    {
        foreach (var queue in _queues) await fixture.DeleteQueueAsync(queue);
        foreach (var exchange in _exchanges) await fixture.DeleteExchangeAsync(exchange);
        await _provider.DisposeAsync();
    }

    private string Queue(string tag)
    {
        var name = RabbitMqFixture.UniqueName(tag);
        _queues.Add(name);
        return name;
    }

    private string Exchange(string tag)
    {
        var name = RabbitMqFixture.UniqueName(tag);
        _exchanges.Add(name);
        return name;
    }

    [Fact]
    public async Task Connect_opens_the_connection_and_disconnect_closes_it()
    {
        var provider = new RabbitMQProvider();

        await provider.ConnectAsync(fixture.CreateConfig());
        var connectedTarget = provider.CurrentTarget;
        var connectedWhileOpen = provider.IsConnected;
        await provider.DisconnectAsync();

        Assert.True(connectedWhileOpen);
        Assert.Equal($"{fixture.Host}:{fixture.AmqpPort}/", connectedTarget);
        Assert.False(provider.IsConnected);
        Assert.Null(provider.CurrentTarget);
        await Assert.ThrowsAsync<InvalidOperationException>(() => provider.GetQueuesAsync());
    }

    [Fact]
    public async Task TestConnection_is_true_for_the_container_credentials()
    {
        Assert.True(await new RabbitMQProvider().TestConnectionAsync(fixture.CreateConfig()));
    }

    [Fact]
    public async Task TestConnection_is_false_for_a_wrong_password()
    {
        var config = fixture.CreateConfig();
        config.Password = "not-the-password";

        Assert.False(await new RabbitMQProvider().TestConnectionAsync(config));
    }

    [Fact]
    public async Task A_created_queue_is_listed_read_and_deleted()
    {
        var queue = Queue("crud");

        await _provider.CreateQueueAsync(queue);
        var listed = (await _provider.GetQueuesAsync()).Select(q => q.Name).ToList();
        var read = await _provider.GetQueueAsync(queue);
        await _provider.DeleteQueueAsync(queue);

        Assert.Contains(queue, listed);
        Assert.Equal(queue, read?.Name);
        Assert.Null(await _provider.GetQueueAsync(queue));
        Assert.False(await fixture.QueueExistsAsync(queue));
    }

    [Fact]
    public async Task A_created_exchange_is_listed_as_a_topic_and_amq_exchanges_are_not()
    {
        var exchange = Exchange("topic");

        await _provider.CreateTopicAsync(exchange, new TopicCreateOptions { ExchangeType = "direct" });
        var topics = (await _provider.GetTopicsAsync()).ToList();

        var topic = Assert.IsType<RabbitMQExchangeInfo>(Assert.Single(topics, t => t.Name == exchange));
        Assert.Equal("direct", topic.ExchangeType);
        Assert.DoesNotContain(topics, t => t.Name.StartsWith("amq."));
    }

    [Fact]
    public async Task A_binding_created_as_a_subscription_is_listed_with_its_routing_key()
    {
        var exchange = Exchange("sub-ex");
        var queue = Queue("sub-q");
        await _provider.CreateTopicAsync(exchange);

        await _provider.CreateSubscriptionAsync(exchange, queue, new SubscriptionCreateOptions { RoutingKey = "orders.*" });
        var subscription = Assert.Single(await _provider.GetSubscriptionsAsync(exchange));

        Assert.Equal(queue, subscription.Name);
        Assert.Equal(exchange, subscription.TopicName);
        var rule = Assert.Single(subscription.Rules);
        Assert.Equal((RuleFilterType.RoutingKey, "orders.*"), (rule.FilterType, rule.SqlExpression));
        Assert.True(await fixture.QueueExistsAsync(queue));
    }

    [Fact]
    public async Task Deleting_a_subscription_with_the_default_routing_key_removes_its_binding()
    {
        var exchange = Exchange("unsub-ex");
        var queue = Queue("unsub-q");
        await _provider.CreateTopicAsync(exchange);
        await _provider.CreateSubscriptionAsync(exchange, queue);
        Assert.Equal(queue, Assert.Single(await _provider.GetSubscriptionsAsync(exchange)).Name);

        await _provider.DeleteSubscriptionAsync(exchange, queue);

        Assert.Empty(await _provider.GetSubscriptionsAsync(exchange));
    }

    [Fact]
    public async Task Body_content_type_and_a_string_header_survive_send_then_peek()
    {
        var queue = Queue("send");
        await _provider.CreateQueueAsync(queue);

        await _provider.SendMessageAsync(queue, new SendMessageRequest
        {
            Body = "{\"order\":42}",
            ContentType = "application/json",
            MessageId = "message-1",
            ApplicationProperties = new Dictionary<string, object> { ["tenant"] = "contoso" }
        });
        var message = Assert.Single(await _provider.PeekMessagesAsync(queue, 1));

        Assert.Equal("{\"order\":42}", message.Body);
        Assert.Equal("application/json", message.ContentType);
        Assert.Equal("message-1", message.MessageId);
        Assert.Equal("contoso", message.ApplicationProperties["tenant"]);
        await fixture.WaitForMessageCountAsync(queue, 1);
    }

    [Fact]
    public async Task A_queue_deleted_behind_the_app_fails_its_own_peek_and_the_next_read_of_another_queue_still_works()
    {
        var gone = Queue("gone");
        var other = Queue("survivor");
        await _provider.CreateQueueAsync(other);
        await _provider.SendMessageAsync(other, new SendMessageRequest { Body = "survives" });

        await Assert.ThrowsAnyAsync<Exception>(() => _provider.PeekMessagesAsync(gone, 1));

        var after = Assert.Single(await _provider.PeekMessagesAsync(other, 1));
        Assert.Equal("survives", after.Body);
    }

    private async Task<(string Queue, string DeadLetter)> QueueWithDeadLettersAsync(string tag, params string[] bodies)
    {
        var queue = Queue(tag);
        var deadLetter = $"{queue}.dlq";
        _queues.Add(deadLetter);
        await _provider.CreateQueueAsync(queue);
        await _provider.CreateQueueAsync(deadLetter);
        foreach (var body in bodies) fixture.PublishToQueue(deadLetter, body);
        await fixture.WaitForMessageCountAsync(deadLetter, (uint)bodies.Length);
        return (queue, deadLetter);
    }

    [Fact]
    public async Task A_resubmit_of_dead_letter_position_2_sends_only_that_message_to_the_queue_and_keeps_the_others_in_their_order()
    {
        var (queue, deadLetter) = await QueueWithDeadLettersAsync("resubmit-one", "d1", "d2", "d3");

        var result = await _provider.ResubmitDeadLetterMessagesAsync(queue, [2]);

        Assert.Equal((1, 0), (result.SuccessCount, result.FailureCount));
        await fixture.WaitForMessageCountAsync(queue, 1);
        await fixture.WaitForMessageCountAsync(deadLetter, 2);
        Assert.Equal(["d2"], fixture.Drain(queue));
        Assert.Equal(["d1", "d3"], fixture.Drain(deadLetter));
    }

    [Fact]
    public async Task A_single_resubmit_of_position_3_sends_the_third_message_never_the_head()
    {
        var (queue, deadLetter) = await QueueWithDeadLettersAsync("resubmit-third", "d1", "d2", "d3");

        await _provider.ResubmitDeadLetterMessageAsync(queue, 3);

        await fixture.WaitForMessageCountAsync(queue, 1);
        Assert.Equal(["d3"], fixture.Drain(queue));
        Assert.Equal(["d1", "d2"], fixture.Drain(deadLetter));
    }

    [Fact]
    public async Task A_resubmit_to_a_queue_that_no_longer_exists_is_returned_by_the_broker_and_the_message_stays_in_the_dead_letter_queue()
    {
        var queue = Queue("resubmit-gone");
        var deadLetter = $"{queue}.dlq";
        _queues.Add(deadLetter);
        await _provider.CreateQueueAsync(deadLetter);
        fixture.PublishToQueue(deadLetter, "d1");
        await fixture.WaitForMessageCountAsync(deadLetter, 1);

        var result = await _provider.ResubmitDeadLetterMessagesAsync(queue, [1]);

        Assert.Equal((0, 1), (result.SuccessCount, result.FailureCount));
        Assert.Equal("Not resubmitted: the broker did not accept the message. It is still in the dead-letter queue.", Assert.Single(result.Failures).Error);
        await fixture.WaitForMessageCountAsync(deadLetter, 1);
        Assert.Equal(["d1"], fixture.Drain(deadLetter));
        Assert.Null(await _provider.GetQueueAsync(queue));
    }

    [Fact]
    public async Task A_resubmitted_message_keeps_its_body_its_message_id_its_content_type_and_its_headers()
    {
        var queue = Queue("resubmit-props");
        var deadLetter = $"{queue}.dlq";
        _queues.Add(deadLetter);
        await _provider.CreateQueueAsync(queue);
        await _provider.CreateQueueAsync(deadLetter);
        fixture.Publish("", deadLetter, "{\"café\":\"ação\"}", p =>
        {
            p.MessageId = "message-7";
            p.ContentType = "application/json";
            p.Headers = new Dictionary<string, object> { ["tenant"] = "contoso" };
        });
        await fixture.WaitForMessageCountAsync(deadLetter, 1);

        var result = await _provider.ResubmitDeadLetterMessagesAsync(queue, [1]);

        Assert.Equal(1, result.SuccessCount);
        await fixture.WaitForMessageCountAsync(queue, 1);
        var sent = Assert.Single(await _provider.PeekMessagesAsync(queue, 1));
        Assert.Equal("{\"café\":\"ação\"}", sent.Body);
        Assert.Equal("message-7", sent.MessageId);
        Assert.Equal("application/json", sent.ContentType);
        Assert.Equal("contoso", sent.ApplicationProperties["tenant"]);
    }

    [Fact]
    public async Task A_resubmit_while_a_consumer_holds_the_dead_letter_queue_is_refused_per_message_and_moves_nothing()
    {
        var (queue, deadLetter) = await QueueWithDeadLettersAsync("resubmit-consumer", "d1", "d2");
        using (var connection = new RabbitMQ.Client.ConnectionFactory
        {
            HostName = fixture.Host, Port = fixture.AmqpPort, UserName = fixture.Username, Password = fixture.Password
        }.CreateConnection())
        using (var channel = connection.CreateModel())
        {
            RabbitMQ.Client.IModelExensions.BasicConsume(channel, deadLetter, false, new RabbitMQ.Client.Events.EventingBasicConsumer(channel));

            var result = await _provider.ResubmitDeadLetterMessagesAsync(queue, [1]);

            Assert.Equal((0, 1), (result.SuccessCount, result.FailureCount));
            var failure = Assert.Single(result.Failures);
            Assert.Equal(1, failure.SequenceNumber);
            Assert.Equal("Not resubmitted: the dead-letter queue has a consumer, so the position of a message may have changed. Nothing was sent or removed.", failure.Error);
        }
        await fixture.WaitForMessageCountAsync(deadLetter, 2);
        Assert.Equal(0u, fixture.MessageCount(queue));
    }

    [Fact]
    public async Task The_queue_list_says_how_many_deliveries_the_broker_counted_as_acknowledged()
    {
        var queue = Queue("acknowledged");
        await _provider.CreateQueueAsync(queue);
        for (var i = 0; i < 3; i++) fixture.PublishToQueue(queue, $"message-{i}");
        Assert.Equal(3, fixture.ConsumeAndAcknowledge(queue, 3));

        long? acknowledged = null;
        var deadline = DateTime.UtcNow.AddSeconds(30);
        while (acknowledged != 3 && DateTime.UtcNow < deadline)
        {
            await Task.Delay(TimeSpan.FromMilliseconds(500));
            acknowledged = (await _provider.GetQueuesAsync()).Single(q => q.Name == queue).AcknowledgedMessageCount;
        }

        Assert.Equal(3, acknowledged);
        Assert.True(_provider.Capabilities.SupportsProcessedCounts);
    }

    [Fact]
    public async Task Receive_returns_the_message_and_removes_it_from_the_queue()
    {
        var queue = Queue("receive");
        await _provider.CreateQueueAsync(queue);
        await _provider.SendMessageAsync(queue, new SendMessageRequest { Body = "only" });

        var received = Assert.Single(await _provider.ReceiveMessagesAsync(queue, 10));

        await _provider.DisconnectAsync();
        await using var reader = await fixture.ConnectAsync();

        Assert.Equal("only", received.Body);
        Assert.Empty(await reader.PeekMessagesAsync(queue, 10));
        Assert.Equal(0u, fixture.MessageCount(queue));
    }

    [Fact]
    public async Task A_peek_with_a_cancelled_token_is_cancelled_and_leaves_both_messages_in_the_queue()
    {
        var queue = Queue("peek-cancelled");
        await _provider.CreateQueueAsync(queue);
        foreach (var body in new[] { "a", "b" }) fixture.PublishToQueue(queue, body);
        using var cancelled = new CancellationTokenSource();
        await cancelled.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => _provider.PeekMessagesAsync(queue, 10, cancellationToken: cancelled.Token));

        Assert.Equal(2u, fixture.MessageCount(queue));
    }

    [Fact]
    public async Task Purge_empties_the_queue()
    {
        var queue = Queue("purge");
        await _provider.CreateQueueAsync(queue);
        foreach (var body in new[] { "a", "b", "c" }) fixture.PublishToQueue(queue, body);
        Assert.Equal(3u, fixture.MessageCount(queue));

        await _provider.PurgeMessagesAsync(queue);

        Assert.Equal(0u, fixture.MessageCount(queue));
    }

    [Fact]
    public async Task A_queue_named_with_a_space_is_created_and_listed_under_that_name()
    {
        var queue = Queue("with space");

        await _provider.CreateQueueAsync(queue);
        var listed = (await _provider.GetQueuesAsync()).Select(q => q.Name).ToList();

        Assert.Contains(queue, listed);
    }

    [Fact]
    public async Task A_counts_read_finds_a_created_queue_and_binding_and_is_null_for_a_queue_or_exchange_that_does_not_exist()
    {
        var exchange = Exchange("counts-ex");
        var queue = Queue("counts-q");
        await _provider.CreateTopicAsync(exchange);
        await _provider.CreateSubscriptionAsync(exchange, queue);

        var queueCounts = await _provider.GetQueueCountsAsync(queue, CancellationToken.None);
        var subscriptionCounts = await _provider.GetSubscriptionCountsAsync(exchange, queue, CancellationToken.None);

        Assert.Equal(queue, queueCounts?.Name);
        Assert.Equal((queue, exchange), (subscriptionCounts?.Name, subscriptionCounts?.TopicName));
        Assert.Null(await _provider.GetQueueCountsAsync(RabbitMqFixture.UniqueName("missing"), CancellationToken.None));
        Assert.Null(await _provider.GetSubscriptionCountsAsync(RabbitMqFixture.UniqueName("missing-ex"), queue, CancellationToken.None));
    }

    [Fact]
    public async Task An_exchange_bound_to_an_exchange_is_not_listed_as_its_subscription_and_a_bound_queue_still_is()
    {
        var source = Exchange("e2e-src");
        var destination = Exchange("e2e-dst");
        var queue = Queue("e2e-q");
        await _provider.CreateTopicAsync(source);
        await _provider.CreateTopicAsync(destination);
        await _provider.CreateSubscriptionAsync(source, queue);
        using var bound = await fixture.Management.PostAsJsonAsync($"bindings/%2F/e/{source}/e/{destination}", new { routing_key = "k" });
        bound.EnsureSuccessStatusCode();

        var subscriptions = await _provider.GetSubscriptionsAsync(source);

        Assert.Equal([queue], subscriptions.Select(s => s.Name));
    }

    /// <summary>
    /// The counts the monitoring screen shows equal what the broker holds: 3 messages in a queue and 2 in its
    /// <c>.dlq</c>, read by the one-entity counts read, by the queue list and through a poll of the monitoring service.
    /// Unlike the rest of this class it reads the management statistics on purpose, because they are what the screen
    /// shows; they lag the broker by seconds, so each read is repeated until it matches or a deadline passes.
    /// </summary>
    [Fact]
    public async Task The_counts_on_the_monitoring_screen_equal_the_broker_three_active_and_two_dead_lettered()
    {
        var queue = Queue("counted");
        var deadLetter = $"{queue}.dlq";
        _queues.Add(deadLetter);
        await _provider.CreateQueueAsync(queue);
        await _provider.CreateQueueAsync(deadLetter);
        for (var i = 0; i < 3; i++) fixture.PublishToQueue(queue, $"active-{i}");
        for (var i = 0; i < 2; i++) fixture.PublishToQueue(deadLetter, $"dead-{i}");

        async Task<(long Active, long DeadLetter)> SettledAsync(Func<Task<(long, long)>> read)
        {
            var deadline = DateTime.UtcNow.AddSeconds(30);
            var counts = await read();
            while (counts != (3L, 2L) && DateTime.UtcNow < deadline)
            {
                await Task.Delay(TimeSpan.FromMilliseconds(500));
                counts = await read();
            }
            return counts;
        }

        var countsRead = await SettledAsync(async () =>
        {
            var read = await _provider.GetQueueCountsAsync(queue, CancellationToken.None);
            return (read!.ActiveMessageCount, read.DeadLetterMessageCount);
        });
        var listed = await SettledAsync(async () =>
        {
            var row = (await _provider.GetQueuesAsync()).Single(q => q.Name == queue);
            return (row.ActiveMessageCount, row.DeadLetterMessageCount);
        });
        var store = new MonitoringStore();
        var monitoring = new MonitoringBackgroundService(store, NullLogger.Instance, new ConfigurationBuilder().Build(), () => _provider);
        var polled = await SettledAsync(async () =>
        {
            Assert.True(monitoring.StartCycle(CancellationToken.None));
            await monitoring.Cycle;
            var row = store.GetLatest()!.Queues.Single(q => q.Name == queue);
            return (row.ActiveMessageCount, row.DeadLetterMessageCount);
        });

        Assert.Equal((3L, 2L), countsRead);
        Assert.Equal((3L, 2L), listed);
        Assert.Equal((3L, 2L), polled);
    }
}
