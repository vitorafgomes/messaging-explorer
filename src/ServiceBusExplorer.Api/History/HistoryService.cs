using System.Text.Json;

namespace ServiceBusExplorer.Api.History;

/// <summary>What the user chose for the Monitoring history, kept in <c>history.json</c> in the data path. It holds no secret.</summary>
public sealed class HistorySettings
{
    /// <summary>Whether a history is kept; false until the user turns it on.</summary>
    public bool Enabled { get; set; }

    /// <summary>How many days a record is kept: one of <see cref="HistoryService.Periods"/>.</summary>
    public int KeepDays { get; set; } = HistoryService.DefaultKeepDays;
}

/// <summary>The setting and what the file holds, as the web app reads them.</summary>
public sealed record HistoryState(bool Enabled, int KeepDays, string File, long SizeBytes, DateTimeOffset? OldestRecord, long Operations, long CountReadings);

/// <summary>
/// The Monitoring history: the setting, off until the user turns it on, and the records behind it. With the setting
/// off nothing is recorded. Any failure of the store or of the file is logged by its type and answered as null or false, never thrown.
/// </summary>
public sealed class HistoryService
{
    /// <summary>The name of the settings file in the data path.</summary>
    public const string SettingsFileName = "history.json";

    /// <summary>The period of a setting never changed.</summary>
    public const int DefaultKeepDays = 7;

    /// <summary>The size the file is trimmed to, oldest records first, when a period would outgrow it.</summary>
    public const long MaxBytes = 200L * 1024 * 1024;

    /// <summary>How many operations <see cref="Operations"/> answers, newest first.</summary>
    public const int MaxOperations = 100;

    /// <summary>Calls of one kind on one entity that start within this time of the last one's end read as one operation.</summary>
    public static readonly TimeSpan SameRun = TimeSpan.FromMinutes(1);

    private static readonly TimeSpan Day = TimeSpan.FromHours(25);

    /// <summary>The periods a record can be kept for, in days.</summary>
    public static readonly IReadOnlyList<int> Periods = [1, 7, 30, 90];

    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly Lock _lock = new();
    private readonly string _settingsFile;
    private readonly IHistoryStore _store;
    private readonly ILogger _logger;
    private readonly TimeProvider _time;
    private readonly List<HistoryOperation> _session = [];
    private readonly Queue<HistoryCountReading> _sessionReadings = new();
    private readonly Dictionary<(DateTimeOffset Hour, string Kind), (long Count, long LeftBehind)> _sessionHours = [];
    private HistorySettings _settings;

    public HistoryService(string dataPath, IHistoryStore store, ILogger<HistoryService> logger, TimeProvider? time = null)
    {
        _settingsFile = Path.Combine(dataPath, SettingsFileName);
        _store = store;
        _logger = logger;
        _time = time ?? TimeProvider.System;
        _settings = Load();
    }

    /// <summary>Whether a history is kept on disk.</summary>
    public bool Enabled
    {
        get { lock (_lock) return _settings.Enabled; }
    }

    /// <summary>The setting and what the file holds; null when the file could not be read.</summary>
    public HistoryState? Get()
    {
        lock (_lock)
        {
            return Try("read", () =>
            {
                var stats = _store.Stats();
                return new HistoryState(_settings.Enabled, _settings.KeepDays, _store.FilePath, stats.SizeBytes, stats.OldestRecord, stats.Operations, stats.CountReadings);
            });
        }
    }

    /// <summary>
    /// Stores the setting and answers the new state; null when it could not be stored. Turning it off deletes the
    /// history. A period outside <see cref="Periods"/> is refused.
    /// </summary>
    public HistoryState? Change(bool enabled, int keepDays)
    {
        if (!Periods.Contains(keepDays)) throw new ArgumentOutOfRangeException(nameof(keepDays));
        lock (_lock)
        {
            var saved = Try("save", () =>
            {
                if (!enabled)
                {
                    _store.DeleteAll();
                    Forget();
                }

                var settings = new HistorySettings { Enabled = enabled, KeepDays = keepDays };
                File.WriteAllText(_settingsFile, JsonSerializer.Serialize(settings, JsonOptions));
                return _settings = settings;
            });
            if (saved is null) return null;
        }

        Prune();
        return Get();
    }

