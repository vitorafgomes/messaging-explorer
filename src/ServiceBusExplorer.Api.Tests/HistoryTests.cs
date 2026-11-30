using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.Controllers;
using ServiceBusExplorer.Api.History;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>A store in memory that counts its calls and throws what a test tells it to.</summary>
internal sealed class FakeHistoryStore : IHistoryStore
{
    public Exception? Failure { get; set; }
    public List<HistoryOperation> Operations { get; } = [];
    public List<HistoryCountReading> Readings { get; } = [];
    public List<DateTimeOffset> Cutoffs { get; } = [];
    public List<long> Trims { get; } = [];
    public int Deletes { get; private set; }
    public int Calls { get; private set; }
    public string FilePath => "/data/history.db";

    public void Append(HistoryOperation operation) { Call(); Operations.Add(operation); }
    public void Append(HistoryCountReading reading) { Call(); Readings.Add(reading); }
    public void DeleteOlderThan(DateTimeOffset cutoff) { Call(); Cutoffs.Add(cutoff); }
    public void Trim(long maxBytes) { Call(); Trims.Add(maxBytes); }
    public void DeleteAll() { Call(); Deletes++; Operations.Clear(); Readings.Clear(); }
    public HistoryStats Stats() { Call(); return new HistoryStats(0, null, Operations.Count, Readings.Count); }
    public IReadOnlyList<HistoryCountReading> ReadingsSince(DateTimeOffset since) { Call(); return [.. Readings.Where(r => r.At >= since)]; }
    public IReadOnlyList<HistoryHourTotal> HourTotals(DateTimeOffset since)
    {
        Call();
        static DateTimeOffset Hour(DateTimeOffset at) => new(at.UtcTicks - at.UtcTicks % TimeSpan.TicksPerHour, TimeSpan.Zero);
        return [.. Operations.Where(o => Hour(o.At) >= Hour(since)).GroupBy(o => (Hour(o.At), o.Kind))
            .Select(g => new HistoryHourTotal(g.Key.Item1, g.Key.Kind, g.Sum(o => o.Count ?? 0L), g.Sum(o => (long)o.LeftBehind)))];
    }
    public IReadOnlyList<HistoryOperation> LatestOperations(int limit) { Call(); return [.. Operations.OrderByDescending(o => o.At).Take(limit)]; }

    private void Call()
    {
        Calls++;
        if (Failure is not null) throw Failure;
    }
}

/// <summary>Log lines as text, exception included, for a test that asserts what a log does not hold.</summary>
internal sealed class HistoryLog : ILoggerProvider, ILogger<HistoryService>
{
    public ConcurrentQueue<string> Lines { get; } = new();
    public ILogger CreateLogger(string categoryName) => this;
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter) =>
        Lines.Enqueue($"{logLevel} {formatter(state, exception)} {exception}");
    public void Dispose() { }
}

