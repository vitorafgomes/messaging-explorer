using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using ServiceBusExplorer.Core.Models;
using ServiceBusExplorer.Core.Services;

namespace ServiceBusExplorer.Api.LocalBrokers;

/// <summary>How long each command may take; the defaults are the ones the app runs with.</summary>
/// <param name="Pull">The download of the images.</param>
/// <param name="Create">The creation of the containers, stopped.</param>
/// <param name="Start">The start, until the broker answers on its port.</param>
/// <param name="Stop">A stop the user asked for, and a remove.</param>
/// <param name="State">The reading of the state with <c>ps</c>.</param>
/// <param name="ProbeInterval">The pause between two probes of a starting broker.</param>
public sealed record LocalBrokerLimits(TimeSpan Pull, TimeSpan Create, TimeSpan Start, TimeSpan Stop, TimeSpan State, TimeSpan ProbeInterval)
{
    /// <summary>Ten minutes to download, two to create, two to start and answer, one to stop, five seconds to read the state.</summary>
    public static LocalBrokerLimits Default { get; } = new(
        TimeSpan.FromMinutes(10), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(2), TimeSpan.FromMinutes(1), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(2));
}

/// <summary>
/// Adds, starts, stops and removes the two local test brokers through <c>docker compose</c>, one operation per broker
/// at a time, and adds a connection for each one added. Nothing is asked of Docker until a broker is added. Every
/// argument of a command is a constant or a path under <c>&lt;dataPath&gt;/local-brokers/</c>; a failure is one of a
/// closed set with a fixed sentence, and the output of a command reaches the log only as a line count.
/// </summary>
public sealed class LocalBrokerService : IDisposable
{
    /// <summary>How long the stop at shutdown may take, for both brokers together.</summary>
    public static readonly TimeSpan ShutdownLimit = TimeSpan.FromSeconds(10);

    /// <summary>The seconds compose gives each container to stop before it kills it, so a stop fits <see cref="ShutdownLimit"/>.</summary>
    internal const string StopTimeoutSeconds = "2";

    internal const string Busy = "This local broker is busy with another operation. Wait until it finishes and try again.";
    internal const string NotAdded = "This local broker is not added. Add it first.";
    internal const string LicenseNotAccepted = "The license of the Azure Service Bus emulator is not accepted. Accept it in Settings to add or start the emulator.";

    private const string PasswordAlphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789";

    private readonly LocalBrokerFiles _files;
    private readonly ILocalBrokerCommandRunner _runner;
    private readonly IConnectionManager _connections;
    private readonly IConnectionGroupManager _groups;
    private readonly ILogger<LocalBrokerService> _logger;
    private readonly LocalBrokerLimits _limits;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Lock _lock = new();
    private readonly Dictionary<string, BrokerStatus> _status = LocalBrokerDefinition.All.ToDictionary(b => b.Id, _ => new BrokerStatus());
    private readonly LocalBrokerSettings _settings;
    private LocalDockerState _docker = LocalDockerState.NotAsked;

    private enum Operation
    {
        Adding,
        Starting,
        Stopping,
        Removing,
    }

    private sealed class BrokerStatus
    {
        public Operation? Busy;
        public Task Running = Task.CompletedTask;
        public LocalBrokerFailure? Failure;
        public DateTimeOffset? Since;
        public bool KnownRunning;
    }

    /// <summary>Reads which brokers were added from <paramref name="dataPath"/>; runs no command.</summary>
    public LocalBrokerService(
        string dataPath,
        ILocalBrokerCommandRunner runner,
        IConnectionManager connections,
        IConnectionGroupManager groups,
        ILogger<LocalBrokerService> logger,
        LocalBrokerLimits? limits = null)
    {
        _files = new LocalBrokerFiles(dataPath);
        _runner = runner;
        _connections = connections;
        _groups = groups;
        _logger = logger;
        _limits = limits ?? LocalBrokerLimits.Default;
        _settings = _files.ReadSettings(logger);
    }

