using Microsoft.Data.Sqlite;

namespace ServiceBusExplorer.Api.History;

/// <summary>
/// One operation this app ran on a broker. It carries names and numbers, never anything of a message.
/// <paramref name="Count"/> is null when the broker did not say how many, as after a purge.
/// </summary>
public sealed record HistoryOperation(DateTimeOffset At, string Connection, string Kind, string Entity, int? Count, int LeftBehind, int PossibleDuplicates, long DurationMs);

/// <summary>
/// One reading of the totals of a connected broker: what waits, and what it acknowledged since the reading before,
/// counted queue by queue; null when the broker does not count it or no reading came before.
/// </summary>
public sealed record HistoryCountReading(DateTimeOffset At, string Connection, long Active, long DeadLetter, long? Acknowledged);

/// <summary>What the operations of one kind that ran in one clock hour did.</summary>
public sealed record HistoryHourTotal(DateTimeOffset Hour, string Kind, long Count, long LeftBehind);

/// <summary>One hour: what the broker acknowledged in it, null when no two readings tell, and what this app resubmitted, deleted and moved in it.</summary>
public sealed record HistoryHour(DateTimeOffset Start, long? Broker, long App);

/// <summary>What the history holds: the size of its file, its oldest record and how many records of each kind.</summary>
public sealed record HistoryStats(long SizeBytes, DateTimeOffset? OldestRecord, long Operations, long CountReadings);

/// <summary>What the operations of one kind did: how many messages, and how many were left behind.</summary>
public sealed record HistoryTotal(string Kind, long Count, long LeftBehind);

/// <summary>The Monitoring history on disk. Every member may throw when the file cannot be read or written.</summary>
public interface IHistoryStore
{
    /// <summary>The full path of the file, whether or not it exists.</summary>
    string FilePath { get; }

    /// <summary>
    /// Adds an operation, creating the file when it is absent. A call of the same connection, kind and entity as the
    /// newest such row, starting within <see cref="HistoryService.SameRun"/> of its end, is added to that row.
    /// </summary>
    void Append(HistoryOperation operation);

    /// <summary>Adds a count reading, creating the file when it is absent.</summary>
    void Append(HistoryCountReading reading);

    /// <summary>Deletes every record older than <paramref name="cutoff"/>; creates nothing.</summary>
    void DeleteOlderThan(DateTimeOffset cutoff);

    /// <summary>Deletes the oldest records until the file is at most <paramref name="maxBytes"/>.</summary>
    void Trim(long maxBytes);

    /// <summary>Deletes the file.</summary>
    void DeleteAll();

    /// <summary>What the file holds; zeros when it is absent.</summary>
    HistoryStats Stats();

    /// <summary>The count readings taken at <paramref name="since"/> or later, oldest first; none when the file is absent.</summary>
    IReadOnlyList<HistoryCountReading> ReadingsSince(DateTimeOffset since);

    /// <summary>What each kind of operation did in each clock hour from the hour of <paramref name="since"/> on; none when the file is absent.</summary>
    IReadOnlyList<HistoryHourTotal> HourTotals(DateTimeOffset since);

    /// <summary>The operations written last, newest first, at most <paramref name="limit"/>; none when the file is absent.</summary>
    IReadOnlyList<HistoryOperation> LatestOperations(int limit);
}

/// <summary>The history in one SQLite file, <c>history.db</c> in the data path, opened for each call and closed after it.</summary>
public sealed class SqliteHistoryStore(string dataPath) : IHistoryStore
{
    /// <summary>The name of the file in the data path.</summary>
    public const string FileName = "history.db";

    private const string Schema = """
        CREATE TABLE IF NOT EXISTS operations (at INTEGER NOT NULL, connection TEXT NOT NULL, kind TEXT NOT NULL, entity TEXT NOT NULL, count INTEGER, left_behind INTEGER NOT NULL, possible_duplicates INTEGER NOT NULL, duration_ms INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS operations_at ON operations (at);
        CREATE INDEX IF NOT EXISTS operations_run ON operations (connection, kind, entity, at);
        CREATE TABLE IF NOT EXISTS count_readings (at INTEGER NOT NULL, connection TEXT NOT NULL, active INTEGER NOT NULL, dead_letter INTEGER NOT NULL, acknowledged INTEGER, queues INTEGER NOT NULL);
        CREATE INDEX IF NOT EXISTS count_readings_at ON count_readings (at);
        CREATE TABLE IF NOT EXISTS operation_hours (at INTEGER NOT NULL, kind TEXT NOT NULL, count INTEGER NOT NULL, left_behind INTEGER NOT NULL, PRIMARY KEY (at, kind));
        """;

