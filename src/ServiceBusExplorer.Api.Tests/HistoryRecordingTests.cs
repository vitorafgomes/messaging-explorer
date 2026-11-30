using System.Net;
using System.Net.Http.Json;
using System.Reflection;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.History;
using ServiceBusExplorer.Api.Monitoring;
using ServiceBusExplorer.Core.Abstractions;
using ServiceBusExplorer.Core.Models;
using ServiceBusExplorer.Core.Providers;
using ServiceBusExplorer.Core.Services;
using static ServiceBusExplorer.Api.Tests.EntityAdministrationTests;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>The whole API connected to a provider that answers what a test tells it, with a client that sends the key.</summary>
internal sealed class RecordingHost : IAsyncDisposable
{
    private readonly ApiFactory _base = new();

    private RecordingHost(Func<MethodInfo, object?[], object?> answer, IHistoryStore? store, IProviderCapabilities? capabilities)
    {
        var provider = DispatchProxy.Create<IMessagingProvider, RecordingProvider>();
        ((RecordingProvider)(object)provider).Answer = answer;
        ((RecordingProvider)(object)provider).DeclaredCapabilities = capabilities;
        var providers = ErrorBodyTests.StubProxy.For<IProviderFactory>(m => m.Name == nameof(IProviderFactory.CreateConnectedProviderAsync)
            ? Task.FromResult(provider)
            : throw new NotSupportedException());
        Factory = _base.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.AddSingleton(providers);
            if (store is not null) s.AddSingleton(store);
        }));
        Client = Factory.CreateClient();
        Client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.TestApiSecret);
    }

    public WebApplicationFactory<Program> Factory { get; }

    public HttpClient Client { get; }

    public string DataPath => _base.DataPath;

    public HistoryService History => Factory.Services.GetRequiredService<HistoryService>();

    public static async Task<RecordingHost> ConnectedAsync(Func<MethodInfo, object?[], object?> answer, bool historyOn = true, IHistoryStore? store = null, IProviderCapabilities? capabilities = null)
    {
        var host = new RecordingHost(answer, store, capabilities);
        await host.Factory.Services.GetRequiredService<IConnectionManager>()
            .SaveConnectionAsync(new ServiceBusConnection { Id = "c1", Name = "Sales, test", ConnectionString = "Endpoint=sb://fake/" });
        using var connected = await host.Client.PostAsync("/api/connections/c1/connect", null);
        Assert.Equal(HttpStatusCode.OK, connected.StatusCode);
        if (historyOn)
        {
            using var on = await host.Client.PutAsJsonAsync("/api/history/settings", new { enabled = true, keepDays = 7 });
            Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        }
        return host;
    }

    public async Task<(HttpStatusCode Status, string Body)> SendAsync(string method, string path, string? json)
    {
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        if (json is not null) request.Content = new StringContent(json, Encoding.UTF8, "application/json");
        using var response = await Client.SendAsync(request);
        return (response.StatusCode, await response.Content.ReadAsStringAsync());
    }

    public async Task<JsonElement> OperationsAsync()
    {
        using var response = await Client.GetAsync("/api/history/operations");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;
    }

    public async ValueTask DisposeAsync()
    {
        using (await Client.PostAsync("/api/connections/disconnect", null)) { }
        Client.Dispose();
        Factory.Dispose();
        _base.Dispose();
    }
}

/// <summary>Each resubmit, delete, move, purge and send the API answered is recorded once, with names and numbers only.</summary>
public class HistoryRecordingTests
{
    private const string Sentinel = "SENTINEL-NEVER-STORED";
    private const string Batch = """{"sequenceNumbers":[1,2,3]}""";
    private const string Move = """{"sequenceNumbers":[1,2,3],"targetQueueName":"orders-retry"}""";
    private const string Subscription = "/api/topics/events/subscriptions/audit";
    private const string Message = "{\"body\":\"" + Sentinel + "-body\",\"messageId\":\"" + Sentinel + "-id\",\"correlationId\":\"" + Sentinel + "-correlation\",\"properties\":{\"" + Sentinel + "-key\":\"" + Sentinel + "-value\"}}";

