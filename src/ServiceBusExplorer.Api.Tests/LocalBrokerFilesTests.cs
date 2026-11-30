using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.LocalBrokers;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>
/// The broker definitions, the embedded files and what the app writes for them: only under
/// <c>&lt;dataPath&gt;/local-brokers/</c>, overwriting an edited copy, with pinned images on loopback ports.
/// </summary>
public class LocalBrokerFilesTests
{
    private static string NewDataPath()
    {
        var path = Path.Combine(Path.GetTempPath(), "sbx-local-brokers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(path);
        return path;
    }

    [Fact]
    public void The_files_are_written_under_the_data_folder_and_overwrite_an_edited_copy()
    {
        var dataPath = NewDataPath();
        var files = new LocalBrokerFiles(dataPath);

        files.Write(LocalBrokerDefinition.RabbitMq, "first-password", licenseAccepted: false);
        files.Write(LocalBrokerDefinition.ServiceBus, null, licenseAccepted: false);
        var original = File.ReadAllText(files.ComposeFile(LocalBrokerDefinition.RabbitMq));
        File.WriteAllText(files.ComposeFile(LocalBrokerDefinition.RabbitMq), "services: { evil: { image: anything, privileged: true } }");
        files.Write(LocalBrokerDefinition.RabbitMq, null, licenseAccepted: false);

        Assert.Equal(original, File.ReadAllText(files.ComposeFile(LocalBrokerDefinition.RabbitMq)));
        var written = Directory.GetFiles(dataPath, "*", SearchOption.AllDirectories)
            .Select(f => Path.GetRelativePath(dataPath, f).Replace('\\', '/'))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.Equal(
            [
                "local-brokers/rabbitmq/compose.yaml",
                "local-brokers/rabbitmq/definitions.json",
                "local-brokers/rabbitmq/rabbitmq.conf",
                "local-brokers/servicebus/compose.yaml",
                "local-brokers/servicebus/haproxy.cfg",
                "local-brokers/servicebus/license.env",
                "local-brokers/servicebus/servicebus-config.json",
            ],
            written);
    }

    [Fact]
    public void The_compose_files_pin_each_image_by_tag_and_digest_publish_on_loopback_only_and_read_no_variable()
    {
        var rabbit = LocalBrokerFiles.ReadAsset("rabbitmq-compose.yaml");
        var serviceBus = LocalBrokerFiles.ReadAsset("servicebus-compose.yaml");

        Assert.Contains("image: rabbitmq:4.3.7-management@sha256:8e913a7748f808be4ce117c3df11817935775bcd83934d4de92441a7e93e9899", rabbit, StringComparison.Ordinal);
        Assert.Contains("image: mcr.microsoft.com/mssql/server:2022-latest@sha256:e07b9699a2b749969f19d86563ceeea22bd3a69f7f1db85a8d1ac4bdaf0c6f56", serviceBus, StringComparison.Ordinal);
        Assert.Contains("image: mcr.microsoft.com/azure-messaging/servicebus-emulator:2.0.1@sha256:5a96d893b245031740f7d46e0fe5ff282d24b78c4b7d761dd57590f3f010a9b3", serviceBus, StringComparison.Ordinal);
        Assert.Contains("image: haproxy:3.0-alpine@sha256:d2b3567d836f3b7d174edb6d6f611ed5308e7966e53a9cd9a597e0415a298efd", serviceBus, StringComparison.Ordinal);
        Assert.Equal(1, Regex.Count(rabbit, @"image: "));
        Assert.Equal(3, Regex.Count(serviceBus, @"image: "));
        Assert.Equal(["127.0.0.1:5682:5672", "127.0.0.1:15682:15672"], Published(rabbit));
        Assert.Equal(["127.0.0.1:5683:5673"], Published(serviceBus));
        Assert.Contains("name: messaging-explorer-local-rabbitmq", rabbit, StringComparison.Ordinal);
        Assert.Contains("name: messaging-explorer-local-servicebus", serviceBus, StringComparison.Ordinal);
        Assert.True(!rabbit.Contains('$') && !serviceBus.Contains('$'),
            "A compose file must not interpolate a variable: compose would read it from the environment of the API");
    }

    private static string[] Published(string compose) =>
        Regex.Matches(compose, @"^\s+- ""(\d[^""]*:\d+:\d+)""\s*$", RegexOptions.Multiline).Select(m => m.Groups[1].Value).ToArray();

    [Fact]
    public void The_definitions_carry_the_generated_password_for_the_user_explorer_and_never_guest()
    {
        var files = new LocalBrokerFiles(NewDataPath());
        var definitionsPath = Path.Combine(files.Folder(LocalBrokerDefinition.RabbitMq), LocalBrokerFiles.DefinitionsFileName);

        files.Write(LocalBrokerDefinition.RabbitMq, "pw\"with-quote", licenseAccepted: false);
        var written = File.ReadAllText(definitionsPath);
        files.Write(LocalBrokerDefinition.RabbitMq, null, licenseAccepted: false);

        using var definitions = JsonDocument.Parse(written);
        var user = Assert.Single(definitions.RootElement.GetProperty("users").EnumerateArray());
        Assert.Equal("explorer", user.GetProperty("name").GetString());
        Assert.Equal("pw\"with-quote", user.GetProperty("password").GetString());
        Assert.DoesNotContain("guest", written, StringComparison.OrdinalIgnoreCase);
        Assert.True(written == File.ReadAllText(definitionsPath), "A write with no password leaves the definitions as they are");
    }

    [Fact]
    public void The_license_file_says_ACCEPT_EULA_only_once_accepted()
    {
        var files = new LocalBrokerFiles(NewDataPath());
        var licensePath = Path.Combine(files.Folder(LocalBrokerDefinition.ServiceBus), LocalBrokerFiles.LicenseFileName);

        files.Write(LocalBrokerDefinition.ServiceBus, null, licenseAccepted: false);
        var refused = File.ReadAllText(licensePath);
        files.Write(LocalBrokerDefinition.ServiceBus, null, licenseAccepted: true);
        var accepted = File.ReadAllText(licensePath);

        Assert.True(!refused.Contains("ACCEPT_EULA", StringComparison.Ordinal), "Without the user's acceptance the license file must not accept the license");
        Assert.Equal("ACCEPT_EULA=Y\n", accepted);
    }

    [Fact]
    public void The_settings_keep_what_was_added_and_an_unreadable_file_reads_as_nothing_added()
    {
        var files = new LocalBrokerFiles(NewDataPath());
        var acceptedAt = new DateTimeOffset(2026, 11, 23, 10, 0, 0, TimeSpan.Zero);

        files.SaveSettings(new LocalBrokerSettings { Added = ["rabbitmq"], LicenseAcceptedAt = acceptedAt });
        var read = files.ReadSettings(NullLogger.Instance);
        File.WriteAllText(Path.Combine(files.Root, LocalBrokerFiles.SettingsFileName), "{ not json");
        var unreadable = files.ReadSettings(NullLogger.Instance);

        Assert.Equal(["rabbitmq"], read.Added);
        Assert.Equal(acceptedAt, read.LicenseAcceptedAt);
        Assert.Empty(unreadable.Added);
        Assert.Null(unreadable.LicenseAcceptedAt);
    }

    [Theory]
    [InlineData("servicebus", "messaging-explorer-local-servicebus", "local-servicebus", true)]
    [InlineData("rabbitmq", "messaging-explorer-local-rabbitmq", "local-rabbitmq", false)]
    public void A_broker_is_found_by_its_exact_id_only(string id, string project, string connectionId, bool needsLicense)
    {
        var broker = LocalBrokerDefinition.Find(id);

        Assert.NotNull(broker);
        Assert.Equal(project, broker.Project);
        Assert.Equal(connectionId, broker.ConnectionId);
        Assert.Equal(needsLicense, broker.NeedsLicense);
        Assert.Null(LocalBrokerDefinition.Find(id.ToUpperInvariant()));
        Assert.Null(LocalBrokerDefinition.Find(id + " "));
        Assert.Null(LocalBrokerDefinition.Find(null));
    }
}