    private const long HourMs = 3_600_000;
    private const int Version = 2;
    private static readonly string[] Tables = ["operations", "count_readings", "operation_hours"];
    private readonly Lock _lock = new();

    /// <inheritdoc />
    public string FilePath { get; } = Path.Combine(dataPath, FileName);

    /// <inheritdoc />
    public void Append(HistoryOperation operation)
    {
        (string, object)[] values =
        [
            ("$at", operation.At.ToUnixTimeMilliseconds()), ("$connection", operation.Connection), ("$kind", operation.Kind),
            ("$entity", operation.Entity), ("$count", (object?)operation.Count ?? DBNull.Value), ("$left", operation.LeftBehind),
            ("$duplicates", operation.PossibleDuplicates), ("$duration", operation.DurationMs),
        ];
        var joined = Run(
            """
            UPDATE operations SET count = count + $count, left_behind = left_behind + $left, possible_duplicates = possible_duplicates + $duplicates,
                at = MIN(at, $at), duration_ms = MAX(at + duration_ms, $at + $duration) - MIN(at, $at)
            WHERE rowid = (SELECT rowid FROM operations WHERE connection = $connection AND kind = $kind AND entity = $entity ORDER BY at DESC, rowid DESC LIMIT 1)
                AND $at - (at + duration_ms) <= $window
            """,
            [.. values, ("$window", (long)HistoryService.SameRun.TotalMilliseconds)]);
        if (joined == 0)
            Run("INSERT INTO operations VALUES ($at, $connection, $kind, $entity, $count, $left, $duplicates, $duration)", values);
        Run(
            """
            INSERT INTO operation_hours VALUES ($hour, $kind, $count, $left)
            ON CONFLICT (at, kind) DO UPDATE SET count = count + excluded.count, left_behind = left_behind + excluded.left_behind
            """,
            ("$hour", operation.At.ToUnixTimeMilliseconds() / HourMs * HourMs), ("$kind", operation.Kind), ("$count", (long)(operation.Count ?? 0)), ("$left", (long)operation.LeftBehind));
    }

    /// <inheritdoc />
    public void Append(HistoryCountReading reading) => Run(
        "INSERT INTO count_readings VALUES ($at, $connection, $active, $dead, $acknowledged, 0)",
        ("$at", reading.At.ToUnixTimeMilliseconds()), ("$connection", reading.Connection), ("$active", reading.Active),
        ("$dead", reading.DeadLetter), ("$acknowledged", (object?)reading.Acknowledged ?? DBNull.Value));

    /// <inheritdoc />
    public void DeleteOlderThan(DateTimeOffset cutoff)
    {
        if (!File.Exists(FilePath)) return;
        foreach (var table in Tables)
            Run($"DELETE FROM {table} WHERE at < $cutoff", ("$cutoff", cutoff.ToUnixTimeMilliseconds()));
    }

    /// <inheritdoc />
    public void Trim(long maxBytes)
    {
        // ponytail: a quarter of the rows per pass and a VACUUM each time; delete by measured row size if a pass ever takes long.
        for (var pass = 0; pass < 16 && File.Exists(FilePath) && new FileInfo(FilePath).Length > maxBytes; pass++)
        {
            foreach (var table in Tables)
                Run($"DELETE FROM {table} WHERE rowid IN (SELECT rowid FROM {table} ORDER BY at LIMIT (SELECT (COUNT(*) + 3) / 4 FROM {table}))");
            Run("VACUUM");
        }
    }

    /// <inheritdoc />
    public void DeleteAll()
    {
        lock (_lock) File.Delete(FilePath);
    }

