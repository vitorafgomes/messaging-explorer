using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Text.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using ServiceBusExplorer.Api.LocalBrokers;

namespace ServiceBusExplorer.Api.Tests;

/// <summary>One command a <see cref="FakeDocker"/> was asked to run: the arguments after <c>compose</c> and its limit.</summary>
internal sealed record FakeCall(string[] Arguments, TimeSpan Limit)
{
    public string Project => Arguments[1];

    public string Verb => string.Join(' ', Arguments[4..]);
}

/// <summary>
/// A Docker that records every command and answers like compose: <c>start</c> makes a project run, <c>stop</c> and
/// <c>down</c> stop it, <c>ps</c> answers one JSON line per service. <see cref="Override"/> answers a command instead.
/// </summary>
internal sealed class FakeDocker : ILocalBrokerCommandRunner
{
    private readonly HashSet<string> _running = [];

    public ConcurrentQueue<FakeCall> Calls { get; } = new();

    public ConcurrentQueue<int> Probes { get; } = new();

    public Func<FakeCall, Task<LocalBrokerCommandResult>?>? Override { get; set; }

    public Func<int, bool> Answers { get; set; } = _ => true;

    public static LocalBrokerCommandResult Exit(int code, params string[] lines) => new(LocalBrokerCommandOutcome.Exited, code, lines);

    public IReadOnlyList<string> VerbsOf(LocalBrokerDefinition broker) => Calls.Where(c => c.Project == broker.Project).Select(c => c.Verb).ToList();

    public async Task<LocalBrokerCommandResult> RunComposeAsync(IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancellationToken)
    {
        var call = new FakeCall(arguments.ToArray(), limit);
        Calls.Enqueue(call);
        if (Override?.Invoke(call) is { } overridden) return await overridden;

        var broker = LocalBrokerDefinition.All.Single(b => b.Project == call.Project);
        lock (_running)
        {
            switch (call.Arguments[4])
            {
                case "start":
                    _running.Add(call.Project);
                    break;
                case "stop":
                case "down":
                    _running.Remove(call.Project);
                    break;
                case "ps":
                    var state = _running.Contains(call.Project) ? "running" : "created";
                    return Exit(0, broker.Services.Select(s => JsonSerializer.Serialize(new { Service = s, State = state })).ToArray());
            }
        }

        return Exit(0);
    }

    public Task<bool> BrokerAnswersAsync(int port, byte[] greeting, CancellationToken cancellationToken)
    {
        Probes.Enqueue(port);
        return Task.FromResult(Answers(port));
    }
}