    /// <summary>
    /// Docker's state and each broker's. While no broker is added this runs no command; otherwise it reads each added
    /// broker that no operation holds with <c>ps</c>.
    /// </summary>
    public async Task<LocalBrokersView> GetAsync(CancellationToken cancellationToken)
    {
        var views = new List<LocalBrokerView>();
        foreach (var broker in LocalBrokerDefinition.All)
            views.Add(await ViewAsync(broker, cancellationToken));
        lock (_lock)
        {
            return new LocalBrokersView(LocalBrokerView.Camel(_docker), views);
        }
    }

    /// <summary>
    /// Begins the add of <paramref name="broker"/>: 202, then the download and the creation of its containers,
    /// stopped, in the background. 409 while another operation holds it, and for the emulator while its license is
    /// neither stored nor accepted by <paramref name="licenseAccepted"/>, which stores it with the date.
    /// </summary>
    internal LocalBrokerAnswer BeginAdd(LocalBrokerDefinition broker, bool licenseAccepted)
    {
        lock (_lock)
        {
            var status = _status[broker.Id];
            if (status.Busy is not null) return new(StatusCodes.Status409Conflict, Busy);
            if (broker.NeedsLicense && _settings.LicenseAcceptedAt is null)
            {
                if (!licenseAccepted) return new(StatusCodes.Status409Conflict, LicenseNotAccepted);
                _settings.LicenseAcceptedAt = DateTimeOffset.UtcNow;
                try
                {
                    _files.SaveSettings(_settings);
                }
                catch
                {
                    _settings.LicenseAcceptedAt = null;
                    throw;
                }
            }

            status.Busy = Operation.Adding;
            status.Failure = null;
            status.Running = Task.Run(() => InBackgroundAsync(broker, AddAsync));
        }

        return new(StatusCodes.Status202Accepted);
    }

    /// <summary>
    /// Begins the start of <paramref name="broker"/>: 202, then <c>start</c> and the wait until it answers on its port,
    /// in the background. 409 while another operation holds it, when it is not added, and for the emulator without the
    /// stored acceptance of its license.
    /// </summary>
    internal LocalBrokerAnswer BeginStart(LocalBrokerDefinition broker)
    {
        lock (_lock)
        {
            var status = _status[broker.Id];
            if (status.Busy is not null) return new(StatusCodes.Status409Conflict, Busy);
            if (!_settings.Added.Contains(broker.Id)) return new(StatusCodes.Status409Conflict, NotAdded);
            if (broker.NeedsLicense && _settings.LicenseAcceptedAt is null) return new(StatusCodes.Status409Conflict, LicenseNotAccepted);

            status.Busy = Operation.Starting;
            status.Failure = null;
            status.Running = Task.Run(() => InBackgroundAsync(broker, StartAsync));
        }

        return new(StatusCodes.Status202Accepted);
    }

    /// <summary>Stops <paramref name="broker"/>: 204, 409 while busy or not added, 502 with the fixed sentence when the stop failed.</summary>
    internal async Task<LocalBrokerAnswer> StopAsync(LocalBrokerDefinition broker, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var status = _status[broker.Id];
            if (status.Busy is not null) return new(StatusCodes.Status409Conflict, Busy);
            if (!_settings.Added.Contains(broker.Id)) return new(StatusCodes.Status409Conflict, NotAdded);
            status.Busy = Operation.Stopping;
            status.Failure = null;
        }

