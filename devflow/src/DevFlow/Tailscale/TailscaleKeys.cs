using System.Text;
using System.Text.RegularExpressions;

using Dapper;

using DevFlow.Link;
using DevFlow.Machines;

using PlatformData;

namespace DevFlow.Tailscale;

/// <summary>What <c>GET /devflow/api/tailscale-key</c> answers: whether a key is set and when it
/// was given, and never the key or any part of it.</summary>
/// <param name="Set">Whether the user has given one.</param>
/// <param name="GivenAt">When, null without one.</param>
public sealed record TailscaleKeyStatus(bool Set, DateTimeOffset? GivenAt)
{
    public static readonly TailscaleKeyStatus None = new(false, null);
}

/// <summary>What the machine's try slot is given, or why not.</summary>
public abstract record NodeKey
{
    private NodeKey()
    {
    }

    /// <summary>The key, with what the node is to add to it, and the copy's project's url, which
    /// the node serves.</summary>
    public sealed record Given(string Key, string Url) : NodeKey;

    /// <summary>The slot is no wanted try slot of the machine with a copy to start.</summary>
    public sealed record NoCopy : NodeKey;

    /// <summary>The user has given no key, or the copy has no url, which a copy asked for through
    /// its route always has: <paramref name="Why"/>.</summary>
    public sealed record Missing(string Why) : NodeKey;
}

/// <summary>
/// Each user's Tailscale key: the secret of an OAuth client of theirs, tagged <c>tag:try</c>, which
/// a machine is given to join the Tailscale node beside a copy of a feature to their network, so the
/// copy has an address of its own. One per user. Sealed in the vault under <see cref="Purpose"/>, as
/// the API key is, and <c>tailscale_keys</c> holds only that there is one and when it was given.
/// Every operation runs through the door as the user. The key leaves Dev flow only in
/// <see cref="ForNode"/>'s answer to a machine with a copy to start. See "The vault" and "Trying a
/// feature" in devflow/README.md.
/// </summary>
public sealed partial class TailscaleKeys(UserDb database, Vault vault, TimeProvider time)
{
    /// <summary>The vault's purpose the key is sealed under.</summary>
    public const string Purpose = "tailscale-key";

    /// <summary>What an OAuth client's secret begins with. An auth key, <c>tskey-auth-</c>, is
    /// refused: it carries no tag of its own choosing and runs out within 90 days.</summary>
    public const string Prefix = "tskey-client-";

    /// <summary>The tag the node advertises, which the OAuth client must own.</summary>
    public const string Tag = "tag:try";

    /// <summary>What the machine adds to the secret, so Tailscale makes a node that stays, whose
    /// name and certificate the node's state keeps, and that needs no approval.</summary>
    public const string NodeOptions = "?ephemeral=false&preauthorized=true";

    /// <summary>The longest text taken as a key, well past a real one's.</summary>
    public const int MaxLength = 256;

    /// <summary>Where a copy refused for want of a key says to give one.</summary>
    public const string WhereToGive = "Give Dev flow a Tailscale key under Connections on the Projects page, \"Tailscale, for trying features\", so a copy has an address of its own";

    /// <summary><paramref name="text"/> without the space around it, when it looks like an OAuth
    /// client's secret: <see cref="Prefix"/> followed by letters, digits and dashes, at most
    /// <see cref="MaxLength"/> characters. Null otherwise, an auth key among them. Dev flow does not
    /// ask Tailscale whether it works; a copy it is refused for fails saying so.</summary>
    public static string? AsKey(string? text)
    {
        var key = text?.Trim();
        return key is { Length: <= MaxLength } && KeyShape().IsMatch(key) ? key : null;
    }

