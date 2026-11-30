using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.Net;
using System.Net.Sockets;

namespace ServiceBusExplorer.Api.LocalBrokers;

/// <summary>
/// Runs the <c>docker</c> executable with <c>compose</c> as its first argument, the arguments one by one in
/// <see cref="ProcessStartInfo.ArgumentList"/>, no shell, standard input closed, output and error drained.
/// </summary>
public sealed class DockerComposeRunner : ILocalBrokerCommandRunner
{
    /// <summary>The folders Docker Desktop installs the command to on macOS, where a desktop app's PATH lacks them.</summary>
    internal static readonly IReadOnlyList<string> MacFolders = ["/usr/local/bin", "/opt/homebrew/bin", "/Applications/Docker.app/Contents/Resources/bin"];

    private static readonly TimeSpan ProbeLimit = TimeSpan.FromSeconds(3);
    private static readonly TimeSpan KillWait = TimeSpan.FromSeconds(5);

    private readonly Func<string?> _findDocker;

    /// <summary>A runner that looks for <c>docker</c> on the PATH of this process, before each command.</summary>
    public DockerComposeRunner()
        : this(() => FindDocker(Environment.GetEnvironmentVariable("PATH"), OperatingSystem.IsMacOS(), OperatingSystem.IsWindows()))
    {
    }

    /// <summary>A runner that starts the executable <paramref name="findDocker"/> names; null is Docker not found.</summary>
    internal DockerComposeRunner(Func<string?> findDocker) => _findDocker = findDocker;

    /// <summary>
    /// The first <c>docker</c> in the rooted folders of <paramref name="path"/>, then, on macOS, in
    /// <see cref="MacFolders"/>; null when there is none. A relative folder of the PATH is never searched.
    /// </summary>
    internal static string? FindDocker(string? path, bool isMac, bool isWindows)
    {
        var name = isWindows ? "docker.exe" : "docker";
        var folders = (path ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(Path.IsPathRooted)
            .Concat(isMac ? MacFolders : []);
        return folders.Select(folder => Path.Combine(folder, name)).FirstOrDefault(File.Exists);
    }

    /// <summary>How <paramref name="docker"/> is started: <c>compose</c>, then each argument as it is, never through a shell, and without the key of the API in its environment.</summary>
    internal static ProcessStartInfo StartInfo(string docker, IReadOnlyList<string> arguments)
    {
        var info = new ProcessStartInfo(docker)
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
        };
        info.Environment.Remove("API_SECRET");
        info.ArgumentList.Add("compose");
        foreach (var argument in arguments)
            info.ArgumentList.Add(argument);
        return info;
    }

    /// <inheritdoc />
    public async Task<LocalBrokerCommandResult> RunComposeAsync(IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancellationToken)
    {
        var docker = _findDocker();
        if (docker is null) return LocalBrokerCommandResult.NotFound;

        using var process = new Process { StartInfo = StartInfo(docker, arguments) };
        var lines = new ConcurrentQueue<string>();
        process.OutputDataReceived += (_, e) => { if (e.Data is not null) lines.Enqueue(e.Data); };
        process.ErrorDataReceived += (_, e) => { if (e.Data is not null) lines.Enqueue(e.Data); };
        try
        {
            if (!process.Start()) return LocalBrokerCommandResult.NotFound;
        }
        catch (Win32Exception)
        {
            return LocalBrokerCommandResult.NotFound;
        }

        process.StandardInput.Close();
        process.BeginOutputReadLine();
        process.BeginErrorReadLine();

        using var limited = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limited.CancelAfter(limit);
        try
        {
            await process.WaitForExitAsync(limited.Token);
        }
        catch (OperationCanceledException)
        {
            await KillAsync(process);
            cancellationToken.ThrowIfCancellationRequested();
            return new LocalBrokerCommandResult(LocalBrokerCommandOutcome.TimedOut, -1, lines.ToArray());
        }

        return new LocalBrokerCommandResult(LocalBrokerCommandOutcome.Exited, process.ExitCode, lines.ToArray());
    }

    /// <inheritdoc />
    public async Task<bool> BrokerAnswersAsync(int port, byte[] greeting, CancellationToken cancellationToken)
    {
        using var probe = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        probe.CancelAfter(ProbeLimit);
        try
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, probe.Token);
            var stream = client.GetStream();
            await stream.WriteAsync(greeting, probe.Token);
            var answer = new byte[1];
            return await stream.ReadAsync(answer, probe.Token) > 0;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
        catch (Exception ex) when (ex is SocketException or IOException)
        {
            return false;
        }
    }

    private static async Task KillAsync(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return;
        }

        using var wait = new CancellationTokenSource(KillWait);
        try
        {
            await process.WaitForExitAsync(wait.Token);
        }
        catch (OperationCanceledException)
        {
            // ponytail: a process that outlives a kill for five seconds is left to the operating system.
        }
    }
}
