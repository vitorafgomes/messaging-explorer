using System.Text.Json;

namespace ServiceBusExplorer.Api.LocalBrokers;

/// <summary>
/// What the app keeps in <c>local-brokers/local-brokers.json</c>: which brokers were added, and when the user
/// accepted the license of the emulator. It holds no secret.
/// </summary>
public sealed class LocalBrokerSettings
{
    /// <summary>The ids of the brokers added and not removed since.</summary>
    public HashSet<string> Added { get; set; } = [];

    /// <summary>When the user accepted the license of the Azure Service Bus emulator, in UTC; null until then.</summary>
    public DateTimeOffset? LicenseAcceptedAt { get; set; }
}

/// <summary>
/// The files of the local brokers, all under <c>&lt;dataPath&gt;/local-brokers/</c>: the embedded compose and
/// configuration files of each broker, written to its folder before each command and overwriting an edited copy,
/// and the settings file. The app writes nowhere else for them.
/// </summary>
internal sealed class LocalBrokerFiles(string dataPath)
{
    /// <summary>The name of the settings file in <see cref="Root"/>.</summary>
    public const string SettingsFileName = "local-brokers.json";

    /// <summary>The definitions RabbitMQ imports at each boot, with the user <c>explorer</c> and its password.</summary>
    public const string DefinitionsFileName = "definitions.json";

    /// <summary>The environment file of the emulator and its database; it holds <c>ACCEPT_EULA=Y</c> only once the user accepted.</summary>
    public const string LicenseFileName = "license.env";

    private const string ResourcePrefix = "local-brokers/";
    private const string PasswordPlaceholder = "\"__PASSWORD__\"";
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

    /// <summary>The folder of every file of the local brokers.</summary>
    public string Root { get; } = Path.Combine(dataPath, "local-brokers");

    /// <summary>The folder of <paramref name="broker"/>; compose takes it as the project directory.</summary>
    public string Folder(LocalBrokerDefinition broker) => Path.Combine(Root, broker.Id);

    /// <summary>The compose file of <paramref name="broker"/>.</summary>
    public string ComposeFile(LocalBrokerDefinition broker) => Path.Combine(Folder(broker), "compose.yaml");

    /// <summary>
    /// Writes the embedded files of <paramref name="broker"/> to its folder, overwriting. For RabbitMQ the definitions
    /// are written with <paramref name="rabbitPassword"/> when there is one and left as they are otherwise; for the
    /// emulator the environment file carries <c>ACCEPT_EULA=Y</c> only when <paramref name="licenseAccepted"/>.
    /// </summary>
    public void Write(LocalBrokerDefinition broker, string? rabbitPassword, bool licenseAccepted)
    {
        var folder = Folder(broker);
        Directory.CreateDirectory(folder);
        foreach (var (resource, file) in broker.Assets)
            File.WriteAllText(Path.Combine(folder, file), ReadAsset(resource));

        if (ReferenceEquals(broker, LocalBrokerDefinition.RabbitMq) && rabbitPassword is not null)
        {
            var definitions = ReadAsset("rabbitmq-definitions.template.json")
                .Replace(PasswordPlaceholder, JsonSerializer.Serialize(rabbitPassword), StringComparison.Ordinal);
            File.WriteAllText(Path.Combine(folder, DefinitionsFileName), definitions);
        }

        if (broker.NeedsLicense)
            File.WriteAllText(Path.Combine(folder, LicenseFileName), licenseAccepted ? "ACCEPT_EULA=Y\n" : string.Empty);
    }

    /// <summary>The settings; empty when the file is absent or cannot be read.</summary>
    public LocalBrokerSettings ReadSettings(ILogger logger)
    {
        var path = Path.Combine(Root, SettingsFileName);
        if (!File.Exists(path)) return new LocalBrokerSettings();
        try
        {
            var settings = JsonSerializer.Deserialize<LocalBrokerSettings>(File.ReadAllText(path), JsonOptions) ?? new LocalBrokerSettings();
            settings.Added ??= [];
            return settings;
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            logger.LogWarning("The settings of the local brokers could not be read ({ExceptionType}); no broker is taken as added", ex.GetType().Name);
            return new LocalBrokerSettings();
        }
    }

    /// <summary>Writes <paramref name="settings"/> to a temporary file and moves it over the settings file.</summary>
    public void SaveSettings(LocalBrokerSettings settings)
    {
        Directory.CreateDirectory(Root);
        var path = Path.Combine(Root, SettingsFileName);
        File.WriteAllText(path + ".tmp", JsonSerializer.Serialize(settings, JsonOptions));
        File.Move(path + ".tmp", path, overwrite: true);
    }

    /// <summary>The text of the embedded file <paramref name="name"/>.</summary>
    internal static string ReadAsset(string name)
    {
        using var stream = typeof(LocalBrokerFiles).Assembly.GetManifestResourceStream(ResourcePrefix + name)
            ?? throw new InvalidOperationException($"The embedded file {name} is missing from the build.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}
