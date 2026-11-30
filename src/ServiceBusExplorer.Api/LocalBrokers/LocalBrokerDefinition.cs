using System.Text;
using ServiceBusExplorer.Core.Models;
using ServiceBusExplorer.Core.Providers;

namespace ServiceBusExplorer.Api.LocalBrokers;

/// <summary>
/// One of the two local brokers: its compose project, the files written for it, the services that must run, the
/// ports it publishes on loopback, and the connection the app adds for it. Nothing here comes from a request.
/// </summary>
internal sealed record LocalBrokerDefinition(
    string Id,
    string Name,
    string Project,
    IReadOnlyDictionary<string, string> Assets,
    IReadOnlyList<string> Services,
    IReadOnlyList<int> Ports,
    int ProbePort,
    byte[] Greeting,
    string ConnectionId,
    string ConnectionName,
    bool NeedsLicense)
{
    /// <summary>The id of the client group the connections go under.</summary>
    public const string GroupId = "local-brokers";

    /// <summary>The id of the environment, not production, the connections go under.</summary>
    public const string EnvironmentId = "local-brokers-development";

    /// <summary>The connection string of the emulator: Microsoft's published development key, not a secret.</summary>
    public const string EmulatorConnectionString =
        "Endpoint=sb://localhost:5683;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;";

    /// <summary>The Azure Service Bus emulator, its database and the proxy that puts both of its ports behind 5683.</summary>
    public static LocalBrokerDefinition ServiceBus { get; } = new(
        "servicebus",
        "Local Service Bus",
        "messaging-explorer-local-servicebus",
        new Dictionary<string, string>
        {
            ["servicebus-compose.yaml"] = "compose.yaml",
            ["servicebus-config.json"] = "servicebus-config.json",
            ["haproxy.cfg"] = "haproxy.cfg",
        },
        ["servicebus-sql", "servicebus-emulator", "servicebus"],
        [5683],
        5683,
        [.. Encoding.ASCII.GetBytes("AMQP"), 0, 1, 0, 0],
        "local-servicebus",
        "Local Service Bus",
        NeedsLicense: true);

    /// <summary>RabbitMQ with its management plugin, AMQP on 5682 and management on 15682.</summary>
    public static LocalBrokerDefinition RabbitMq { get; } = new(
        "rabbitmq",
        "Local RabbitMQ",
        "messaging-explorer-local-rabbitmq",
        new Dictionary<string, string>
        {
            ["rabbitmq-compose.yaml"] = "compose.yaml",
            ["rabbitmq.conf"] = "rabbitmq.conf",
        },
        ["rabbitmq"],
        [5682, 15682],
        5682,
        [.. Encoding.ASCII.GetBytes("AMQP"), 0, 0, 9, 1],
        "local-rabbitmq",
        "Local RabbitMQ",
        NeedsLicense: false);

    /// <summary>Both brokers, in the order the state lists them.</summary>
    public static IReadOnlyList<LocalBrokerDefinition> All { get; } = [ServiceBus, RabbitMq];

    /// <summary>The broker whose id is exactly <paramref name="id"/>, compared ordinally; null for anything else.</summary>
    public static LocalBrokerDefinition? Find(string? id) => All.FirstOrDefault(b => string.Equals(b.Id, id, StringComparison.Ordinal));

    /// <summary>The connection the app stores for this broker, with <paramref name="password"/> for RabbitMQ.</summary>
    public ServiceBusConnection NewConnection(string? password) => ReferenceEquals(this, RabbitMq)
        ? new ServiceBusConnection
        {
            Id = ConnectionId,
            Name = ConnectionName,
            ProviderType = ProviderType.RabbitMQ,
            HostName = "localhost",
            Port = 5682,
            ManagementPort = 15682,
            UserName = "explorer",
            Password = password,
            VirtualHost = "/",
            ClientId = GroupId,
            EnvironmentId = EnvironmentId,
        }
        : new ServiceBusConnection
        {
            Id = ConnectionId,
            Name = ConnectionName,
            ProviderType = ProviderType.AzureServiceBus,
            ConnectionString = EmulatorConnectionString,
            ClientId = GroupId,
            EnvironmentId = EnvironmentId,
        };
}
