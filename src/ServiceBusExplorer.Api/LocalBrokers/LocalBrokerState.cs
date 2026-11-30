using System.Text.Json;
using System.Text.RegularExpressions;

namespace ServiceBusExplorer.Api.LocalBrokers;

/// <summary>What the app knows of Docker: not asked yet, or what the last command found.</summary>
public enum LocalDockerState
{
    /// <summary>No command ran yet in this process.</summary>
    NotAsked,

    /// <summary>The last command reached Docker and its compose plugin.</summary>
    Available,

    /// <summary>No <c>docker</c> executable was found.</summary>
    NotFound,

    /// <summary>The command is there and the daemon does not answer.</summary>
    NotRunning,

    /// <summary>The command is there and has no compose plugin.</summary>
    ComposeMissing,
}

/// <summary>Where a local broker is.</summary>
public enum LocalBrokerStateKind
{
    /// <summary>Never added, or removed.</summary>
    NotAdded,

    /// <summary>Its images are downloading or its containers are being created.</summary>
    Adding,

    /// <summary>Added, its containers exist and do not run.</summary>
    Stopped,

    /// <summary>Its containers are starting, or it does not answer on its port yet.</summary>
    Starting,

    /// <summary>Its containers run and it answered on its port.</summary>
    Running,

    /// <summary>The last operation failed; the failure says why.</summary>
    Failed,
}

/// <summary>Why an operation on a local broker failed: a closed set, each with one fixed sentence.</summary>
public enum LocalBrokerFailureKind
{
    /// <summary>No <c>docker</c> executable was found.</summary>
    DockerNotFound,

    /// <summary>The daemon does not answer.</summary>
    DockerNotRunning,

    /// <summary>Docker has no compose plugin.</summary>
    ComposeMissing,

    /// <summary>A port the broker publishes is taken by another program.</summary>
    PortInUse,

    /// <summary>The images could not be downloaded.</summary>
    DownloadFailed,

    /// <summary>The command or the broker did not finish in time.</summary>
    Timeout,

    /// <summary>Anything else.</summary>
    Other,
}

/// <summary>A failure of the closed set, with the port when a port is in use, and its fixed sentence.</summary>
public sealed record LocalBrokerFailure(LocalBrokerFailureKind Kind, int? Port = null)
{
    /// <summary>The one sentence the app answers for this failure; never the output of a command.</summary>
    public string Message => Kind switch
    {
        LocalBrokerFailureKind.DockerNotFound => "Docker was not found on this computer. Install Docker to run a local broker.",
        LocalBrokerFailureKind.DockerNotRunning => "Docker is installed but not running. Start Docker and try again.",
        LocalBrokerFailureKind.ComposeMissing => "Docker has no compose plugin. Install Docker Compose and try again.",
        LocalBrokerFailureKind.PortInUse => $"Port {Port} on this computer is in use by another program.",
        LocalBrokerFailureKind.DownloadFailed => "The images could not be downloaded. Check the connection to the internet and try again.",
        LocalBrokerFailureKind.Timeout => "Docker or the broker did not answer in time.",
        _ => "Docker could not complete the operation on the local broker.",
    };

    /// <summary>
    /// The failure a command that did not succeed stands for, read from how it ended and from its lines, which are used
    /// for nothing else. A port in use is named only when it is one <paramref name="broker"/> publishes; a failed
    /// <c>pull</c> that matches nothing more precise is a failed download.
    /// </summary>
    internal static LocalBrokerFailure Classify(LocalBrokerCommandResult result, LocalBrokerDefinition broker, bool isPull)
    {
        if (result.Outcome == LocalBrokerCommandOutcome.NotFound) return new(LocalBrokerFailureKind.DockerNotFound);
        if (result.Outcome == LocalBrokerCommandOutcome.TimedOut) return new(LocalBrokerFailureKind.Timeout);

        var text = string.Join('\n', result.Lines);
        bool Says(string phrase) => text.Contains(phrase, StringComparison.OrdinalIgnoreCase);

        if (Says("is not a docker command") || Says("unknown command") || Says("unknown shorthand flag"))
            return new(LocalBrokerFailureKind.ComposeMissing);
        if (Says("Cannot connect to the Docker daemon") || Says("Is the docker daemon running") || Says("error during connect"))
            return new(LocalBrokerFailureKind.DockerNotRunning);
        if (Says("port is already allocated") || Says("address already in use") || Says("Only one usage of each socket address"))
        {
            var port = broker.Ports.FirstOrDefault(p => Regex.IsMatch(text, $@"(?<!\d){p}(?!\d)"), broker.Ports[0]);
            return new(LocalBrokerFailureKind.PortInUse, port);
        }

        return new(isPull ? LocalBrokerFailureKind.DownloadFailed : LocalBrokerFailureKind.Other);
    }
}

/// <summary>The answer of <c>GET /api/local-brokers</c>: Docker's state and each broker's.</summary>
/// <param name="Docker">notAsked, available, notFound, notRunning or composeMissing.</param>
/// <param name="Brokers">The Service Bus emulator, then RabbitMQ.</param>
public sealed record LocalBrokersView(string Docker, IReadOnlyList<LocalBrokerView> Brokers);

/// <summary>One broker of <see cref="LocalBrokersView"/>.</summary>
/// <param name="Id">servicebus or rabbitmq.</param>
/// <param name="Name">The name the screen shows.</param>
/// <param name="State">notAdded, adding, stopped, starting, running or failed.</param>
/// <param name="Added">True when its containers were created, whatever the state says: a failed broker that was added can be started or removed.</param>
/// <param name="Failure">One of the closed set of <see cref="LocalBrokerFailureKind"/>, camelCase; null unless failed.</param>
/// <param name="FailurePort">The port in use; null unless the failure is portInUse.</param>
/// <param name="Message">The fixed sentence of the failure; null unless failed.</param>
/// <param name="Since">When this process first saw it running; null when it does not run.</param>
/// <param name="ConnectionId">The id of the connection the app adds for it.</param>
/// <param name="NeedsLicense">True for the emulator, whose license the user accepts.</param>
/// <param name="LicenseAccepted">True when the user accepted that license.</param>
public sealed record LocalBrokerView(
    string Id,
    string Name,
    string State,
    bool Added,
    string? Failure,
    int? FailurePort,
    string? Message,
    DateTimeOffset? Since,
    string ConnectionId,
    bool NeedsLicense,
    bool LicenseAccepted)
{
    /// <summary>The camelCase name of <paramref name="value"/>, as the JSON of the state spells it.</summary>
    internal static string Camel(Enum value) => JsonNamingPolicy.CamelCase.ConvertName(value.ToString());
}

/// <summary>The body of an add: <c>{ "licenseAccepted": true }</c> accepts the license of the emulator once.</summary>
public sealed record AddLocalBrokerRequest(bool LicenseAccepted);

/// <summary>The HTTP answer of an operation: its status code, and the fixed sentence when it was refused or failed.</summary>
public sealed record LocalBrokerAnswer(int StatusCode, string? Message = null);