public class HistoryStoreTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 24, 12, 0, 0, TimeSpan.Zero);

    private static SqliteHistoryStore NewStore() => new(Directory.CreateTempSubdirectory("sbx-history-").FullName);

    private static HistoryOperation Operation(DateTimeOffset at, string entity = "orders") => new(at, "Local RabbitMQ", "resubmit", entity, 12, 1, 0, 340);

    [Fact]
    public void An_absent_file_holds_nothing_and_reading_it_creates_nothing()
    {
        var store = NewStore();

        var stats = store.Stats();
        store.DeleteOlderThan(Now);
        store.Trim(1);

        Assert.Equal(new HistoryStats(0, null, 0, 0), stats);
        Assert.False(File.Exists(store.FilePath), "reading, pruning or trimming must not create history.db");
    }

    [Fact]
    public void The_stats_say_the_size_the_oldest_record_and_how_many_of_each_kind()
    {
        var store = NewStore();
        store.Append(Operation(Now.AddDays(-2)));
        store.Append(Operation(Now));
        store.Append(new HistoryCountReading(Now.AddDays(-3), "c1", 5, 2, 40));

        var stats = store.Stats();

        Assert.Equal(2, stats.Operations);
        Assert.Equal(1, stats.CountReadings);
        Assert.Equal(Now.AddDays(-3), stats.OldestRecord);
        Assert.Equal(new FileInfo(store.FilePath).Length, stats.SizeBytes);
        Assert.True(stats.SizeBytes > 0);
    }

    [Fact]
    public void Deleting_older_than_a_date_removes_the_older_records_of_both_kinds_and_keeps_the_rest()
    {
        var store = NewStore();
        store.Append(Operation(Now.AddDays(-8)));
        store.Append(Operation(Now.AddDays(-6)));
        store.Append(new HistoryCountReading(Now.AddDays(-9), "c1", 5, 2, 40));
        store.Append(new HistoryCountReading(Now.AddDays(-1), "c1", 5, 2, 40));

        store.DeleteOlderThan(Now.AddDays(-7));

        var stats = store.Stats();
        Assert.Equal(1, stats.Operations);
        Assert.Equal(1, stats.CountReadings);
        Assert.Equal(Now.AddDays(-6), stats.OldestRecord);
    }

    [Fact]
    public void Deleting_all_removes_the_file()
    {
        var store = NewStore();
        store.Append(Operation(Now));

        store.DeleteAll();

        Assert.False(File.Exists(store.FilePath));
        Assert.Equal(new HistoryStats(0, null, 0, 0), store.Stats());
    }

    [Fact]
    public void A_file_over_the_ceiling_loses_its_oldest_records_until_it_is_under_it_and_keeps_the_newest()
    {
        var store = NewStore();
        for (var i = 0; i < 600; i++) store.Append(Operation(Now.AddMinutes(i * 5), "orders-" + new string('x', 200)));
        var before = store.Stats();
        var ceiling = before.SizeBytes / 2;

        store.Trim(ceiling);

        var after = store.Stats();
        Assert.True(after.SizeBytes <= ceiling, $"the file is {after.SizeBytes} bytes, over the ceiling of {ceiling}");
        Assert.InRange(after.Operations, 1, before.Operations - 1);
        Assert.True(after.OldestRecord > Now, "the oldest records go first");
        store.DeleteOlderThan(Now.AddMinutes(599 * 5));
        Assert.Equal(1, store.Stats().Operations);
    }

    [Fact]
    public void A_file_under_the_ceiling_loses_nothing()
    {
        var store = NewStore();
        store.Append(Operation(Now));

        store.Trim(HistoryService.MaxBytes);

        Assert.Equal(1, store.Stats().Operations);
    }

    [Fact]
    public void The_file_holds_the_names_and_the_numbers_and_has_no_place_for_a_body_a_property_a_connection_string_a_password_or_a_key()
    {
        var store = NewStore();
        store.Append(new HistoryOperation(Now, "Local RabbitMQ", "resubmit", "orders", 12, 1, 0, 340));
        store.Append(new HistoryCountReading(Now, "c1", 5, 2, 40));

        var columns = new List<string>();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={store.FilePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT m.name || '.' || p.name FROM sqlite_master m JOIN pragma_table_info(m.name) p WHERE m.type = 'table' ORDER BY 1";
            using var reader = command.ExecuteReader();
            while (reader.Read()) columns.Add(reader.GetString(0));
        }

        Assert.Equal(
            [
                "count_readings.acknowledged", "count_readings.active", "count_readings.at", "count_readings.connection", "count_readings.dead_letter", "count_readings.queues",
                "operation_hours.at", "operation_hours.count", "operation_hours.kind", "operation_hours.left_behind",
                "operations.at", "operations.connection", "operations.count", "operations.duration_ms", "operations.entity", "operations.kind", "operations.left_behind", "operations.possible_duplicates",
            ],
            columns);
        string[] inputs = [.. typeof(HistoryOperation).GetProperties().Select(p => p.Name), .. typeof(HistoryCountReading).GetProperties().Select(p => p.Name)];
        Assert.Equal(["At", "Connection", "Kind", "Entity", "Count", "LeftBehind", "PossibleDuplicates", "DurationMs", "At", "Connection", "Active", "DeadLetter", "Acknowledged"], inputs);
    }

    [Fact]
    public void A_file_of_the_first_layout_loses_its_readings_which_were_running_totals_keeps_its_operations_and_gains_their_hours_once()
    {
        var store = NewStore();
        using (var connection = new Microsoft.Data.Sqlite.SqliteConnection($"Data Source={store.FilePath};Pooling=False"))
        {
            connection.Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"""
                CREATE TABLE operations (at INTEGER NOT NULL, connection TEXT NOT NULL, kind TEXT NOT NULL, entity TEXT NOT NULL, count INTEGER, left_behind INTEGER NOT NULL, possible_duplicates INTEGER NOT NULL, duration_ms INTEGER NOT NULL);
                CREATE TABLE count_readings (at INTEGER NOT NULL, connection TEXT NOT NULL, active INTEGER NOT NULL, dead_letter INTEGER NOT NULL, acknowledged INTEGER, queues INTEGER NOT NULL);
                INSERT INTO operations VALUES ({Now.ToUnixTimeMilliseconds()}, 'c', 'delete', 'orders', 12, 1, 0, 10);
                INSERT INTO operations VALUES ({Now.ToUnixTimeMilliseconds() + 1}, 'c', 'purge', 'orders', NULL, 0, 0, 10);
                INSERT INTO count_readings VALUES ({Now.ToUnixTimeMilliseconds()}, 'c1', 5, 2, 48000, 3);
                """;
            command.ExecuteNonQuery();
        }

        var readings = store.ReadingsSince(Now.AddDays(-1));
        store.Append(new HistoryCountReading(Now, "c1", 5, 2, 40));
        var hours = store.HourTotals(Now.AddHours(-1));

        Assert.Empty(readings);
        Assert.Equal(40, Assert.Single(store.ReadingsSince(Now.AddDays(-1))).Acknowledged);
        Assert.Equal(2, store.Stats().Operations);
        Assert.Equal([("delete", 12L, 1L), ("purge", 0L, 0L)], hours.OrderBy(h => h.Kind).Select(h => (h.Kind, h.Count, h.LeftBehind)));
    }

    [Fact]
    public void A_file_that_is_not_a_history_throws_to_the_caller()
    {
        var folder = Directory.CreateTempSubdirectory("sbx-history-").FullName;
        File.WriteAllText(Path.Combine(folder, SqliteHistoryStore.FileName), new string('x', 4096));
        var store = new SqliteHistoryStore(folder);

        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => store.Append(Operation(Now)));
        Assert.Throws<Microsoft.Data.Sqlite.SqliteException>(() => store.Stats());
    }
}