    private static object? Answers(MethodInfo m, object?[] _) => m.Name switch
    {
        nameof(IMessagingProvider.DeleteMessagesAsync) or nameof(IMessagingProvider.ResubmitDeadLetterMessagesAsync) or nameof(IMessagingProvider.MoveMessagesAsync) =>
            Task.FromResult(new BatchOperationResult
            {
                SuccessCount = 1,
                FailureCount = 2,
                Failures =
                {
                    new BatchOperationFailure { SequenceNumber = 2, Error = $"{Sentinel} not found" },
                    new BatchOperationFailure { SequenceNumber = 3, Error = $"{Sentinel} not removed", PossibleDuplicate = true },
                },
                NewMessageIds = { [1] = $"{Sentinel}-new-id" },
            }),
        nameof(IMessagingProvider.SendMessagesAsync) => Task.FromResult(new SendMessagesResult { SentCount = 1, Failures = { new SendMessageFailure { Index = 1, Error = $"{Sentinel} refused" } } }),
        nameof(IMessagingProvider.SendMessageAsync) => Task.FromResult<long?>(41),
        _ => null,
    };

    public static TheoryData<string, string, string?, string, string, int?, int, int> Operations => new()
    {
        { "POST", "/api/queues/orders/deadletter/resubmit-batch", Batch, "resubmit", "orders (dead-letter)", 1, 2, 1 },
        { "POST", "/api/queues/orders/transferdeadletter/resubmit-batch", Batch, "resubmit", "orders (transfer dead-letter)", 1, 2, 1 },
        { "POST", "/api/queues/orders/deadletter/7/resubmit", null, "resubmit", "orders (dead-letter)", 1, 0, 0 },
        { "POST", Subscription + "/deadletter/resubmit-batch", Batch, "resubmit", "events / audit (dead-letter)", 1, 2, 1 },
        { "POST", Subscription + "/deadletter/7/resubmit", null, "resubmit", "events / audit (dead-letter)", 1, 0, 0 },
        { "POST", "/api/queues/orders/messages/delete-batch", Batch, "delete", "orders", 1, 2, 1 },
        { "POST", "/api/queues/orders/deadletter/delete-batch", Batch, "delete", "orders (dead-letter)", 1, 2, 1 },
        { "POST", Subscription + "/transferdeadletter/delete-batch", Batch, "delete", "events / audit (transfer dead-letter)", 1, 2, 1 },
        { "POST", "/api/queues/orders/messages/move-batch", Move, "move", "orders to orders-retry", 1, 2, 1 },
        { "POST", "/api/queues/orders/deadletter/move-batch", Move, "move", "orders (dead-letter) to orders-retry", 1, 2, 1 },
        { "POST", Subscription + "/deadletter/move-batch", Move, "move", "events / audit (dead-letter) to orders-retry", 1, 2, 1 },
        { "DELETE", "/api/queues/orders/messages", null, "purge", "orders", null, 0, 0 },
        { "DELETE", "/api/queues/orders/deadletter", null, "purge", "orders (dead-letter)", null, 0, 0 },
        { "DELETE", Subscription + "/deadletter", null, "purge", "events / audit (dead-letter)", null, 0, 0 },
        { "POST", "/api/queues/orders/messages", "one", "send", "orders", 1, 0, 0 },
        { "POST", "/api/topics/events/messages", "one", "send", "events", 1, 0, 0 },
        { "POST", "/api/queues/orders/messages/batch", "two", "send", "orders", 1, 1, 0 },
        { "POST", "/api/topics/events/messages/batch", "two", "send", "events", 1, 1, 0 },
    };

    private const string Automatic = """{"sequenceNumbers":[1,2,3],"automatic":true}""";