/// <summary>
/// The command runner: <c>docker compose</c> with fixed arguments, never a shell, and what it reports when Docker is
/// absent, when the command fails and when it never ends. A fake <c>docker</c> script stands in for Docker.
/// </summary>
public class LocalBrokerCommandTests
{
    private static string NewFolder()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sbx-docker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string Script(string body)
    {
        if (OperatingSystem.IsWindows()) throw new PlatformNotSupportedException("The fake docker is a shell script.");
        var path = Path.Combine(NewFolder(), "docker");
        File.WriteAllText(path, "#!/bin/sh\n" + body + "\n");
        File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute);
        return path;
    }

    private static bool Ended(int pid)
    {
        try
        {
            using var process = Process.GetProcessById(pid);
            return process.HasExited;
        }
        catch (ArgumentException)
        {
            return true;
        }
    }

    [Fact]
    public void The_key_of_the_API_is_not_handed_to_the_docker_process()
    {
        var before = Environment.GetEnvironmentVariable("API_SECRET");
        Environment.SetEnvironmentVariable("API_SECRET", "the-key-of-this-launch");
        try
        {
            var info = DockerComposeRunner.StartInfo("/usr/bin/docker", ["-p", "x", "ps"]);

            Assert.True(!info.Environment.ContainsKey("API_SECRET"),
                "The per-launch key of the API stays in the API: docker, its plugins and its credential helpers do not receive it");
        }
        finally
        {
            Environment.SetEnvironmentVariable("API_SECRET", before);
        }
    }

    [Fact]
    public async Task The_command_is_docker_compose_with_fixed_arguments_and_no_text_of_a_request()
    {
        var log = Path.Combine(NewFolder(), "argv.log");
        var docker = Script($"for a in \"$@\"; do printf '%s\\n' \"$a\" >> '{log}'; done\necho '--' >> '{log}'");
        using var baseFactory = new ApiFactory();
        using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
            s.AddSingleton<ILocalBrokerCommandRunner>(new DockerComposeRunner(() => docker))));
        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Add("X-Api-Key", ApiFactory.TestApiSecret);
        client.DefaultRequestHeaders.Add("X-Request-Text", "request-sentinel-header");

        using var response = await client.PostAsJsonAsync("/api/local-brokers/rabbitmq?file=request-sentinel-query",
            new { licenseAccepted = true, project = "request-sentinel-body", arguments = new[] { "--privileged", "request-sentinel-array" } });
        await factory.Services.GetRequiredService<LocalBrokerService>().Pending(LocalBrokerDefinition.RabbitMq);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var compose = Path.Combine(baseFactory.DataPath, "local-brokers", "rabbitmq", "compose.yaml");
        var invocations = File.ReadAllText(log)
            .Split("--\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(i => i.Split('\n', StringSplitOptions.RemoveEmptyEntries))
            .ToArray();
        string[][] expected =
        [
            ["compose", "-p", "messaging-explorer-local-rabbitmq", "-f", compose, "pull"],
            ["compose", "-p", "messaging-explorer-local-rabbitmq", "-f", compose, "up", "--no-start"],
        ];
        Assert.True(expected.Length == invocations.Length && expected.Zip(invocations).All(p => p.First.SequenceEqual(p.Second)),
            "An add runs exactly docker compose pull, then up --no-start, with the fixed project and the compose file the app wrote; it ran: "
            + string.Join(" | ", invocations.Select(i => string.Join(' ', i))));
        Assert.DoesNotContain("request-sentinel", File.ReadAllText(log), StringComparison.Ordinal);
        Assert.DoesNotContain("--privileged", File.ReadAllText(log), StringComparison.Ordinal);
    }

    [Fact]
    public void The_process_is_started_without_a_shell_with_compose_first_and_each_argument_apart()
    {
        var info = DockerComposeRunner.StartInfo("/opt/docker/docker", ["a b; rm -rf /", "$(id)", "-f"]);

        Assert.Equal("/opt/docker/docker", info.FileName);
        Assert.False(info.UseShellExecute, "The command must never be started through a shell");
        Assert.Equal(string.Empty, info.Arguments);
        Assert.Equal(["compose", "a b; rm -rf /", "$(id)", "-f"], info.ArgumentList);
        Assert.True(info.RedirectStandardOutput && info.RedirectStandardError && info.RedirectStandardInput,
            "Output and error are drained and the input is closed, so the command can neither block on a full pipe nor wait for an answer");
    }

    [Fact]
    public async Task A_docker_that_is_not_there_is_reported_as_not_found()
    {
        var absent = await new DockerComposeRunner(() => null).RunComposeAsync(["ps"], TimeSpan.FromSeconds(5), CancellationToken.None);
        var missingFile = await new DockerComposeRunner(() => Path.Combine(NewFolder(), "docker"))
            .RunComposeAsync(["ps"], TimeSpan.FromSeconds(5), CancellationToken.None);

        Assert.Equal(LocalBrokerCommandOutcome.NotFound, absent.Outcome);
        Assert.Equal(LocalBrokerCommandOutcome.NotFound, missingFile.Outcome);
        Assert.Equal(LocalBrokerFailureKind.DockerNotFound, LocalBrokerFailure.Classify(missingFile, LocalBrokerDefinition.RabbitMq, isPull: true).Kind);
    }

    [Fact]
    public void Docker_is_looked_for_only_in_the_rooted_folders_of_the_path()
    {
        var empty = NewFolder();
        var withDocker = Path.GetDirectoryName(Script("exit 0"))!;
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, withDocker);

        Assert.Null(DockerComposeRunner.FindDocker(empty, isMac: false, isWindows: false));
        Assert.Null(DockerComposeRunner.FindDocker(null, isMac: false, isWindows: false));
        Assert.True(DockerComposeRunner.FindDocker(relative, isMac: false, isWindows: false) is null,
            "A relative folder of the PATH resolves against the current folder and must never be searched");
        Assert.Equal(Path.Combine(withDocker, "docker"),
            DockerComposeRunner.FindDocker(string.Join(Path.PathSeparator, empty, withDocker), isMac: false, isWindows: false));
    }

    [Fact]
    public async Task A_command_that_fails_answers_its_exit_code_and_its_lines_for_the_classification_only()
    {
        var docker = Script("echo 'some output'\necho 'Cannot connect to the Docker daemon at unix:///var/run/docker.sock. Is the docker daemon running?' >&2\nexit 1");

        var result = await new DockerComposeRunner(() => docker).RunComposeAsync(["pull"], TimeSpan.FromSeconds(30), CancellationToken.None);

        Assert.Equal(LocalBrokerCommandOutcome.Exited, result.Outcome);
        Assert.Equal(1, result.ExitCode);
        Assert.False(result.Succeeded);
        Assert.Contains("some output", result.Lines);
        Assert.Contains(result.Lines, l => l.StartsWith("Cannot connect to the Docker daemon", StringComparison.Ordinal));
        Assert.Equal(LocalBrokerFailureKind.DockerNotRunning, LocalBrokerFailure.Classify(result, LocalBrokerDefinition.RabbitMq, isPull: true).Kind);
    }

    [Fact]
    public async Task A_command_that_never_ends_is_killed_at_its_limit()
    {
        var pidFile = Path.Combine(NewFolder(), "pid");
        var docker = Script($"echo $$ > '{pidFile}'\nexec sleep 600");
        var clock = Stopwatch.StartNew();

        var result = await new DockerComposeRunner(() => docker).RunComposeAsync(["pull"], TimeSpan.FromSeconds(1), CancellationToken.None);

        Assert.Equal(LocalBrokerCommandOutcome.TimedOut, result.Outcome);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(15), $"A command past its limit must be killed, not waited for; it took {clock.Elapsed}");
        Assert.True(Ended(int.Parse(File.ReadAllText(pidFile).Trim())), "The command that did not end must be killed");
        Assert.Equal(LocalBrokerFailureKind.Timeout, LocalBrokerFailure.Classify(result, LocalBrokerDefinition.RabbitMq, isPull: true).Kind);
    }

    [Fact]
    public async Task The_caller_token_stops_a_command_and_kills_it()
    {
        var pidFile = Path.Combine(NewFolder(), "pid");
        var docker = Script($"echo $$ > '{pidFile}'\nexec sleep 600");
        using var cancel = new CancellationTokenSource(TimeSpan.FromSeconds(1));

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            new DockerComposeRunner(() => docker).RunComposeAsync(["pull"], TimeSpan.FromMinutes(5), cancel.Token));

        Assert.True(Ended(int.Parse(File.ReadAllText(pidFile).Trim())), "A command whose caller cancelled must be killed");
    }

    [Fact]
    public async Task A_port_answers_only_when_something_writes_back()
    {
        var runner = new DockerComposeRunner(() => null);
        using var closesAtOnce = new TcpListener(IPAddress.Loopback, 0);
        using var writesBack = new TcpListener(IPAddress.Loopback, 0);
        closesAtOnce.Start();
        writesBack.Start();
        var closedPort = ((IPEndPoint)closesAtOnce.LocalEndpoint).Port;
        var answeringPort = ((IPEndPoint)writesBack.LocalEndpoint).Port;
        var closing = Task.Run(async () => { using var socket = await closesAtOnce.AcceptSocketAsync(); });
        var answering = Task.Run(async () =>
        {
            using var socket = await writesBack.AcceptSocketAsync();
            await socket.ReceiveAsync(new byte[8], SocketFlags.None);
            await socket.SendAsync(new byte[] { 1 }, SocketFlags.None);
            await Task.Delay(500);
        });

        var accepted = await runner.BrokerAnswersAsync(closedPort, LocalBrokerDefinition.RabbitMq.Greeting, CancellationToken.None);
        var answered = await runner.BrokerAnswersAsync(answeringPort, LocalBrokerDefinition.RabbitMq.Greeting, CancellationToken.None);
        closesAtOnce.Stop();
        var refused = await runner.BrokerAnswersAsync(closedPort, LocalBrokerDefinition.RabbitMq.Greeting, CancellationToken.None);
        await Task.WhenAll(closing, answering);

        Assert.False(accepted, "A port that accepts and closes, as Docker's proxy does before the broker is up, is not an answer");
        Assert.True(answered, "A port that writes back after the greeting is a broker that answers");
        Assert.False(refused, "A port nobody listens on is not an answer");
    }
}