public class HistoryServiceTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 13, 9, 0, 0, TimeSpan.Zero);
    private readonly string _data = Directory.CreateTempSubdirectory("sbx-history-").FullName;
    private readonly FakeHistoryStore _store = new();
    private readonly HistoryLog _log = new();
    private readonly MonitoringBackgroundServiceTests.ManualTimeProvider _clock = new();

    private HistoryService NewService() => new(_data, _store, _log, _clock);

    private static HistoryOperation Operation => new(Now, "Local RabbitMQ", "resubmit", "orders", 12, 1, 0, 340);

    [Fact]
    public void It_is_off_by_default_with_seven_days_and_touches_no_file()
    {
        var state = NewService().Get();

        Assert.NotNull(state);
        Assert.False(state.Enabled);
        Assert.Equal(7, state.KeepDays);
        Assert.Equal("/data/history.db", state.File);
        Assert.Empty(Directory.GetFileSystemEntries(_data));
    }

    [Fact]
    public void With_it_off_nothing_is_recorded_and_nothing_is_pruned()
    {
        var service = NewService();

        service.Record(Operation);
        service.Record(new HistoryCountReading(Now, "c1", 5, 2, 40));
        service.Prune();

        Assert.Equal(0, _store.Calls);
    }

    [Fact]
    public void Turned_on_it_records_and_the_setting_survives_a_restart()
    {
        NewService().Change(true, 30);

        var service = NewService();
        service.Record(Operation);
        service.Record(new HistoryCountReading(Now, "c1", 5, 2, 40));

        var state = service.Get();
        Assert.NotNull(state);
        Assert.True(state.Enabled);
        Assert.Equal(30, state.KeepDays);
        Assert.Equal(1, state.Operations);
        Assert.Equal(1, state.CountReadings);
    }

    [Fact]
    public void Turning_it_off_deletes_the_history()
    {
        var service = NewService();
        service.Change(true, 7);
        service.Record(Operation);

        var state = service.Change(false, 7);

        Assert.Equal(1, _store.Deletes);
        Assert.NotNull(state);
        Assert.False(state.Enabled);
        Assert.Equal(0, state.Operations);
    }

    [Fact]
    public void Delete_now_deletes_every_record_and_keeps_the_setting_on()
    {
        var service = NewService();
        service.Change(true, 7);
        service.Record(Operation);

        Assert.True(service.Delete());

        var state = service.Get();
        Assert.NotNull(state);
        Assert.True(state.Enabled);
        Assert.Equal(0, state.Operations);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(7)]
    [InlineData(30)]
    [InlineData(90)]
    public void A_prune_deletes_what_is_older_than_the_period_and_trims_to_the_ceiling(int days)
    {
        var service = NewService();
        service.Change(true, days);
        _store.Cutoffs.Clear();
        _store.Trims.Clear();

        service.Prune();

        Assert.Equal([_clock.GetUtcNow().AddDays(-days)], _store.Cutoffs);
        Assert.Equal([HistoryService.MaxBytes], _store.Trims);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(-7)]
    [InlineData(365)]
    public void A_period_that_is_not_offered_is_refused_and_changes_nothing(int days)
    {
        var service = NewService();

        Assert.Throws<ArgumentOutOfRangeException>(() => service.Change(true, days));

        Assert.False(service.Get()!.Enabled);
        Assert.False(File.Exists(Path.Combine(_data, HistoryService.SettingsFileName)));
    }

    [Fact]
    public void A_settings_file_that_cannot_be_read_or_names_another_period_is_the_default_off()
    {
        File.WriteAllText(Path.Combine(_data, HistoryService.SettingsFileName), "{ not json");
        Assert.False(NewService().Get()!.Enabled);

        File.WriteAllText(Path.Combine(_data, HistoryService.SettingsFileName), """{"Enabled":true,"KeepDays":400}""");
        var state = NewService().Get();
        Assert.False(state!.Enabled);
        Assert.Equal(7, state.KeepDays);
    }

    public static TheoryData<Exception> Failures => new()
    {
        new IOException("SENTINEL-PATH /home/someone/history.db is locked"),
        new UnauthorizedAccessException("SENTINEL"),
        new Microsoft.Data.Sqlite.SqliteException("SENTINEL database is locked", 5),
        new DllNotFoundException("SENTINEL e_sqlite3"),
    };

    [Theory]
    [MemberData(nameof(Failures))]
    public void A_store_that_fails_is_answered_as_a_failure_logged_by_its_type_only_and_never_thrown(Exception failure)
    {
        var service = NewService();
        service.Change(true, 7);
        _store.Failure = failure;

        Assert.Null(service.Get());
        Assert.False(service.Delete());
        service.Record(Operation);
        service.Record(new HistoryCountReading(Now, "c1", 5, 2, 40));
        service.Prune();

        Assert.Equal(5, _log.Lines.Count(line => line.StartsWith("Error", StringComparison.Ordinal) && line.Contains(failure.GetType().Name, StringComparison.Ordinal)));
        Assert.DoesNotContain(_log.Lines, line => line.Contains("SENTINEL", StringComparison.Ordinal));
    }

    [Fact]
    public void A_setting_that_cannot_be_saved_is_answered_as_a_failure_and_stays_as_it_was()
    {
        var service = NewService();
        Directory.CreateDirectory(Path.Combine(_data, HistoryService.SettingsFileName));

        Assert.Null(service.Change(true, 30));

        Assert.False(service.Get()!.Enabled);
    }
}