    [Theory]
    [InlineData("/api/queues/orders/deadletter/resubmit-batch", "orders (dead-letter)")]
    [InlineData("/api/queues/orders/transferdeadletter/resubmit-batch", "orders (transfer dead-letter)")]
    [InlineData(Subscription + "/deadletter/resubmit-batch", "events / audit (dead-letter)")]
    public async Task A_resubmit_the_automatic_run_asked_for_is_recorded_as_an_auto_resubmit(string path, string entity)
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers);

        var answered = await host.SendAsync("POST", path, Automatic);

        Assert.Equal(HttpStatusCode.OK, answered.Status);
        var operation = Assert.Single((await host.OperationsAsync()).GetProperty("operations").EnumerateArray());
        Assert.Equal("auto resubmit", operation.GetProperty("kind").GetString());
        Assert.Equal(entity, operation.GetProperty("entity").GetString());
        Assert.Equal(1, operation.GetProperty("count").GetInt32());
    }

    private static MonitoringSnapshot Polled(object? source, long active = 1480, long deadLetter = 7) => new()
    {
        Source = source,
        Queues = [new MonitoringEntityDto { Name = "orders", ActiveMessageCount = active, DeadLetterMessageCount = deadLetter }, new MonitoringEntityDto { Name = "audit", ActiveMessageCount = 999 }],
        Subscriptions = [new MonitoringSubscriptionDto { TopicName = "events", Name = "audit", ActiveMessageCount = 30, DeadLetterMessageCount = 4 }, new MonitoringSubscriptionDto { TopicName = "other", Name = "audit", ActiveMessageCount = 888 }],
    };

    private static async Task<(JsonElement Operation, List<string> Calls)> PurgeAsync(string path, Func<object?, MonitoringSnapshot?> polled, IProviderCapabilities? capabilities = null)
    {
        var calls = new List<string>();
        await using var host = await RecordingHost.ConnectedAsync((m, a) => { calls.Add(m.Name); return Answers(m, a); }, capabilities: capabilities);
        if (polled(ServiceBusExplorer.Api.Controllers.ConnectionsController.GetCurrentProvider()) is { } snapshot)
            host.Factory.Services.GetRequiredService<MonitoringStore>().Add(snapshot);
        calls.Clear();

        var answered = await host.SendAsync("DELETE", path, null);

        Assert.Equal(HttpStatusCode.OK, answered.Status);
        return (Assert.Single((await host.OperationsAsync()).GetProperty("operations").EnumerateArray()).Clone(), calls);
    }

    [Theory]
    [InlineData("/api/queues/orders/messages", 1480)]
    [InlineData("/api/queues/orders/deadletter", 7)]
    [InlineData(Subscription + "/messages", 30)]
    [InlineData(Subscription + "/deadletter", 4)]
    public async Task A_purge_records_how_many_messages_the_last_poll_counted_there_and_calls_the_broker_for_the_purge_only(string path, int count)
    {
        var (operation, calls) = await PurgeAsync(path, provider => Polled(provider));

        Assert.Equal("purge", operation.GetProperty("kind").GetString());
        Assert.Equal(count, operation.GetProperty("count").GetInt32());
        Assert.Equal([nameof(IMessagingProvider.PurgeMessagesAsync)], calls);
    }

    [Fact]
    public async Task A_purge_before_any_poll_is_not_counted()
    {
        var (operation, calls) = await PurgeAsync("/api/queues/orders/messages", _ => null);

        Assert.Equal(JsonValueKind.Null, operation.GetProperty("count").ValueKind);
        Assert.Equal([nameof(IMessagingProvider.PurgeMessagesAsync)], calls);
    }

    [Fact]
    public async Task A_purge_never_takes_the_count_of_a_poll_of_another_connection_or_of_an_entity_the_poll_did_not_list()
    {
        var (another, _) = await PurgeAsync("/api/queues/orders/messages", _ => Polled(new object()));
        var (unlisted, _) = await PurgeAsync("/api/queues/billing/messages", provider => Polled(provider));

        Assert.Equal(JsonValueKind.Null, another.GetProperty("count").ValueKind);
        Assert.Equal(JsonValueKind.Null, unlisted.GetProperty("count").ValueKind);
    }

    [Theory]
    [InlineData(-1L)]
    [InlineData(1L + int.MaxValue)]
    public async Task A_count_below_zero_or_too_large_to_hold_is_recorded_as_not_counted(long given)
    {
        var (operation, _) = await PurgeAsync("/api/queues/orders/messages", provider => Polled(provider, active: given));

        Assert.Equal(JsonValueKind.Null, operation.GetProperty("count").ValueKind);
    }

    [Fact]
    public async Task A_purge_on_a_broker_that_gives_no_counts_is_not_counted_whatever_the_poll_holds()
    {
        var (operation, _) = await PurgeAsync("/api/queues/orders/messages", provider => Polled(provider),
            ErrorBodyTests.StubProxy.For<IProviderCapabilities>(p => p.ReturnType == typeof(bool) ? false : throw new NotSupportedException(p.Name)));

        Assert.Equal(JsonValueKind.Null, operation.GetProperty("count").ValueKind);
    }

    [Fact]
    public async Task The_poll_the_API_runs_is_given_the_history_the_routes_read()
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers, historyOn: false);

        var poll = Assert.Single(host.Factory.Services.GetServices<Microsoft.Extensions.Hosting.IHostedService>().OfType<MonitoringBackgroundService>());
        var history = typeof(MonitoringBackgroundService).GetField("_history", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(poll);

        Assert.Same(host.History, history);
    }

    private static string? Body(string? json) => json switch { "one" => Message, "two" => $"[{Message},{Message}]", _ => json };

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Each_operation_the_API_answered_is_recorded_once_with_its_kind_entity_and_numbers(
        string method, string path, string? json, string kind, string entity, int? count, int leftBehind, int possibleDuplicates)
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers);
        var before = DateTimeOffset.UtcNow.AddSeconds(-1);

        var answered = await host.SendAsync(method, path, Body(json));

        Assert.Equal(HttpStatusCode.OK, answered.Status);
        var read = await host.OperationsAsync();
        Assert.True(read.GetProperty("enabled").GetBoolean());
        var operation = Assert.Single(read.GetProperty("operations").EnumerateArray());
        Assert.Equal("Sales, test", operation.GetProperty("connection").GetString());
        Assert.Equal(kind, operation.GetProperty("kind").GetString());
        Assert.Equal(entity, operation.GetProperty("entity").GetString());
        Assert.Equal(count, operation.GetProperty("count").ValueKind == JsonValueKind.Null ? null : operation.GetProperty("count").GetInt32());
        Assert.Equal(leftBehind, operation.GetProperty("leftBehind").GetInt32());
        Assert.Equal(possibleDuplicates, operation.GetProperty("possibleDuplicates").GetInt32());
        Assert.InRange(operation.GetProperty("at").GetDateTimeOffset(), before, DateTimeOffset.UtcNow.AddSeconds(1));
        Assert.InRange(operation.GetProperty("durationMs").GetInt64(), 0, 60_000);
    }

    [Theory]
    [MemberData(nameof(Operations))]
    public async Task Nothing_of_a_message_or_of_a_failure_reaches_the_file_or_the_answer(
        string method, string path, string? json, string kind, string entity, int? count, int leftBehind, int possibleDuplicates)
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers);

        await host.SendAsync(method, path, Body(json));

        var read = await host.OperationsAsync();
        Assert.Equal((kind, entity), (read.GetProperty("operations")[0].GetProperty("kind").GetString(), read.GetProperty("operations")[0].GetProperty("entity").GetString()));
        Assert.DoesNotContain("SENTINEL", read.GetRawText(), StringComparison.Ordinal);
        var file = File.ReadAllBytes(Path.Combine(host.DataPath, "history.db"));
        Assert.DoesNotContain("SENTINEL", Encoding.UTF8.GetString(file), StringComparison.Ordinal);
        Assert.DoesNotContain("SENTINEL", Encoding.Unicode.GetString(file), StringComparison.Ordinal);
        _ = (count, leftBehind, possibleDuplicates);
    }

    [Fact]
    public async Task The_operations_route_also_answers_the_totals_of_the_last_24_hours_by_kind()
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers);
        host.History.Record(new HistoryOperation(DateTimeOffset.UtcNow.AddHours(-25), "Sales, test", "resubmit", "orders (dead-letter)", 999, 0, 0, 100));
        await host.SendAsync("POST", "/api/queues/orders/deadletter/resubmit-batch", Batch);
        await host.SendAsync("POST", "/api/queues/billing/messages/delete-batch", Batch);

        var totals = (await host.OperationsAsync()).GetProperty("totals").EnumerateArray().OrderBy(t => t.GetProperty("kind").GetString()).ToList();

        Assert.Equal(
            [("delete", 1L, 2L), ("resubmit", 1L, 2L)],
            totals.Select(t => (t.GetProperty("kind").GetString()!, t.GetProperty("count").GetInt64(), t.GetProperty("leftBehind").GetInt64())));
    }

    [Fact]
    public async Task The_hours_route_answers_24_hours_of_the_connected_broker_behind_the_key_and_a_fixed_sentence_when_the_history_cannot_be_read()
    {
        var store = new FakeHistoryStore();
        await using var host = await RecordingHost.ConnectedAsync(Answers, store: store);
        host.History.Record(new HistoryCountReading(DateTimeOffset.UtcNow.AddSeconds(-40), "c1", 3, 0, null));
        host.History.Record(new HistoryCountReading(DateTimeOffset.UtcNow.AddSeconds(-10), "c1", 3, 0, 30));
        host.History.Record(new HistoryCountReading(DateTimeOffset.UtcNow.AddSeconds(-5), "another", 3, 0, 900));
        host.History.Record(new HistoryCountReading(DateTimeOffset.UtcNow.AddSeconds(-1), "another", 3, 0, 990));

        using var anonymous = host.Factory.CreateClient();
        using var refused = await anonymous.GetAsync("/api/history/hours");
        var answered = await host.SendAsync("GET", "/api/history/hours", null);
        store.Failure = new IOException("SENTINEL /home/someone/history.db");
        var failed = await host.SendAsync("GET", "/api/history/hours", null);

        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
        Assert.Equal(HttpStatusCode.OK, answered.Status);
        var hours = JsonDocument.Parse(answered.Body).RootElement.GetProperty("hours");
        Assert.Equal(24, hours.GetArrayLength());
        Assert.Equal(30, hours.EnumerateArray().Sum(hour => hour.GetProperty("broker").ValueKind == JsonValueKind.Null ? 0 : hour.GetProperty("broker").GetInt64()));
        Assert.Equal(0, hours[23].GetProperty("app").GetInt64());
        Assert.True(hours[23].GetProperty("start").GetDateTimeOffset() <= DateTimeOffset.UtcNow);
        Assert.Equal((HttpStatusCode.InternalServerError, """{"message":"Could not read the Monitoring history."}"""), failed);
    }

    [Fact]
    public async Task With_the_history_off_the_operation_is_kept_for_the_session_only_and_nothing_is_written()
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers, historyOn: false);

        await host.SendAsync("POST", "/api/queues/orders/deadletter/resubmit-batch", Batch);

        var read = await host.OperationsAsync();
        Assert.False(read.GetProperty("enabled").GetBoolean());
        Assert.Equal("orders (dead-letter)", Assert.Single(read.GetProperty("operations").EnumerateArray()).GetProperty("entity").GetString());
        Assert.False(File.Exists(Path.Combine(host.DataPath, "history.db")));
    }

    [Theory]
    [InlineData("GET", "/api/queues/orders/deadletter?count=5", null)]
    [InlineData("POST", "/api/queues/orders/deadletter/search", """{"query":"order","count":5}""")]
    [InlineData("GET", "/api/history", null)]
    public async Task A_route_that_moves_or_removes_nothing_records_nothing(string method, string path, string? json)
    {
        await using var host = await RecordingHost.ConnectedAsync(Answers);

        await host.SendAsync(method, path, json);

        Assert.Empty((await host.OperationsAsync()).GetProperty("operations").EnumerateArray());
    }

    [Theory]
    [InlineData("POST", "/api/queues/orders/deadletter/resubmit-batch", Batch, nameof(IMessagingProvider.ResubmitDeadLetterMessagesAsync))]
    [InlineData("DELETE", "/api/queues/orders/deadletter", null, nameof(IMessagingProvider.PurgeMessagesAsync))]
    [InlineData("POST", "/api/queues/orders/messages", "one", nameof(IMessagingProvider.SendMessageAsync))]
    public async Task An_operation_the_broker_refused_records_nothing(string method, string path, string? json, string providerMethod)
    {
        await using var host = await RecordingHost.ConnectedAsync((m, _) => m.Name == providerMethod ? throw new InvalidOperationException("broker down") : null);

        var answered = await host.SendAsync(method, path, Body(json));

        Assert.Equal(HttpStatusCode.InternalServerError, answered.Status);
        Assert.Empty((await host.OperationsAsync()).GetProperty("operations").EnumerateArray());
    }

    [Theory]
    [InlineData("POST", "/api/queues/orders/deadletter/resubmit-batch", Batch)]
    [InlineData("POST", "/api/queues/orders/messages/move-batch", Move)]
    [InlineData("DELETE", "/api/queues/orders/deadletter", null)]
    [InlineData("POST", "/api/queues/orders/messages/batch", "two")]
    public async Task A_history_that_cannot_be_written_leaves_the_answer_of_the_operation_as_it_is(string method, string path, string? json)
    {
        (HttpStatusCode Status, string Body) plain;
        await using (var off = await RecordingHost.ConnectedAsync(Answers, historyOn: false)) plain = await off.SendAsync(method, path, Body(json));
        var store = new FakeHistoryStore();
        await using var host = await RecordingHost.ConnectedAsync(Answers, store: store);
        store.Failure = new Microsoft.Data.Sqlite.SqliteException("database is locked", 5);

        var answered = await host.SendAsync(method, path, Body(json));

        Assert.Equal(HttpStatusCode.OK, answered.Status);
        Assert.Equal(plain, answered);
        Assert.True(store.Calls > 0, "the record was attempted");
    }

    [Theory]
    [InlineData("POST", "/api/queues/orders/deadletter/resubmit-batch", Batch)]
    [InlineData("DELETE", "/api/queues/orders/deadletter", null)]
    public async Task A_connection_name_that_cannot_be_read_leaves_the_answer_of_the_operation_as_it_is_and_records_nothing(string method, string path, string? json)
    {
        (HttpStatusCode Status, string Body) plain;
        await using (var off = await RecordingHost.ConnectedAsync(Answers, historyOn: false)) plain = await off.SendAsync(method, path, Body(json));
        await using var host = await RecordingHost.ConnectedAsync(Answers);
        File.WriteAllText(Path.Combine(host.DataPath, "workspace.json"), "{ \"Connections\": [ CORRUPT");

        var answered = await host.SendAsync(method, path, Body(json));

        Assert.Equal(plain, answered);
        Assert.Empty((await host.OperationsAsync()).GetProperty("operations").EnumerateArray());
    }

    [Fact]
    public async Task The_operations_route_answers_401_without_the_key_and_500_with_a_fixed_sentence_when_the_history_cannot_be_read()
    {
        var store = new FakeHistoryStore();
        await using var host = await RecordingHost.ConnectedAsync(Answers, store: store);
        using var anonymous = host.Factory.CreateClient();
        using var refused = await anonymous.GetAsync("/api/history/operations");
        Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);

        store.Failure = new IOException("SENTINEL /home/someone/history.db");
        var failed = await host.SendAsync("GET", "/api/history/operations", null);

        Assert.Equal(HttpStatusCode.InternalServerError, failed.Status);
        Assert.Equal("""{"message":"Could not read the Monitoring history."}""", failed.Body);
    }
}