    /// <inheritdoc />
    public HistoryStats Stats()
    {
        if (!File.Exists(FilePath)) return new HistoryStats(0, null, 0, 0);
        lock (_lock)
        {
            using var connection = Open();
            long Scalar(string sql)
            {
                using var command = connection.CreateCommand();
                command.CommandText = sql;
                return command.ExecuteScalar() is long value ? value : -1;
            }

            var oldest = Math.Min(
                Scalar("SELECT COALESCE(MIN(at), 9223372036854775807) FROM operations"),
                Scalar("SELECT COALESCE(MIN(at), 9223372036854775807) FROM count_readings"));
            return new HistoryStats(
                new FileInfo(FilePath).Length,
                oldest == long.MaxValue ? null : DateTimeOffset.FromUnixTimeMilliseconds(oldest),
                Scalar("SELECT COUNT(*) FROM operations"),
                Scalar("SELECT COUNT(*) FROM count_readings"));
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HistoryCountReading> ReadingsSince(DateTimeOffset since)
    {
        if (!File.Exists(FilePath)) return [];
        lock (_lock)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT at, connection, active, dead_letter, acknowledged FROM count_readings WHERE at >= $since ORDER BY at, rowid";
            command.Parameters.AddWithValue("$since", since.ToUnixTimeMilliseconds());
            using var reader = command.ExecuteReader();
            var readings = new List<HistoryCountReading>();
            while (reader.Read())
            {
                readings.Add(new HistoryCountReading(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3),
                    reader.IsDBNull(4) ? null : reader.GetInt64(4)));
            }
            return readings;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HistoryOperation> LatestOperations(int limit) =>
        Operations("ORDER BY at DESC, rowid DESC LIMIT $limit", ("$limit", limit));

    private List<HistoryOperation> Operations(string clause, (string Name, object Value) parameter)
    {
        if (!File.Exists(FilePath)) return [];
        lock (_lock)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = $"SELECT at, connection, kind, entity, count, left_behind, possible_duplicates, duration_ms FROM operations {clause}";
            command.Parameters.AddWithValue(parameter.Name, parameter.Value);
            using var reader = command.ExecuteReader();
            var operations = new List<HistoryOperation>();
            while (reader.Read())
            {
                operations.Add(new HistoryOperation(
                    DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)), reader.GetString(1), reader.GetString(2), reader.GetString(3),
                    reader.IsDBNull(4) ? null : reader.GetInt32(4), reader.GetInt32(5), reader.GetInt32(6), reader.GetInt64(7)));
            }
            return operations;
        }
    }

    /// <inheritdoc />
    public IReadOnlyList<HistoryHourTotal> HourTotals(DateTimeOffset since)
    {
        if (!File.Exists(FilePath)) return [];
        lock (_lock)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT at, kind, count, left_behind FROM operation_hours WHERE at >= $since ORDER BY at";
            command.Parameters.AddWithValue("$since", since.ToUnixTimeMilliseconds() / HourMs * HourMs);
            using var reader = command.ExecuteReader();
            var totals = new List<HistoryHourTotal>();
            while (reader.Read())
                totals.Add(new HistoryHourTotal(DateTimeOffset.FromUnixTimeMilliseconds(reader.GetInt64(0)), reader.GetString(1), reader.GetInt64(2), reader.GetInt64(3)));
            return totals;
        }
    }

    private int Run(string sql, params (string Name, object Value)[] parameters)
    {
        lock (_lock)
        {
            using var connection = Open();
            using var command = connection.CreateCommand();
            command.CommandText = sql;
            foreach (var (name, value) in parameters) command.Parameters.AddWithValue(name, value);
            return command.ExecuteNonQuery();
        }
    }

    private SqliteConnection Open()
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder { DataSource = FilePath, Pooling = false }.ToString());
        try
        {
            connection.Open();
            using var schema = connection.CreateCommand();
            schema.CommandText = Schema;
            schema.ExecuteNonQuery();
            schema.CommandText = "PRAGMA user_version";
            if (schema.ExecuteScalar() is long version && version < Version)
            {
                schema.CommandText = $"""
                    DELETE FROM count_readings;
                    INSERT OR IGNORE INTO operation_hours SELECT at / {HourMs} * {HourMs}, kind, SUM(COALESCE(count, 0)), SUM(left_behind) FROM operations GROUP BY 1, 2;
                    PRAGMA user_version = {Version};
                    """;
                schema.ExecuteNonQuery();
            }

            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}