    /// <summary>Deletes every record, the ones of this session included, and keeps the setting; false when the file could not be deleted.</summary>
    public bool Delete()
    {
        lock (_lock) return Try("delete", () => { _store.DeleteAll(); Forget(); return this; }) is not null;
    }

    /// <summary>Deletes what is older than the period, then trims the file to <see cref="MaxBytes"/>; nothing with the setting off.</summary>
    public void Prune()
    {
        lock (_lock)
        {
            if (!_settings.Enabled) return;
            Try("prune", () =>
            {
                _store.DeleteOlderThan(_time.GetUtcNow().AddDays(-_settings.KeepDays));
                _store.Trim(MaxBytes);
                return this;
            });
        }
    }

    /// <summary>
    /// Keeps an operation for this session, and writes it to the file when the setting is on; a failure is logged and
    /// nothing reaches the caller. A call of the same connection, kind and entity as the newest such operation,
    /// starting within <see cref="SameRun"/> of its end, is added to that operation: a run of many calls is one.
    /// </summary>
    public void Record(HistoryOperation operation)
    {
        lock (_lock)
        {
            var index = _session.FindLastIndex(run => (run.Connection, run.Kind, run.Entity) == (operation.Connection, operation.Kind, operation.Entity));
            if (index >= 0 && operation.At - _session[index].At.AddMilliseconds(_session[index].DurationMs) <= SameRun)
            {
                var run = _session[index];
                var start = operation.At < run.At ? operation.At : run.At;
                var end = Max(run.At.AddMilliseconds(run.DurationMs), operation.At.AddMilliseconds(operation.DurationMs));
                _session[index] = run with
                {
                    At = start,
                    Count = run.Count + operation.Count,
                    LeftBehind = run.LeftBehind + operation.LeftBehind,
                    PossibleDuplicates = run.PossibleDuplicates + operation.PossibleDuplicates,
                    DurationMs = (long)(end - start).TotalMilliseconds,
                };
            }
            else
            {
                _session.Add(operation);
                if (_session.Count > MaxOperations) _session.RemoveAt(0);
            }

            var hour = (HourOf(operation.At), operation.Kind);
            var total = _sessionHours.GetValueOrDefault(hour);
            _sessionHours[hour] = (total.Count + (operation.Count ?? 0), total.LeftBehind + operation.LeftBehind);
            foreach (var old in _sessionHours.Keys.Where(key => key.Hour < operation.At - Day).ToList()) _sessionHours.Remove(old);

            if (_settings.Enabled) Try("record", () => { _store.Append(operation); return this; });
        }
    }

    /// <summary>
    /// The newest operations, newest first, at most <see cref="MaxOperations"/>: from the file when the setting is on,
    /// from this session when it is off. Null when the file could not be read.
    /// </summary>
    public IReadOnlyList<HistoryOperation>? Operations()
    {
        lock (_lock)
        {
            return _settings.Enabled
                ? Try("read", () => _store.LatestOperations(MaxOperations))
                : [.. _session.OrderByDescending(run => run.At)];
        }
    }

    /// <summary>
    /// What each kind of operation did from the clock hour of <paramref name="since"/> on, counted call by call in the
    /// hour each call ran: from the file when the setting is on, from this session when it is off. An operation that
    /// was not counted adds no message. Null when the file could not be read.
    /// </summary>
    public IReadOnlyList<HistoryTotal>? Totals(DateTimeOffset since) =>
        HourTotals(HourOf(since)) is { } hours
            ? [.. hours.GroupBy(hour => hour.Kind).Select(kind => new HistoryTotal(kind.Key, kind.Sum(hour => hour.Count), kind.Sum(hour => hour.LeftBehind)))]
            : null;

    private IReadOnlyList<HistoryHourTotal>? HourTotals(DateTimeOffset since)
    {
        lock (_lock)
        {
            return _settings.Enabled
                ? Try("read", () => _store.HourTotals(since))
                : [.. _sessionHours.Where(hour => hour.Key.Hour >= since).Select(hour => new HistoryHourTotal(hour.Key.Hour, hour.Key.Kind, hour.Value.Count, hour.Value.LeftBehind))];
        }
    }