public class HistoryCleanupTests
{
    [Fact]
    public async Task It_prunes_when_it_starts_and_once_an_hour_and_a_prune_that_fails_does_not_end_it()
    {
        var store = new FakeHistoryStore();
        var clock = new MonitoringBackgroundServiceTests.ManualTimeProvider();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance, clock);
        service.Change(true, 7);
        store.Cutoffs.Clear();
        using var cleanup = new HistoryCleanupService(service, clock);

        await cleanup.StartAsync(CancellationToken.None);
        await WaitFor(() => store.Cutoffs.Count == 1 && clock.Created is not null);
        Assert.Equal(TimeSpan.FromHours(1), clock.Created!.Value.Period);

        clock.Advance(TimeSpan.FromMinutes(59));
        await Task.Delay(100);
        Assert.Single(store.Cutoffs);

        store.Failure = new Microsoft.Data.Sqlite.SqliteException("locked", 5);
        clock.Advance(TimeSpan.FromMinutes(1));
        await WaitFor(() => store.Calls >= 6);
        store.Failure = null;
        clock.Advance(TimeSpan.FromHours(1));
        await WaitFor(() => store.Cutoffs.Count == 2);

        Assert.Equal(clock.GetUtcNow().AddDays(-7), store.Cutoffs[^1]);
        await cleanup.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task With_the_setting_off_it_touches_nothing()
    {
        var store = new FakeHistoryStore();
        var clock = new MonitoringBackgroundServiceTests.ManualTimeProvider();
        var service = new HistoryService(Directory.CreateTempSubdirectory("sbx-history-").FullName, store, NullLogger<HistoryService>.Instance, clock);
        using var cleanup = new HistoryCleanupService(service, clock);

        await cleanup.StartAsync(CancellationToken.None);
        for (var i = 0; i < 200 && clock.Created is null; i++) await Task.Delay(10);
        clock.Advance(TimeSpan.FromHours(3));
        await Task.Delay(100);
        await cleanup.StopAsync(CancellationToken.None);

        Assert.Equal(0, store.Calls);
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++) await Task.Delay(10);
        Assert.True(condition(), "the cleanup did not run in two seconds");
    }
}

