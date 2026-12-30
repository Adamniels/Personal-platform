using System.Collections.Concurrent;

namespace DevFlow.Reading;

/// <summary>
/// How long the fake mode holds each account's <c>GET /devflow/api/display</c> before it answers,
/// set by <c>PUT /devflow/api/fake/display-delay</c>: how a browser test makes Dev flow answer
/// Home late for its own account alone, so tests running at once on the shared stack are not
/// slowed. Registered only in the fake mode, so in the GitHub mode nothing is ever held. See "The
/// code host" in devflow/README.md.
/// </summary>
public sealed class FakeDisplayDelays
{
    /// <summary>The longest hold a test may ask for, the core's longest deadline.</summary>
    public const int MaxMilliseconds = 10_000;

    private readonly ConcurrentDictionary<Guid, int> holds = new();

    /// <summary>Holds <paramref name="userId"/>'s display answers for <paramref name="milliseconds"/>
    /// from now on, or no longer when it is 0.</summary>
    public void Set(Guid userId, int milliseconds)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(milliseconds);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(milliseconds, MaxMilliseconds);
        if (milliseconds == 0)
        {
            holds.TryRemove(userId, out _);
        }
        else
        {
            holds[userId] = milliseconds;
        }
    }

    /// <summary>How long <paramref name="userId"/>'s display answers are held.</summary>
    public TimeSpan For(Guid userId) =>
        holds.TryGetValue(userId, out var milliseconds) ? TimeSpan.FromMilliseconds(milliseconds) : TimeSpan.Zero;

    /// <summary>Waits as long as <paramref name="userId"/>'s answers are held, in real time, since
    /// it is the core's real deadline the hold is measured against.</summary>
    public Task Hold(Guid userId, CancellationToken cancellationToken) =>
        For(userId) is { } hold && hold > TimeSpan.Zero ? Task.Delay(hold, cancellationToken) : Task.CompletedTask;
}
