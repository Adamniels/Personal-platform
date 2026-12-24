namespace PlatformAuth;

/// <summary>
/// What a verified access token says. <see cref="AccountId"/> is the user id, always, the account
/// an agent token acts for included. Times are whole seconds since the epoch, as the core writes
/// them.
///
/// A user's token has a <see cref="FamilyId"/>, its session, and no <see cref="AgentKeyId"/> or
/// <see cref="Level"/>. An agent's token has those two and no <see cref="FamilyId"/>, since it
/// belongs to no browser session. <see cref="IsAgent"/> tells them apart.
/// </summary>
public sealed record Claims(
    Guid AccountId,
    Guid? FamilyId,
    Guid TokenId,
    long IssuedAt,
    long ExpiresAt,
    string KeyId,
    Guid? AgentKeyId = null,
    Level? Level = null)
{
    /// <summary>Whether this is an agent's token: one with a level.</summary>
    public bool IsAgent => Level is not null;
}