/// <summary>
/// The calls of one run are one operation, joined when they are recorded, on disk with the history on and in memory
/// with it off; and the list is bounded.
/// </summary>
public class HistoryOperationsTests
{
    private static readonly DateTimeOffset Start = new(2026, 11, 24, 15, 0, 0, TimeSpan.Zero);

    private static HistoryService NewService(bool onDisk)
    {
        var data = Directory.CreateTempSubdirectory("sbx-history-").FullName;
        var service = new HistoryService(data, new SqliteHistoryStore(data), NullLogger<HistoryService>.Instance);
        if (onDisk) service.Change(true, 7);
        return service;
    }

    private static HistoryOperation Call(int secondsIn, string kind = "resubmit", string entity = "orders (dead-letter)", int? count = 50, int left = 0, int duplicates = 0, long durationMs = 2000, string connection = "Sales, test") =>
        new(Start.AddSeconds(secondsIn), connection, kind, entity, count, left, duplicates, durationMs);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Calls_of_one_kind_on_one_entity_less_than_a_minute_apart_are_one_operation_from_the_first_start_to_the_last_end(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Call(0));
        service.Record(Call(3, left: 2, duplicates: 1));
        service.Record(Call(64, count: 10));

        var operation = Assert.Single(service.Operations()!);

        Assert.Equal(new HistoryOperation(Start, "Sales, test", "resubmit", "orders (dead-letter)", 110, 2, 1, 66_000), operation);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_of_many_thousand_calls_is_one_operation_with_every_message_counted(bool onDisk)
    {
        var service = NewService(onDisk);
        for (var i = 0; i < 2500; i++) service.Record(Call(i * 3, count: 10, durationMs: 1000));

        var operation = Assert.Single(service.Operations()!);

        Assert.Equal(25_000, operation.Count);
        Assert.Equal(Start, operation.At);
        Assert.Equal(2499 * 3000 + 1000, operation.DurationMs);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_call_more_than_a_minute_after_the_last_one_ended_another_kind_another_entity_or_another_connection_is_its_own_operation_newest_first(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Call(0));
        service.Record(Call(63));
        service.Record(Call(70, kind: "delete"));
        service.Record(Call(75, entity: "billing"));
        service.Record(Call(80, connection: "Local RabbitMQ"));

        var operations = service.Operations()!;

        Assert.Equal(
            [Start.AddSeconds(80), Start.AddSeconds(75), Start.AddSeconds(70), Start.AddSeconds(63), Start],
            operations.Select(o => o.At));
        Assert.All(operations, o => Assert.Equal(50, o.Count));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Calls_that_interleave_with_another_entity_still_join_their_own_run(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Call(0));
        service.Record(Call(1, entity: "billing"));
        service.Record(Call(4));

        var operations = service.Operations()!;

        Assert.Equal(2, operations.Count);
        Assert.Equal(100, operations.Single(o => o.Entity == "orders (dead-letter)").Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_with_a_call_that_was_not_counted_is_not_counted(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Call(0, kind: "purge", count: null));
        service.Record(Call(3, kind: "purge", count: 5));
        service.Record(Call(6, kind: "purge", count: null));

        Assert.Null(Assert.Single(service.Operations()!).Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_list_holds_the_newest_hundred_operations(bool onDisk)
    {
        var service = NewService(onDisk);
        for (var i = 0; i < 130; i++) service.Record(Call(i * 100, entity: $"queue-{i}"));

        var operations = service.Operations()!;

        Assert.Equal(HistoryService.MaxOperations, operations.Count);
        Assert.Equal(100, HistoryService.MaxOperations);
        Assert.Equal("queue-129", operations[0].Entity);
        Assert.Equal("queue-30", operations[^1].Entity);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_totals_add_what_each_kind_of_operation_did_since_a_time_and_leave_out_what_was_not_counted(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Call(-7200, count: 999));
        service.Record(Call(0, count: 1600, left: 2, duplicates: 1));
        service.Record(Call(300, count: 40, left: 1));
        service.Record(Call(400, kind: "delete", entity: "billing", count: 200));
        service.Record(Call(500, kind: "move", count: 22));
        service.Record(Call(600, kind: "purge", count: null));

        var totals = service.Totals(Start.AddSeconds(-1))!;

        Assert.Equal(
            [new HistoryTotal("delete", 200, 0), new HistoryTotal("move", 22, 0), new HistoryTotal("purge", 0, 0), new HistoryTotal("resubmit", 1640, 3)],
            totals.OrderBy(t => t.Kind));
    }

    [Fact]
    public void Totals_of_a_history_that_cannot_be_read_answer_null()
    {
        var store = new FakeHistoryStore();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance);
        service.Change(true, 7);
        store.Failure = new IOException("locked");

        Assert.Null(service.Totals(Start));
    }

    private static readonly DateTimeOffset Now = new(2026, 11, 24, 16, 20, 0, TimeSpan.Zero);

    private static HistoryCountReading Reading(int minutesBeforeNow, long? acknowledged, string connection = "c1") =>
        new(Now.AddMinutes(-minutesBeforeNow), connection, 10, 1, acknowledged);

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_hours_are_the_last_24_ending_with_the_current_one_each_with_what_the_broker_acknowledged_in_it_and_what_this_app_did_in_it(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Reading(200, null));
        service.Record(Reading(190, 100));
        service.Record(Reading(130, 400));
        service.Record(Reading(70, 0));
        service.Record(Reading(10, 300));
        service.Record(Reading(8, 100));
        service.Record(Reading(5, 2000, connection: "c2"));
        service.Record(new HistoryOperation(Now.AddMinutes(-65), "Sales, test", "resubmit", "orders (dead-letter)", 900, 0, 0, 1000));
        service.Record(new HistoryOperation(Now.AddMinutes(-64), "Sales, test", "delete", "billing", 200, 0, 0, 100));
        service.Record(new HistoryOperation(Now.AddMinutes(-63), "Sales, test", "auto resubmit", "audit (dead-letter)", 40, 0, 0, 100));
        service.Record(new HistoryOperation(Now.AddMinutes(-3), "Sales, test", "move", "orders", 22, 0, 0, 100));
        service.Record(new HistoryOperation(Now.AddMinutes(-2), "Sales, test", "send", "orders", 500, 0, 0, 100));
        service.Record(new HistoryOperation(Now.AddMinutes(-1), "Sales, test", "purge", "orders", null, 0, 0, 100));

        var hours = service.Hours(Now, "c1")!;

        Assert.Equal(24, hours.Count);
        Assert.Equal(new DateTimeOffset(2026, 11, 23, 17, 0, 0, TimeSpan.Zero), hours[0].Start);
        Assert.Equal(new DateTimeOffset(2026, 11, 24, 16, 0, 0, TimeSpan.Zero), hours[^1].Start);
        Assert.All(hours.Take(20), hour => Assert.Equal((null, 0L), (hour.Broker, hour.App)));
        Assert.Equal(
            [(100L, 0L), (400L, 0L), (0L, 1140L), (400L, 22L)],
            hours.Skip(20).Select(hour => (hour.Broker!.Value, hour.App)));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_run_that_spans_hours_counts_each_call_in_the_hour_it_ran_and_one_that_began_before_the_24_hours_still_counts_what_it_did_inside_them(bool onDisk)
    {
        var service = NewService(onDisk);
        for (var minutes = 25 * 60; minutes >= 23 * 60; minutes -= 1)
            service.Record(new HistoryOperation(Now.AddMinutes(-minutes), "Sales, test", "auto resubmit", "orders (dead-letter)", 10, 1, 0, 50_000));

        var hours = service.Hours(Now, "c1")!;
        var run = Assert.Single(service.Operations()!);

        Assert.Equal((1210, 121), (run.Count, run.LeftBehind));
        Assert.Equal([210L, 0L], hours.Take(2).Select(hour => hour.App));
        var total = Assert.Single(service.Totals(Now.AddHours(-23))!);
        Assert.Equal(("auto resubmit", 210L, 21L), (total.Kind, total.Count, total.LeftBehind));
    }

    [Fact]
    public void With_the_history_off_the_totals_count_every_operation_of_the_session_beyond_the_hundred_the_list_holds()
    {
        var service = NewService(onDisk: false);
        for (var i = 0; i < 150; i++) service.Record(new HistoryOperation(Now.AddMinutes(-150 + i), "Sales, test", "delete", $"queue-{i}", 2, 1, 0, 100));

        Assert.Equal(HistoryService.MaxOperations, service.Operations()!.Count);
        var total = Assert.Single(service.Totals(Now.AddHours(-23))!);
        Assert.Equal((300L, 150L), (total.Count, total.LeftBehind));
        Assert.Equal(300, service.Hours(Now, "c1")!.Sum(hour => hour.App));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_call_that_started_before_the_run_it_joins_moves_the_start_of_the_run_back_and_the_run_lasts_until_the_last_end(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Call(600, durationMs: 1_000));
        service.Record(Call(0, durationMs: 590_000));

        var run = Assert.Single(service.Operations()!);

        Assert.Equal((Start, 601_000L, 100), (run.At, run.DurationMs, run.Count));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Deleting_the_history_or_turning_it_off_also_forgets_what_this_session_held_so_nothing_deleted_shows_again(bool turnOff)
    {
        var service = NewService(onDisk: true);
        service.Record(Call(0));
        service.Record(Reading(10, 40));

        if (turnOff) service.Change(false, 7);
        else Assert.True(service.Delete());

        Assert.Empty(service.Operations()!);
        Assert.Empty(service.Totals(Start.AddHours(-23))!);
        Assert.All(service.Hours(Now, "c1")!, hour => Assert.Equal((null, 0L), (hour.Broker, hour.App)));
        Assert.Equal(0, service.SessionReadings);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_broker_that_does_not_count_what_was_processed_has_no_number_in_any_hour(bool onDisk)
    {
        var service = NewService(onDisk);
        service.Record(Reading(15, null));
        service.Record(Reading(10, null));

        Assert.All(service.Hours(Now, "c1")!, hour => Assert.Null(hour.Broker));
    }

    [Fact]
    public void With_the_history_off_the_readings_of_the_session_older_than_a_day_are_dropped_and_the_store_is_never_called()
    {
        var store = new FakeHistoryStore();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance);
        for (var minutes = 3 * 24 * 60; minutes >= 0; minutes -= 30) service.Record(Reading(minutes, 30));

        Assert.InRange(service.SessionReadings, 48, 51);
        Assert.Equal(0, store.Calls);
        Assert.Equal(60, service.Hours(Now, "c1")![^2].Broker);
    }

    [Fact]
    public void Hours_of_a_history_that_cannot_be_read_answer_null()
    {
        var store = new FakeHistoryStore();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance);
        service.Change(true, 7);
        store.Failure = new IOException("locked");

        Assert.Null(service.Hours(Now, "c1"));
    }

    [Fact]
    public void With_the_history_off_the_store_is_never_called()
    {
        var store = new FakeHistoryStore();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance);
        for (var i = 0; i < 300; i++) service.Record(Call(i * 100, entity: $"queue-{i}"));

        Assert.Equal(HistoryService.MaxOperations, service.Operations()!.Count);
        Assert.Equal(0, store.Calls);
    }

    [Fact]
    public void A_history_that_cannot_be_read_answers_null()
    {
        var store = new FakeHistoryStore();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance);
        service.Change(true, 7);
        store.Failure = new IOException("locked");

        Assert.Null(service.Operations());
    }
}