    /// <summary>Seals <paramref name="key"/> as the user's Tailscale key, replacing any before it,
    /// given now, and answers the status it leaves.</summary>
    /// <exception cref="ArgumentException"><paramref name="key"/> does not look like a key, see
    /// <see cref="AsKey"/>.</exception>
    public async Task<TailscaleKeyStatus> Set(Guid userId, string key, CancellationToken cancellationToken)
    {
        var accepted = AsKey(key) ?? throw new ArgumentException("does not look like a Tailscale OAuth client's secret", nameof(key));
        var now = Now();
        await database.InUserTransaction(userId, async transaction =>
        {
            await vault.Put(transaction, userId, Purpose, Encoding.UTF8.GetBytes(accepted), cancellationToken);
            return await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                """
                INSERT INTO tailscale_keys (user_id, secret_purpose, given_at) VALUES (@userId, @purpose, @now)
                ON CONFLICT (user_id) DO UPDATE SET given_at = EXCLUDED.given_at
                """,
                new { userId, purpose = Purpose, now },
                transaction,
                cancellationToken: cancellationToken));
        }, cancellationToken);
        return new TailscaleKeyStatus(true, now);
    }

    /// <summary>The user's key as it stands now, without opening it.</summary>
    public async Task<TailscaleKeyStatus> Status(Guid userId, CancellationToken cancellationToken)
    {
        var given = await database.InUserTransaction(userId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<DateTime?>(new CommandDefinition(
            "SELECT given_at FROM tailscale_keys WHERE user_id = @userId",
            new { userId },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return given is { } at ? new TailscaleKeyStatus(true, GitHubLink.Utc(at)) : TailscaleKeyStatus.None;
    }

    /// <summary>Removes the user's key and its sealed secret. A node already joined stays in their
    /// network until they remove it there; no new one joins.</summary>
    public async Task Remove(Guid userId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, async transaction =>
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "DELETE FROM tailscale_keys WHERE user_id = @userId",
                new { userId },
                transaction,
                cancellationToken: cancellationToken));
            await vault.Delete(transaction, userId, Purpose, cancellationToken);
            return 0;
        }, cancellationToken);

    /// <summary>
    /// The key for the node beside the copy on <paramref name="caller"/>'s try slot
    /// <paramref name="slotId"/>, with <see cref="NodeOptions"/> added: only for a wanted try slot of
    /// that machine whose copy has not ended, the one method that opens it, so the key reaches only a
    /// machine that has a copy to start. Opened through the door as the machine's user, so the vault's
    /// binding refuses a key moved from another.
    /// </summary>
    public async Task<NodeKey> ForNode(MachineCaller caller, Guid slotId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return await database.InUserTransaction<NodeKey>(caller.UserId, async transaction =>
        {
            var copy = await transaction.Connection!.QuerySingleOrDefaultAsync<(Guid Id, string? Url)?>(new CommandDefinition(
                $"""
                SELECT c.id, c.url FROM worker_slots s
                JOIN copies c ON c.project_id = s.project_id AND c.machine_id = s.machine_id AND c.ended_at IS NULL
                WHERE s.id = @slotId AND s.machine_id = @machineId AND s.kind = '{Placements.WorkerSlots.Try}' AND s.wanted
                """,
                new { slotId, caller.MachineId },
                transaction,
                cancellationToken: cancellationToken));
            if (copy is not { } found)
            {
                return new NodeKey.NoCopy();
            }

            if (found.Url is not { } url)
            {
                return new NodeKey.Missing("the copy has no url to serve");
            }

            var given = await transaction.Connection!.ExecuteScalarAsync<bool>(new CommandDefinition(
                "SELECT EXISTS (SELECT 1 FROM tailscale_keys WHERE user_id = @userId)",
                new { caller.UserId },
                transaction,
                cancellationToken: cancellationToken));
            var sealedKey = given ? await vault.Get(transaction, caller.UserId, Purpose, cancellationToken) : null;
            return sealedKey is null
                ? new NodeKey.Missing(WhereToGive)
                : new NodeKey.Given(Encoding.UTF8.GetString(sealedKey) + NodeOptions, url);
        }, cancellationToken);
    }

    /// <summary>Now, as Postgres keeps it, to the microsecond.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    /// <summary><see cref="Prefix"/> and at least one more letter, digit or dash, nothing else: no
    /// <c>?</c>, which would carry options of its own past <see cref="NodeOptions"/>, and no space or
    /// line break, which would end up in the node's environment. <c>\z</c>, since <c>$</c> would let
    /// a trailing newline through.</summary>
    [GeneratedRegex(@"^tskey-client-[A-Za-z0-9-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex KeyShape();
}