        try
        {
            var result = await RunAsync(broker, ["stop", "--timeout", StopTimeoutSeconds], _limits.Stop, cancellationToken);
            if (!result.Succeeded) return Failed(broker, LocalBrokerFailure.Classify(result, broker, isPull: false));
            lock (_lock)
            {
                _status[broker.Id].KnownRunning = false;
                _status[broker.Id].Since = null;
            }

            return new(StatusCodes.Status204NoContent);
        }
        finally
        {
            Release(broker);
        }
    }

    /// <summary>
    /// Removes the containers and the volumes of <paramref name="broker"/> with <c>down -v</c>: 204, 409 while busy,
    /// 502 with the fixed sentence when it failed. The stored connection and the other broker stay.
    /// </summary>
    internal async Task<LocalBrokerAnswer> RemoveAsync(LocalBrokerDefinition broker, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            var status = _status[broker.Id];
            if (status.Busy is not null) return new(StatusCodes.Status409Conflict, Busy);
            status.Busy = Operation.Removing;
            status.Failure = null;
        }

        try
        {
            var result = await RunAsync(broker, ["down", "-v"], _limits.Stop, cancellationToken);
            if (!result.Succeeded) return Failed(broker, LocalBrokerFailure.Classify(result, broker, isPull: false));
            lock (_lock)
            {
                _status[broker.Id].KnownRunning = false;
                _status[broker.Id].Since = null;
                _settings.Added.Remove(broker.Id);
                try
                {
                    _files.SaveSettings(_settings);
                }
                catch
                {
                    _settings.Added.Add(broker.Id);
                    throw;
                }
            }

            return new(StatusCodes.Status204NoContent);
        }
        finally
        {
            Release(broker);
        }
    }

    /// <summary>
    /// At shutdown: cancels an add or a start under way, then stops the brokers this process knows run or was starting,
    /// within <paramref name="limit"/> for all of them; no command at all when none runs.
    /// </summary>
    internal async Task StopRunningAsync(TimeSpan limit)
    {
        await _stopping.CancelAsync();
        LocalBrokerDefinition[] running;
        lock (_lock)
        {
            running = LocalBrokerDefinition.All
                .Where(b => _status[b.Id].KnownRunning || _status[b.Id].Busy == Operation.Starting)
                .ToArray();
        }

        if (running.Length == 0) return;
        try
        {
            await Task.WhenAll(running.Select(b => RunAsync(b, ["stop", "--timeout", StopTimeoutSeconds], limit, CancellationToken.None))).WaitAsync(limit);
        }
        catch (Exception ex)
        {
            _logger.LogWarning("The local brokers were not all stopped at shutdown ({ExceptionType})", ex.GetType().Name);
        }
    }

    /// <summary>The hook of <c>ApplicationStopping</c>: <see cref="StopRunningAsync"/> within <see cref="ShutdownLimit"/>.</summary>
    public void StopOnShutdown() => StopRunningAsync(ShutdownLimit).GetAwaiter().GetResult();

    /// <summary>The add or start under way for <paramref name="broker"/>, finished when none is.</summary>
    internal Task Pending(LocalBrokerDefinition broker)
    {
        lock (_lock) { return _status[broker.Id].Running; }
    }

    /// <inheritdoc />
    public void Dispose()
    {
        _stopping.Cancel();
        _stopping.Dispose();
    }

    private async Task<LocalBrokerView> ViewAsync(LocalBrokerDefinition broker, CancellationToken cancellationToken)
    {
        Operation? busy;
        bool added;
        bool knownRunning;
        lock (_lock)
        {
            busy = _status[broker.Id].Busy;
            added = _settings.Added.Contains(broker.Id);
            knownRunning = _status[broker.Id].KnownRunning;
        }

        if (busy is Operation.Adding or Operation.Starting)
            return View(broker, busy == Operation.Adding ? LocalBrokerStateKind.Adding : LocalBrokerStateKind.Starting);
        if (!added || busy is not null)
            return View(broker, Settled(broker, added && knownRunning));

        var result = await RunAsync(broker, ["ps", "--all", "--format", "json"], _limits.State, cancellationToken);
        if (!result.Succeeded)
            return View(broker, LocalBrokerStateKind.Failed, LocalBrokerFailure.Classify(result, broker, isPull: false));

        var states = ServiceStates(result.Lines);
        var running = broker.Services.All(s => states.GetValueOrDefault(s) == "running");
        lock (_lock)
        {
            var status = _status[broker.Id];
            status.KnownRunning = states.Values.Any(s => s == "running");
            status.Since = running ? status.Since ?? DateTimeOffset.UtcNow : null;
        }

        return View(broker, Settled(broker, running));
    }

    private LocalBrokerStateKind Settled(LocalBrokerDefinition broker, bool running)
    {
        lock (_lock)
        {
            if (_status[broker.Id].Failure is not null) return LocalBrokerStateKind.Failed;
            if (running) return LocalBrokerStateKind.Running;
            return _settings.Added.Contains(broker.Id) ? LocalBrokerStateKind.Stopped : LocalBrokerStateKind.NotAdded;
        }
    }

    private LocalBrokerView View(LocalBrokerDefinition broker, LocalBrokerStateKind state, LocalBrokerFailure? readFailure = null)
    {
        lock (_lock)
        {
            var status = _status[broker.Id];
            var failure = state == LocalBrokerStateKind.Failed ? readFailure ?? status.Failure : null;
            return new LocalBrokerView(
                broker.Id,
                broker.Name,
                LocalBrokerView.Camel(state),
                _settings.Added.Contains(broker.Id),
                failure is null ? null : LocalBrokerView.Camel(failure.Kind),
                failure?.Port,
                failure?.Message,
                state == LocalBrokerStateKind.Running ? status.Since : null,
                broker.ConnectionId,
                broker.NeedsLicense,
                broker.NeedsLicense && _settings.LicenseAcceptedAt is not null);
        }
    }

    /// <summary>The state of each service in the output of <c>ps --format json</c>: one object per line, or one array.</summary>
    internal static Dictionary<string, string> ServiceStates(IEnumerable<string> lines)
    {
        var states = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var line in lines.Select(l => l.Trim()).Where(l => l.StartsWith('{') || l.StartsWith('[')))
        {
            try
            {
                using var document = JsonDocument.Parse(line);
                var root = document.RootElement;
                var items = root.ValueKind == JsonValueKind.Array ? root.EnumerateArray().ToArray() : [root];
                foreach (var item in items)
                {
                    if (item.ValueKind == JsonValueKind.Object
                        && item.TryGetProperty("Service", out var service) && service.GetString() is { } name
                        && item.TryGetProperty("State", out var state) && state.GetString() is { } value)
                        states[name] = value;
                }
            }
            catch (JsonException)
            {
                continue;
            }
        }

        return states;
    }

    private async Task InBackgroundAsync(LocalBrokerDefinition broker, Func<LocalBrokerDefinition, CancellationToken, Task<LocalBrokerFailure?>> operation)
    {
        LocalBrokerFailure? failure;
        try
        {
            failure = await operation(broker, _stopping.Token);
        }
        catch (Exception ex)
        {
            _logger.LogError("An operation on the local broker {Broker} failed ({ExceptionType})", broker.Id, ex.GetType().Name);
            failure = new LocalBrokerFailure(LocalBrokerFailureKind.Other);
        }

        lock (_lock)
        {
            _status[broker.Id].Failure = failure;
            _status[broker.Id].Busy = null;
        }
    }

    private async Task<LocalBrokerFailure?> AddAsync(LocalBrokerDefinition broker, CancellationToken cancellationToken)
    {
        var password = ReferenceEquals(broker, LocalBrokerDefinition.RabbitMq) ? RandomNumberGenerator.GetString(PasswordAlphabet, 32) : null;

        var pulled = await RunAsync(broker, ["pull"], _limits.Pull, cancellationToken, password);
        if (!pulled.Succeeded) return LocalBrokerFailure.Classify(pulled, broker, isPull: true);

        var created = await RunAsync(broker, ["up", "--no-start"], _limits.Create, cancellationToken, password);
        if (!created.Succeeded) return LocalBrokerFailure.Classify(created, broker, isPull: false);

        await SaveConnectionAsync(broker, password);
        lock (_lock)
        {
            _settings.Added.Add(broker.Id);
            _files.SaveSettings(_settings);
        }

        return null;
    }

    private async Task<LocalBrokerFailure?> StartAsync(LocalBrokerDefinition broker, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var started = await RunAsync(broker, ["start"], _limits.Start, cancellationToken);
        if (!started.Succeeded) return LocalBrokerFailure.Classify(started, broker, isPull: false);
        lock (_lock) { _status[broker.Id].KnownRunning = true; }

        while (!await _runner.BrokerAnswersAsync(broker.ProbePort, broker.Greeting, cancellationToken))
        {
            if (clock.Elapsed >= _limits.Start) return new LocalBrokerFailure(LocalBrokerFailureKind.Timeout);
            await Task.Delay(_limits.ProbeInterval, cancellationToken);
        }

        lock (_lock) { _status[broker.Id].Since = DateTimeOffset.UtcNow; }
        return null;
    }

    private async Task SaveConnectionAsync(LocalBrokerDefinition broker, string? password)
    {
        if (await _groups.GetGroupAsync(LocalBrokerDefinition.GroupId) is null)
            await _groups.SaveGroupAsync(new ConnectionGroup { Id = LocalBrokerDefinition.GroupId, Name = "Local brokers", Type = "client" });
        if (await _groups.GetGroupAsync(LocalBrokerDefinition.EnvironmentId) is null)
            await _groups.SaveGroupAsync(new ConnectionGroup
            {
                Id = LocalBrokerDefinition.EnvironmentId,
                Name = "Development",
                Type = "environment",
                ParentId = LocalBrokerDefinition.GroupId,
                IsProduction = false,
            });

        var existing = await _connections.GetConnectionWithSecretAsync(broker.ConnectionId);
        if (existing is null)
        {
            await _connections.SaveConnectionAsync(broker.NewConnection(password));
        }
        else if (password is not null)
        {
            existing.Password = password;
            await _connections.SaveConnectionAsync(existing);
        }
    }

    private async Task<LocalBrokerCommandResult> RunAsync(
        LocalBrokerDefinition broker, string[] verb, TimeSpan limit, CancellationToken cancellationToken, string? newPassword = null)
    {
        var password = newPassword;
        if (password is null && ReferenceEquals(broker, LocalBrokerDefinition.RabbitMq))
            password = (await _connections.GetConnectionWithSecretAsync(broker.ConnectionId))?.Password;
        bool licenseAccepted;
        lock (_lock) { licenseAccepted = _settings.LicenseAcceptedAt is not null; }
        _files.Write(broker, password, licenseAccepted);

        string[] arguments = ["-p", broker.Project, "-f", _files.ComposeFile(broker), .. verb];
        var result = await _runner.RunComposeAsync(arguments, limit, cancellationToken);
        _logger.LogInformation(
            "docker compose {Verb} of the local broker {Broker}: {Outcome}, exit code {ExitCode}, {LineCount} lines of output",
            verb[0], broker.Id, result.Outcome, result.ExitCode, result.Lines.Count);

        var failure = result.Succeeded ? null : LocalBrokerFailure.Classify(result, broker, isPull: false);
        lock (_lock)
        {
            _docker = failure?.Kind switch
            {
                LocalBrokerFailureKind.DockerNotFound => LocalDockerState.NotFound,
                LocalBrokerFailureKind.DockerNotRunning => LocalDockerState.NotRunning,
                LocalBrokerFailureKind.ComposeMissing => LocalDockerState.ComposeMissing,
                LocalBrokerFailureKind.Timeout => _docker,
                _ => LocalDockerState.Available,
            };
        }

        return result;
    }

    private LocalBrokerAnswer Failed(LocalBrokerDefinition broker, LocalBrokerFailure failure)
    {
        lock (_lock) { _status[broker.Id].Failure = failure; }
        return new(StatusCodes.Status502BadGateway, failure.Message);
    }

    private void Release(LocalBrokerDefinition broker)
    {
        lock (_lock) { _status[broker.Id].Busy = null; }
    }
}
