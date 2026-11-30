using Microsoft.Extensions.Logging.Abstractions;
using ServiceBusExplorer.Api.LocalBrokers;
using ServiceBusExplorer.Core.Providers;
using ServiceBusExplorer.Core.Services;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>
/// The service of the local brokers against a fake Docker and a real workspace file: when it asks Docker, what add,
/// start, stop and remove run, the license, the connections, and the fixed sentences of each failure.
/// </summary>
public class LocalBrokerServiceTests
{
    private static readonly LocalBrokerDefinition Rabbit = LocalBrokerDefinition.RabbitMq;
    private static readonly LocalBrokerDefinition ServiceBus = LocalBrokerDefinition.ServiceBus;
    private static readonly LocalBrokerLimits Short = new(
        TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(300), TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(5), TimeSpan.FromMilliseconds(20));

    private sealed record Setup(LocalBrokerService Service, FakeDocker Docker, FileWorkspaceManager Workspace, string DataPath);

    private static Setup New(LocalBrokerLimits? limits = null, string? dataPath = null)
    {
        dataPath ??= Path.Combine(Path.GetTempPath(), "sbx-local-brokers-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dataPath);
        var workspace = new FileWorkspaceManager(dataPath);
        var docker = new FakeDocker();
        var service = new LocalBrokerService(dataPath, docker, workspace, workspace, NullLogger<LocalBrokerService>.Instance, limits ?? Short);
        return new Setup(service, docker, workspace, dataPath);
    }

    private static async Task AddAsync(Setup setup, LocalBrokerDefinition broker, bool licenseAccepted = false)
    {
        var answer = setup.Service.BeginAdd(broker, licenseAccepted);
        Assert.Equal(202, answer.StatusCode);
        await setup.Service.Pending(broker);
    }

    private static async Task<LocalBrokerView> StateOf(Setup setup, LocalBrokerDefinition broker) =>
        (await setup.Service.GetAsync(CancellationToken.None)).Brokers.Single(b => b.Id == broker.Id);

    [Fact]
    public async Task Nothing_is_asked_of_Docker_until_a_broker_is_added()
    {
        var setup = New();

        var before = await setup.Service.GetAsync(CancellationToken.None);
        var askedBefore = setup.Docker.Calls.Count;
        await AddAsync(setup, Rabbit);
        var afterAdd = setup.Docker.Calls.Count;
        await setup.Service.GetAsync(CancellationToken.None);

        Assert.True(askedBefore == 0, $"Reading the state while no broker is added must ask nothing of Docker; it ran {askedBefore} commands");
        Assert.Equal("notAsked", before.Docker);
        Assert.All(before.Brokers, b => Assert.Equal("notAdded", b.State));
        var readAfterAdd = setup.Docker.Calls.Skip(afterAdd).ToList();
        Assert.True(readAfterAdd.Count == 1 && readAfterAdd[0].Project == Rabbit.Project && readAfterAdd[0].Verb == "ps --all --format json",
            "Once a broker is added the state reads that broker with ps, and only that broker");
    }

    [Fact]
    public async Task Add_pulls_the_images_creates_the_containers_without_starting_them_and_adds_the_connection()
    {
        var setup = New();

        await AddAsync(setup, Rabbit);
        var state = await StateOf(setup, Rabbit);

        Assert.True(setup.Docker.VerbsOf(Rabbit).SequenceEqual(["pull", "up --no-start", "ps --all --format json"]),
            "An add pulls the images, then creates the containers without starting them; ran: " + string.Join(", ", setup.Docker.VerbsOf(Rabbit)));
        Assert.Equal("stopped", state.State);
        Assert.Null(state.Failure);
        var connection = await setup.Workspace.GetConnectionWithSecretAsync("local-rabbitmq");
        Assert.NotNull(connection);
        Assert.Equal("Local RabbitMQ", connection.Name);
        Assert.Equal(ProviderType.RabbitMQ, connection.ProviderType);
        Assert.Equal("localhost", connection.HostName);
        Assert.Equal(5682, connection.Port);
        Assert.Equal(15682, connection.ManagementPort);
        Assert.Equal("explorer", connection.UserName);
        Assert.Equal("/", connection.VirtualHost);
        Assert.Equal("local-brokers", connection.ClientId);
        Assert.Equal("local-brokers-development", connection.EnvironmentId);
        var client = await setup.Workspace.GetGroupAsync("local-brokers");
        var environment = await setup.Workspace.GetGroupAsync("local-brokers-development");
        Assert.Equal(("Local brokers", "client"), (client?.Name, client?.Type));
        Assert.Equal(("Development", "environment", "local-brokers", false), (environment?.Name, environment?.Type, environment?.ParentId, environment?.IsProduction));

        await AddAsync(setup, ServiceBus, licenseAccepted: true);
        var emulator = await setup.Workspace.GetConnectionWithSecretAsync("local-servicebus");
        Assert.Equal(ProviderType.AzureServiceBus, emulator?.ProviderType);
        Assert.Equal("Endpoint=sb://localhost:5683;SharedAccessKeyName=RootManageSharedAccessKey;SharedAccessKey=SAS_KEY_VALUE;UseDevelopmentEmulator=true;", emulator?.ConnectionString);
        Assert.True((await setup.Workspace.GetGroupsAsync()).Count() == 2, "A group already there is not added again");
        Assert.Equal(2, (await setup.Workspace.GetConnectionsAsync()).Count());
    }

    [Fact]
    public async Task Start_and_stop()
    {
        var setup = New();

        var startBeforeAdd = setup.Service.BeginStart(Rabbit);
        var stopBeforeAdd = await setup.Service.StopAsync(Rabbit, CancellationToken.None);
        var commandsBeforeAdd = setup.Docker.Calls.Count;
        await AddAsync(setup, Rabbit);
        var started = setup.Service.BeginStart(Rabbit);
        await setup.Service.Pending(Rabbit);
        var running = await StateOf(setup, Rabbit);
        var stopped = await setup.Service.StopAsync(Rabbit, CancellationToken.None);
        var afterStop = await StateOf(setup, Rabbit);

        Assert.True(startBeforeAdd.StatusCode == 409 && startBeforeAdd.Message == LocalBrokerService.NotAdded, "A start of a broker not added is refused");
        Assert.True(stopBeforeAdd.StatusCode == 409 && stopBeforeAdd.Message == LocalBrokerService.NotAdded, "A stop of a broker not added is refused");
        Assert.True(commandsBeforeAdd == 0, "A refused start or stop runs no command");
        Assert.Equal(202, started.StatusCode);
        Assert.Contains(5682, setup.Docker.Probes);
        Assert.Equal("running", running.State);
        Assert.NotNull(running.Since);
        Assert.Equal(204, stopped.StatusCode);
        Assert.Equal("stopped", afterStop.State);
        Assert.Null(afterStop.Since);
        Assert.True(setup.Docker.VerbsOf(Rabbit).SequenceEqual(["pull", "up --no-start", "start", "ps --all --format json", "stop --timeout 2", "ps --all --format json"]),
            "Start runs start and stop runs stop, on the containers the add created; ran: " + string.Join(", ", setup.Docker.VerbsOf(Rabbit)));
        Assert.Empty(setup.Docker.VerbsOf(ServiceBus));
    }

    [Fact]
    public async Task Remove()
    {
        var setup = New();
        await AddAsync(setup, Rabbit);
        await AddAsync(setup, ServiceBus, licenseAccepted: true);
        var serviceBusCommands = setup.Docker.VerbsOf(ServiceBus).Count;

        var removed = await setup.Service.RemoveAsync(Rabbit, CancellationToken.None);
        var state = await setup.Service.GetAsync(CancellationToken.None);

        Assert.Equal(204, removed.StatusCode);
        var removing = setup.Docker.VerbsOf(Rabbit).Last(v => !v.StartsWith("ps", StringComparison.Ordinal));
        Assert.True(removing == "down -v", $"Remove deletes the containers and the volumes of that broker with down -v; it ran {removing}");
        Assert.True(setup.Docker.VerbsOf(ServiceBus).Skip(serviceBusCommands).All(v => v.StartsWith("ps", StringComparison.Ordinal)),
            "Remove acts on that broker's project only; the other broker sees nothing but a reading of its state");
        Assert.Equal("notAdded", state.Brokers.Single(b => b.Id == "rabbitmq").State);
        Assert.Equal("stopped", state.Brokers.Single(b => b.Id == "servicebus").State);
        Assert.True(await setup.Workspace.GetConnectionAsync("local-rabbitmq") is not null, "Remove leaves the stored connection");
        Assert.True(await setup.Workspace.GetConnectionAsync("local-servicebus") is not null, "Remove leaves the other broker's connection");
    }

    [Fact]
    public async Task Adding_again_after_a_remove_generates_a_new_password_and_updates_the_stored_connection()
    {
        var setup = New();
        var renamed = Rabbit.NewConnection("kept-until-added");
        renamed.Name = "Renamed by the user";
        await setup.Workspace.SaveConnectionAsync(renamed);

        await AddAsync(setup, Rabbit);
        var first = await setup.Workspace.GetConnectionWithSecretAsync("local-rabbitmq");
        await setup.Service.RemoveAsync(Rabbit, CancellationToken.None);
        await AddAsync(setup, Rabbit);
        var second = await setup.Workspace.GetConnectionWithSecretAsync("local-rabbitmq");

        Assert.NotEqual("kept-until-added", first?.Password);
        Assert.NotEqual(first?.Password, second?.Password);
        Assert.Equal("Renamed by the user", second?.Name);
        Assert.Single(await setup.Workspace.GetConnectionsAsync());
    }

    [Fact]
    public async Task A_reading_of_the_state_that_Docker_refuses_says_so_in_its_fixed_sentence()
    {
        var setup = New();
        await AddAsync(setup, Rabbit);
        setup.Docker.Override = call => call.Verb.StartsWith("ps", StringComparison.Ordinal)
            ? Task.FromResult(FakeDocker.Exit(1, "Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?"))
            : null;

        var state = await setup.Service.GetAsync(CancellationToken.None);
        var rabbit = state.Brokers.Single(b => b.Id == "rabbitmq");

        Assert.True(state.Docker == "notRunning", $"Docker quit after the broker was added: the state says Docker is not running; it said {state.Docker}");
        Assert.True(rabbit.State == "failed" && rabbit.Failure == "dockerNotRunning", $"The broker is told as failed for that reason; it was {rabbit.State}, {rabbit.Failure}");
        Assert.Equal("Docker is installed but not running. Start Docker and try again.", rabbit.Message);
    }

    [Fact]
    public async Task A_remove_that_Docker_refuses_answers_its_sentence_and_keeps_the_broker_added()
    {
        var setup = New();
        await AddAsync(setup, Rabbit);
        setup.Docker.Override = call => call.Verb.StartsWith("down", StringComparison.Ordinal) ? Task.FromResult(FakeDocker.Exit(1, "boom: /home/someone/secret")) : null;

        var removed = await setup.Service.RemoveAsync(Rabbit, CancellationToken.None);
        setup.Docker.Override = null;

        var failed = await StateOf(setup, Rabbit);
        Assert.True(failed.State == "failed" && failed.Added, "A failure of a broker that was added says so: the screen offers Try again and Remove, not Add");
        Assert.True(removed.StatusCode == 502, $"A remove Docker refused is a failure of the broker behind the API, 502; it answered {removed.StatusCode}");
        Assert.Equal("Docker could not complete the operation on the local broker.", removed.Message);
        Assert.True(setup.Service.BeginStart(Rabbit).StatusCode == 202, "A remove that failed leaves the broker added, so it can still be started or removed again");
    }

    [Fact]
    public async Task A_license_whose_acceptance_cannot_be_stored_is_not_taken_as_accepted()
    {
        var setup = New();
        var blocker = Path.Combine(setup.DataPath, "local-brokers", LocalBrokerFiles.SettingsFileName + ".tmp");
        Directory.CreateDirectory(blocker);

        Assert.ThrowsAny<Exception>(() => setup.Service.BeginAdd(ServiceBus, licenseAccepted: true));
        Directory.Delete(blocker);
        var later = setup.Service.BeginAdd(ServiceBus, licenseAccepted: false);

        Assert.True(later.StatusCode == 409, $"An acceptance that was never stored is no acceptance: a later add without it is refused; it answered {later.StatusCode}");
        Assert.Equal(LocalBrokerService.LicenseNotAccepted, later.Message);
    }

    [Fact]
    public async Task A_remove_whose_record_cannot_be_stored_keeps_the_broker_added()
    {
        var setup = New();
        await AddAsync(setup, Rabbit);
        var blocker = Path.Combine(setup.DataPath, "local-brokers", LocalBrokerFiles.SettingsFileName + ".tmp");
        Directory.CreateDirectory(blocker);

        await Assert.ThrowsAnyAsync<Exception>(() => setup.Service.RemoveAsync(Rabbit, CancellationToken.None));
        Directory.Delete(blocker);

        Assert.True(setup.Service.BeginStart(Rabbit).StatusCode == 202, "What the file still says is what the app says: the broker stays added until its removal is stored");
    }

    [Theory]
    [InlineData("absent", "dockerNotFound", "notFound", "Docker was not found on this computer. Install Docker to run a local broker.")]
    [InlineData("Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?", "dockerNotRunning", "notRunning", "Docker is installed but not running. Start Docker and try again.")]
    [InlineData("docker: 'compose' is not a docker command.", "composeMissing", "composeMissing", "Docker has no compose plugin. Install Docker Compose and try again.")]
    public async Task Without_Docker(string line, string failure, string docker, string sentence)
    {
        var setup = New();
        setup.Docker.Override = _ => Task.FromResult(line == "absent" ? LocalBrokerCommandResult.NotFound : FakeDocker.Exit(1, line));

        await AddAsync(setup, Rabbit);
        var state = await setup.Service.GetAsync(CancellationToken.None);
        var rabbit = state.Brokers.Single(b => b.Id == "rabbitmq");

        Assert.Equal(docker, state.Docker);
        Assert.Equal("failed", rabbit.State);
        Assert.True(!rabbit.Added, "An add that failed leaves the broker not added, and the state says so");
        Assert.Equal(failure, rabbit.Failure);
        Assert.Equal(sentence, rabbit.Message);
        Assert.True(setup.Docker.VerbsOf(Rabbit).SequenceEqual(["pull"]), "A failed add stops at the failed command, and the state then asks nothing of Docker");
        Assert.True(!(await setup.Workspace.GetConnectionsAsync()).Any() && !(await setup.Workspace.GetGroupsAsync()).Any(),
            "An add that failed adds no connection and no group");
        Assert.Equal(409, setup.Service.BeginStart(Rabbit).StatusCode);
    }

    [Fact]
    public async Task The_emulator_is_refused_without_the_acceptance()
    {
        var setup = New();

        var add = setup.Service.BeginAdd(ServiceBus, licenseAccepted: false);
        var licensePath = Path.Combine(setup.DataPath, "local-brokers", "servicebus", "license.env");
        var licenseWritten = File.Exists(licensePath);
        new LocalBrokerFiles(setup.DataPath).SaveSettings(new LocalBrokerSettings { Added = ["servicebus"] });
        var tampered = New(dataPath: setup.DataPath);
        var start = tampered.Service.BeginStart(ServiceBus);

        Assert.True(add.StatusCode == 409 && add.Message == LocalBrokerService.LicenseNotAccepted, "An add of the emulator without the acceptance is refused");
        Assert.True(start.StatusCode == 409 && start.Message == LocalBrokerService.LicenseNotAccepted,
            "A start of the emulator without the stored acceptance is refused, even when the settings say it was added");
        Assert.True(setup.Docker.Calls.IsEmpty && tampered.Docker.Calls.IsEmpty, "A refused add or start runs no command");
        Assert.False(licenseWritten, "A refused add writes no license file");

        var before = DateTimeOffset.UtcNow;
        await AddAsync(tampered, ServiceBus, licenseAccepted: true);
        var accepted = new LocalBrokerFiles(setup.DataPath).ReadSettings(NullLogger.Instance).LicenseAcceptedAt;
        Assert.True(accepted >= before, "An add that carries the acceptance stores it with its date");
        Assert.Equal("ACCEPT_EULA=Y\n", File.ReadAllText(licensePath));
        Assert.True((await StateOf(tampered, ServiceBus)).LicenseAccepted);
    }

    [Fact]
    public async Task Failures_are_fixed_sentences()
    {
        const string Sentinel = "OUTPUT-SENTINEL /home/someone/.docker";
        var setup = New();
        await AddAsync(setup, Rabbit);
        setup.Docker.Override = call => call.Verb == "start"
            ? Task.FromResult(FakeDocker.Exit(1, Sentinel, "Error response from daemon: driver failed programming external connectivity: Bind for 127.0.0.1:15682 failed: port is already allocated"))
            : null;

        setup.Service.BeginStart(Rabbit);
        await setup.Service.Pending(Rabbit);
        var portInUse = await StateOf(setup, Rabbit);

        Assert.Equal(("failed", "portInUse", 15682), (portInUse.State, portInUse.Failure, portInUse.FailurePort));
        Assert.Equal("Port 15682 on this computer is in use by another program.", portInUse.Message);
        Assert.DoesNotContain("SENTINEL", portInUse.Message, StringComparison.Ordinal);

        setup.Docker.Override = call => call.Verb == "start" ? Task.FromResult(new LocalBrokerCommandResult(LocalBrokerCommandOutcome.TimedOut, -1, [Sentinel])) : null;
        setup.Service.BeginStart(Rabbit);
        await setup.Service.Pending(Rabbit);
        var commandTimeout = await StateOf(setup, Rabbit);
        Assert.Equal(("failed", "timeout", "Docker or the broker did not answer in time."), (commandTimeout.State, commandTimeout.Failure, commandTimeout.Message));

        setup.Docker.Override = null;
        setup.Docker.Answers = _ => false;
        setup.Service.BeginStart(Rabbit);
        await setup.Service.Pending(Rabbit);
        var neverAnswered = await StateOf(setup, Rabbit);
        Assert.True(neverAnswered.Failure == "timeout" && setup.Docker.Probes.Count > 1,
            "A broker that never answers on its port within the limit is a timeout");

        var other = New();
        other.Docker.Override = call => call.Verb == "pull" ? Task.FromResult(FakeDocker.Exit(1, Sentinel, "manifest unknown")) : null;
        await AddAsync(other, Rabbit);
        var download = await StateOf(other, Rabbit);
        Assert.Equal(("failed", "downloadFailed", "The images could not be downloaded. Check the connection to the internet and try again."),
            (download.State, download.Failure, download.Message));

        other.Docker.Override = call => call.Verb == "up --no-start" ? Task.FromResult(FakeDocker.Exit(1, Sentinel)) : null;
        await AddAsync(other, Rabbit);
        var anythingElse = await StateOf(other, Rabbit);
        Assert.Equal(("failed", "other", "Docker could not complete the operation on the local broker."), (anythingElse.State, anythingElse.Failure, anythingElse.Message));
        Assert.Null(anythingElse.FailurePort);
    }

    [Fact]
    public async Task A_second_operation_while_adding_or_starting_is_refused()
    {
        var setup = New();
        var release = new TaskCompletionSource<LocalBrokerCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Docker.Override = call => call.Verb is "pull" or "start" ? release.Task : null;

        setup.Service.BeginAdd(Rabbit, licenseAccepted: false);
        var whileAdding = new[]
        {
            setup.Service.BeginAdd(Rabbit, licenseAccepted: false),
            setup.Service.BeginStart(Rabbit),
            await setup.Service.StopAsync(Rabbit, CancellationToken.None),
            await setup.Service.RemoveAsync(Rabbit, CancellationToken.None),
        };
        var stateWhileAdding = await StateOf(setup, Rabbit);
        release.SetResult(FakeDocker.Exit(0));
        await setup.Service.Pending(Rabbit);

        Assert.All(whileAdding, a => Assert.True(a.StatusCode == 409 && a.Message == LocalBrokerService.Busy, "A second operation while adding is refused"));
        Assert.Equal("adding", stateWhileAdding.State);
        Assert.True(setup.Docker.VerbsOf(Rabbit).Count(v => v == "pull") == 1, "A refused add runs no second pull");

        var held = new TaskCompletionSource<LocalBrokerCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        setup.Docker.Override = call => call.Verb == "start" ? held.Task : null;
        setup.Service.BeginStart(Rabbit);
        var whileStarting = setup.Service.BeginStart(Rabbit);
        var stateWhileStarting = await StateOf(setup, Rabbit);
        held.SetResult(FakeDocker.Exit(0));
        await setup.Service.Pending(Rabbit);

        Assert.True(whileStarting.StatusCode == 409, "A second start while starting is refused");
        Assert.Equal("starting", stateWhileStarting.State);
    }
}