    private static DateTimeOffset HourOf(DateTimeOffset at) => new(at.UtcTicks - at.UtcTicks % TimeSpan.TicksPerHour, TimeSpan.Zero);

    private static DateTimeOffset Max(DateTimeOffset a, DateTimeOffset b) => a > b ? a : b;

    private void Forget()
    {
        _session.Clear();
        _sessionReadings.Clear();
        _sessionHours.Clear();
    }

    /// <summary>
    /// Keeps a count reading for this session, for a day, and writes it to the file when the setting is on; a failure
    /// is logged and nothing reaches the caller.
    /// </summary>
    public void Record(HistoryCountReading reading)
    {
        lock (_lock)
        {
            _sessionReadings.Enqueue(reading);
            while (_sessionReadings.Peek().At < reading.At - Day) _sessionReadings.Dequeue();
            if (_settings.Enabled) Try("record", () => { _store.Append(reading); return this; });
        }
    }

    /// <summary>How many count readings this session holds in memory.</summary>
    internal int SessionReadings
    {
        get { lock (_lock) return _sessionReadings.Count; }
    }

    /// <summary>
    /// The 24 hours that end with the hour of <paramref name="now"/>, oldest first: in each, what the broker of
    /// <paramref name="connection"/> acknowledged, the sum of what its readings counted since the one before, null in
    /// an hour with no such reading; and what this app resubmitted, deleted and moved on any connection, each call in
    /// the hour it ran. From the file when the setting is on, from this session when it is off. Null when the file
    /// could not be read.
    /// </summary>
    public IReadOnlyList<HistoryHour>? Hours(DateTimeOffset now, string connection)
    {
        var first = HourOf(now).AddHours(-23);
        IReadOnlyList<HistoryCountReading>? readings;
        lock (_lock)
        {
            readings = _settings.Enabled ? Try("read", () => _store.ReadingsSince(first)) : [.. _sessionReadings];
        }

        if (readings is null || HourTotals(first) is not { } operations) return null;

        var broker = new long?[24];
        var app = new long[24];
        int? Hour(DateTimeOffset at) => at >= first && at < first.AddHours(24) ? (int)(at - first).TotalHours : null;

        foreach (var reading in readings.Where(r => r.Connection == connection && r.Acknowledged is not null))
        {
            if (Hour(reading.At) is { } hour) broker[hour] = (broker[hour] ?? 0) + reading.Acknowledged!.Value;
        }

        foreach (var total in operations.Where(o => o.Kind is "resubmit" or "auto resubmit" or "delete" or "move"))
        {
            if (Hour(total.Hour) is { } hour) app[hour] += total.Count;
        }

        return [.. Enumerable.Range(0, 24).Select(i => new HistoryHour(first.AddHours(i), broker[i], app[i]))];
    }

    private T? Try<T>(string action, Func<T> run) where T : class
    {
        try
        {
            return run();
        }
        catch (Exception ex)
        {
            _logger.LogError("Monitoring history {Action} failed: {ExceptionType}", action, ex.GetType().Name);
            return null;
        }
    }

    private HistorySettings Load()
    {
        try
        {
            var settings = File.Exists(_settingsFile) ? JsonSerializer.Deserialize<HistorySettings>(File.ReadAllText(_settingsFile)) : null;
            return settings is not null && Periods.Contains(settings.KeepDays) ? settings : new HistorySettings();
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning("Monitoring history setting could not be read: {ExceptionType}", ex.GetType().Name);
            return new HistorySettings();
        }
    }
}

/// <summary>Prunes the history when the API starts and once an hour while it runs.</summary>
public sealed class HistoryCleanupService(HistoryService history, TimeProvider? time = null) : BackgroundService
{
    /// <summary>The time between two prunes.</summary>
    public static readonly TimeSpan Period = TimeSpan.FromHours(1);

    /// <inheritdoc />
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Period, time ?? TimeProvider.System);
        do
        {
            history.Prune();
        }
        while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}
