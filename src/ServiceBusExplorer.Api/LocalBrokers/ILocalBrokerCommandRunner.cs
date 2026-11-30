namespace ServiceBusExplorer.Api.LocalBrokers;

/// <summary>How a <c>docker compose</c> command ended.</summary>
public enum LocalBrokerCommandOutcome
{
    /// <summary>The command ran and ended by itself; its exit code says how.</summary>
    Exited,

    /// <summary>No <c>docker</c> executable was found, or it could not be started.</summary>
    NotFound,

    /// <summary>The command did not end within its limit and was killed.</summary>
    TimedOut,
}

/// <summary>
/// How a <c>docker compose</c> command ended, its exit code and the lines it wrote. The lines are used only to
/// classify a failure; they are never answered and never logged.
/// </summary>
public sealed record LocalBrokerCommandResult(LocalBrokerCommandOutcome Outcome, int ExitCode, IReadOnlyList<string> Lines)
{
    /// <summary>The answer when no <c>docker</c> executable could be started.</summary>
    public static LocalBrokerCommandResult NotFound { get; } = new(LocalBrokerCommandOutcome.NotFound, -1, []);

    /// <summary>True when the command ended by itself with exit code 0.</summary>
    public bool Succeeded => Outcome == LocalBrokerCommandOutcome.Exited && ExitCode == 0;
}

/// <summary>
/// Everything the local brokers ask outside this process: a <c>docker compose</c> command, and whether a broker
/// answers on a port of this computer. Tests replace it with a fake.
/// </summary>
public interface ILocalBrokerCommandRunner
{
    /// <summary>
    /// Runs <c>docker compose</c> with <paramref name="arguments"/> after <c>compose</c>, each one argument of the
    /// process, never through a shell. The command is killed when <paramref name="limit"/> passes, which answers
    /// <see cref="LocalBrokerCommandOutcome.TimedOut"/>, or when <paramref name="cancellationToken"/> is cancelled,
    /// which throws <see cref="OperationCanceledException"/>.
    /// </summary>
    Task<LocalBrokerCommandResult> RunComposeAsync(IReadOnlyList<string> arguments, TimeSpan limit, CancellationToken cancellationToken);

    /// <summary>
    /// True when something on <c>127.0.0.1:<paramref name="port"/></c> answers <paramref name="greeting"/> with at least
    /// one byte within a few seconds. A port that accepts and closes, as Docker's proxy does before the broker is up,
    /// is not an answer.
    /// </summary>
    Task<bool> BrokerAnswersAsync(int port, byte[] greeting, CancellationToken cancellationToken);
}