public class HistoryRouteTests
{
    private static HttpClient Keyed(WebApplicationFactory<Program> factory)
    {
        var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.TestApiSecret);
        return client;
    }

    private static async Task<JsonElement> Json(HttpResponseMessage response) =>
        JsonDocument.Parse(await response.Content.ReadAsStringAsync()).RootElement;

    [Theory]
    [InlineData("GET", "/api/history")]
    [InlineData("PUT", "/api/history/settings")]
    [InlineData("DELETE", "/api/history")]
    public async Task Each_route_answers_401_without_the_key_and_changes_nothing(string method, string path)
    {
        using var factory = new ApiFactory();
        using var client = factory.CreateClient();
        using var request = new HttpRequestMessage(new HttpMethod(method), path) { Content = JsonContent.Create(new { enabled = true, keepDays = 30 }) };

        using var response = await client.SendAsync(request);

        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.False(File.Exists(Path.Combine(factory.DataPath, HistoryService.SettingsFileName)));
    }

    [Fact]
    public async Task It_is_off_by_default_and_no_history_file_exists()
    {
        using var factory = new ApiFactory();
        using var client = Keyed(factory);

        using var response = await client.GetAsync("/api/history");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var state = await Json(response);
        Assert.False(state.GetProperty("enabled").GetBoolean());
        Assert.Equal(7, state.GetProperty("keepDays").GetInt32());
        Assert.Equal(Path.Combine(factory.DataPath, "history.db"), state.GetProperty("file").GetString());
        Assert.Equal(0, state.GetProperty("sizeBytes").GetInt64());
        Assert.Equal(JsonValueKind.Null, state.GetProperty("oldestRecord").ValueKind);
        Assert.Equal(0, state.GetProperty("operations").GetInt64());
        Assert.Equal(0, state.GetProperty("countReadings").GetInt64());
        Assert.False(File.Exists(Path.Combine(factory.DataPath, "history.db")));
    }

    [Fact]
    public async Task The_setting_is_stored_the_history_is_recorded_only_with_it_on_and_deleted_on_request_and_when_it_is_turned_off()
    {
        using var factory = new ApiFactory();
        using var client = Keyed(factory);
        var history = factory.Services.GetRequiredService<HistoryService>();
        var operation = new HistoryOperation(DateTimeOffset.UtcNow, "Local RabbitMQ", "resubmit", "orders", 12, 1, 0, 340);
        history.Record(operation);
        Assert.False(File.Exists(Path.Combine(factory.DataPath, "history.db")), "nothing is written until the user allows it");

        using var on = await client.PutAsJsonAsync("/api/history/settings", new { enabled = true, keepDays = 90 });
        Assert.Equal(HttpStatusCode.OK, on.StatusCode);
        Assert.True((await Json(on)).GetProperty("enabled").GetBoolean());
        history.Record(operation);
        using var read = await client.GetAsync("/api/history");
        var state = await Json(read);
        Assert.Equal(90, state.GetProperty("keepDays").GetInt32());
        Assert.Equal(1, state.GetProperty("operations").GetInt64());
        Assert.True(state.GetProperty("sizeBytes").GetInt64() > 0);

        using var deleted = await client.DeleteAsync("/api/history");
        Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
        using var afterDelete = await client.GetAsync("/api/history");
        var kept = await Json(afterDelete);
        Assert.True(kept.GetProperty("enabled").GetBoolean());
        Assert.Equal(0, kept.GetProperty("operations").GetInt64());

        history.Record(operation);
        using var off = await client.PutAsJsonAsync("/api/history/settings", new { enabled = false, keepDays = 90 });
        Assert.False((await Json(off)).GetProperty("enabled").GetBoolean());
        Assert.False(File.Exists(Path.Combine(factory.DataPath, "history.db")));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(2)]
    [InlineData(365)]
    public async Task A_period_that_is_not_offered_is_400_with_the_fixed_sentence(int days)
    {
        using var factory = new ApiFactory();
        using var client = Keyed(factory);

        using var response = await client.PutAsJsonAsync("/api/history/settings", new { enabled = true, keepDays = days });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("Keep the history for 1, 7, 30 or 90 days.", (await Json(response)).GetProperty("message").GetString());
        Assert.False(File.Exists(Path.Combine(factory.DataPath, HistoryService.SettingsFileName)));
    }

    [Fact]
    public async Task A_store_that_fails_answers_500_with_a_fixed_sentence_and_nothing_of_the_failure()
    {
        using var factory = new ApiFactory();
        var store = new FakeHistoryStore { Failure = new IOException("SENTINEL /home/someone/history.db") };
        using var failing = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IHistoryStore>(store)));
        using var client = Keyed(failing);

        using var read = await client.GetAsync("/api/history");
        using var delete = await client.DeleteAsync("/api/history");
        using var off = await client.PutAsJsonAsync("/api/history/settings", new { enabled = false, keepDays = 7 });

        var bodies = new StringBuilder();
        foreach (var (response, sentence) in new[] { (read, HistoryController.ReadFailed), (delete, HistoryController.DeleteFailed), (off, HistoryController.SaveFailed) })
        {
            Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
            var text = await response.Content.ReadAsStringAsync();
            bodies.Append(text);
            Assert.Equal(sentence, JsonDocument.Parse(text).RootElement.GetProperty("message").GetString());
        }
        Assert.DoesNotContain("SENTINEL", bodies.ToString(), StringComparison.Ordinal);
        Assert.Equal("Could not read the Monitoring history.", HistoryController.ReadFailed);
        Assert.Equal("Could not delete the Monitoring history.", HistoryController.DeleteFailed);
        Assert.Equal("Could not save the Monitoring history setting.", HistoryController.SaveFailed);
    }

    [Fact]
    public async Task Clear_all_data_deletes_the_history_too()
    {
        using var factory = new ApiFactory();
        using var client = Keyed(factory);
        using var on = await client.PutAsJsonAsync("/api/history/settings", new { enabled = true, keepDays = 7 });
        factory.Services.GetRequiredService<HistoryService>().Record(new HistoryOperation(DateTimeOffset.UtcNow, "Local RabbitMQ", "resubmit", "orders", 12, 1, 0, 340));
        Assert.True(File.Exists(Path.Combine(factory.DataPath, "history.db")));

        using var cleared = await client.DeleteAsync("/api/connections/clear-all");

        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        Assert.True((await Json(cleared)).GetProperty("historyDeleted").GetBoolean());
        Assert.False(File.Exists(Path.Combine(factory.DataPath, "history.db")));
    }

    [Fact]
    public async Task Clear_all_data_still_clears_the_connections_when_the_history_cannot_be_deleted_and_says_so()
    {
        using var factory = new ApiFactory();
        var store = new FakeHistoryStore { Failure = new IOException("locked") };
        using var failing = factory.WithWebHostBuilder(b => b.ConfigureTestServices(s => s.AddSingleton<IHistoryStore>(store)));
        using var client = Keyed(failing);

        using var cleared = await client.DeleteAsync("/api/connections/clear-all");

        Assert.Equal(HttpStatusCode.OK, cleared.StatusCode);
        var body = await Json(cleared);
        Assert.False(body.GetProperty("historyDeleted").GetBoolean());
        Assert.EndsWith("The Monitoring history could not be deleted.", body.GetProperty("message").GetString(), StringComparison.Ordinal);
        Assert.Equal(0, body.GetProperty("connectionsDeleted").GetInt32());
    }
}
