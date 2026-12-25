using System.Buffers.Text;
using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

using Agents.Settings;

using PlatformAuth;

namespace Agents.Keys;

/// <summary>The token the core gave for a key, verified, and what it says.</summary>
/// <param name="Token">The token itself, sent to the services in <c>Authorization</c>. Never
/// logged and never stored outside this process's memory.</param>
/// <param name="Claims">Its claims, an agent's: the account, the key's id and its level.</param>
public sealed record AgentToken(string Token, Claims Claims);

/// <summary>What an exchange came to.</summary>
internal enum ExchangeOutcome
{
    /// <summary>A token, verified.</summary>
    Token,

    /// <summary>The core refused the key: it does not exist, was taken away or has expired.</summary>
    Refused,

    /// <summary>The core did not answer, or answered with something that is not a token.</summary>
    CoreDown,
}

/// <summary>
/// The exchange of a key at the core's <c>POST /auth/agent-token</c> for a five minute token, and
/// the tokens kept in memory, keyed by a SHA-256 hash of the key, until 30 seconds before each
/// expires. Neither the key nor the token is ever logged or stored anywhere else; a refusal and a
/// failure are cached never. See "The key" in agents/README.md.
/// </summary>
internal sealed partial class KeyExchange(
    IHttpClientFactory clients,
    KeyCache keys,
    TimeProvider clock,
    ILogger<KeyExchange> log)
{
    /// <summary>The named client the core is called with.</summary>
    public const string ClientName = "core";

    public const string Path = "/auth/agent-token";

    /// <summary>How long before its expiry a token stops being reused.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromSeconds(30);

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly ConcurrentDictionary<string, AgentToken> _tokens = new(StringComparer.Ordinal);

    /// <summary>Whether <paramref name="credentials"/>, what follows <c>Bearer</c>, has the form
    /// of an agent key, so that only those are taken to the core.</summary>
    public static bool LooksLikeAKey(string credentials) =>
        credentials.StartsWith("pak_", StringComparison.Ordinal)
        && credentials.Length > 4
        && credentials.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    /// <summary>The token for <paramref name="key"/>, kept or newly exchanged.</summary>
    public async Task<(ExchangeOutcome Outcome, AgentToken? Token)> Exchange(string key, CancellationToken cancellationToken)
    {
        var hash = Hash(key);
        var now = clock.GetUtcNow();
        if (_tokens.TryGetValue(hash, out var kept) && Usable(kept, now))
        {
            return (ExchangeOutcome.Token, kept);
        }

        var (outcome, token) = await Ask(key, now, cancellationToken);
        if (token is not null)
        {
            Forget(now);
            _tokens[hash] = token;
        }
        else
        {
            _tokens.TryRemove(hash, out _);
        }

        return (outcome, token);
    }

    private static bool Usable(AgentToken token, DateTimeOffset now) =>
        now < DateTimeOffset.FromUnixTimeSeconds(token.Claims.ExpiresAt) - Margin;

    /// <summary>Every kept token that can no longer be used, so keys used once are not kept forever.</summary>
    private void Forget(DateTimeOffset now)
    {
        foreach (var (hash, token) in _tokens)
        {
            if (!Usable(token, now))
            {
                _tokens.TryRemove(hash, out _);
            }
        }
    }

    private async Task<(ExchangeOutcome, AgentToken?)> Ask(string key, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string body;
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, Path);
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
            using var response = await clients.CreateClient(ClientName).SendAsync(request, cancellationToken);
            if (response.StatusCode == HttpStatusCode.Unauthorized)
            {
                LogRefused(log);
                return (ExchangeOutcome.Refused, null);
            }

            if (response.StatusCode != HttpStatusCode.OK)
            {
                LogCoreFailed(log, $"it answered {(int)response.StatusCode}");
                return (ExchangeOutcome.CoreDown, null);
            }

            body = await response.Content.ReadAsStringAsync(cancellationToken);
        }
        catch (Exception failed) when (failed is HttpRequestException or TaskCanceledException && !cancellationToken.IsCancellationRequested)
        {
            // The exception's type only: a message could hold what was sent.
            LogCoreFailed(log, failed.GetType().Name);
            return (ExchangeOutcome.CoreDown, null);
        }

        var verified = await Verify(body, now, cancellationToken);
        if (verified is null)
        {
            LogCoreFailed(log, "its answer held no token that verifies as an agent's");
            return (ExchangeOutcome.CoreDown, null);
        }

        return (ExchangeOutcome.Token, verified);
    }

    /// <summary>The token in the core's answer, verified with the core's key set, or null.</summary>
    private async Task<AgentToken?> Verify(string body, DateTimeOffset now, CancellationToken cancellationToken)
    {
        string? token;
        try
        {
            using var json = JsonDocument.Parse(body);
            token = json.RootElement.TryGetProperty("access_token", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }

        if (token is null || KeyId(token) is not { } keyId || await keys.FindAsync(keyId, cancellationToken) is not { } publicKey)
        {
            return null;
        }

        try
        {
            var claims = TokenVerifier.Verify(token, new Dictionary<string, NSec.Cryptography.PublicKey>(StringComparer.Ordinal) { [keyId] = publicKey }, now.ToUnixTimeSeconds());
            return claims.IsAgent ? new AgentToken(token, claims) : null;
        }
        catch (Refused)
        {
            return null;
        }
    }

    /// <summary>The <c>kid</c> of the token's header, to find its key; the verifier checks it again.</summary>
    private static string? KeyId(string token)
    {
        var dot = token.IndexOf('.', StringComparison.Ordinal);
        if (dot <= 0)
        {
            return null;
        }

        try
        {
            using var header = JsonDocument.Parse(Base64Url.DecodeFromChars(token.AsSpan(0, dot)));
            return header.RootElement.ValueKind == JsonValueKind.Object
                && header.RootElement.TryGetProperty("kid", out var kid)
                && kid.ValueKind == JsonValueKind.String
                    ? kid.GetString()
                    : null;
        }
        catch (Exception unreadable) when (unreadable is FormatException or JsonException)
        {
            return null;
        }
    }

    private static string Hash(string key) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));

    [LoggerMessage(Level = LogLevel.Information, Message = "The core refused an agent key")]
    private static partial void LogRefused(ILogger logger);

    [LoggerMessage(Level = LogLevel.Warning, Message = "The core could not exchange an agent key: {Reason}")]
    private static partial void LogCoreFailed(ILogger logger, string reason);
}

internal static class KeyExchangeServiceCollectionExtensions
{
    public static IServiceCollection AddKeyExchange(this IServiceCollection services, AgentsSettings settings)
    {
        services.AddSingleton<KeyExchange>();
        services.AddHttpClient(KeyExchange.ClientName, client =>
            {
                client.BaseAddress = settings.CoreUrl;
                client.Timeout = KeyExchange.Timeout;
            })
            // The key is in the request's Authorization header; no header value is ever logged.
            .RedactLoggedHeaders(_ => true);
        return services;
    }
}