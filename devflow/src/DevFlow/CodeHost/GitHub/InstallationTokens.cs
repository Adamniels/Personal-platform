using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

using DevFlow.Settings;

namespace DevFlow.CodeHost.GitHub;

/// <summary>
/// The installation tokens the adapter asks GitHub for, on the one repository each is for. A read
/// token is asked for with read permissions alone, answered as a string, and kept in memory per
/// installation and repository until five minutes before it expires. A write key, an
/// <see cref="AppWriteToken"/>, is asked for by <see cref="ForWrite"/> with exactly its purpose's
/// permissions, is never kept, and is the only code here that makes one. Only the
/// <see cref="WritePurpose.PushCi"/> and <see cref="WritePurpose.MergeCi"/> keys ask for
/// <c>workflows</c>. What an installation has granted is read here too, as the app, and kept for
/// <see cref="GrantKept"/>, see <see cref="WorkflowsGranted"/>. Nothing is written anywhere or
/// printed. See "GitHub" and "The program's own writes" in
/// devflow/docs/devflow-architecture.md.
/// </summary>
internal sealed class InstallationTokens(IHttpClientFactory factory, GitHubSettings settings, TimeProvider time)
{
    /// <summary>How long before it expires a token is no longer used, so a read that starts with
    /// it ends before GitHub stops taking it.</summary>
    public static readonly TimeSpan Margin = TimeSpan.FromMinutes(5);

    /// <summary>Exactly what every read token asks for, each read. Its type has no other field.</summary>
    private static readonly Permissions ReadOnly = new(
        Contents: "read", PullRequests: "read", Issues: "read", Statuses: "read", Checks: "read", Metadata: "read");

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
    };

    /// <summary>How long what an installation has granted is kept before GitHub is asked again, so
    /// the settings page, read often, asks GitHub at most once in that time per installation, and a
    /// grant the owner accepted shows within it.</summary>
    public static readonly TimeSpan GrantKept = TimeSpan.FromMinutes(5);

    private readonly ConcurrentDictionary<(long Installation, long Repository), Kept> _kept = new();

    /// <summary>What each installation answered of its grants, found or not found, and when it was
    /// read.</summary>
    private readonly ConcurrentDictionary<long, (CodeHostResult<IReadOnlyDictionary<string, string>> Answer, DateTimeOffset ReadAt)> _grants = new();

    /// <summary>
    /// A token for reading <paramref name="repository"/>, kept or new. Not found when GitHub has no
    /// such installation, or the repository is not in it; unavailable for any other failure, with
    /// the time GitHub gives for a rate limit.
    /// </summary>
    public async Task<CodeHostResult<string>> For(Repository repository, CancellationToken cancellationToken)
    {
        var key = (repository.Installation, repository.Id);
        if (_kept.TryGetValue(key, out var kept) && time.GetUtcNow() < kept.ExpiresAt - Margin)
        {
            return new CodeHostResult<string>.Found(kept.Value);
        }

        switch (await Ask(repository, ReadOnly, cancellationToken))
        {
            case CodeHostResult<TokenAnswer>.Found found:
                _kept[key] = new Kept(found.Value.Token, found.Value.ExpiresAt);
                return new CodeHostResult<string>.Found(found.Value.Token);
            case CodeHostResult<TokenAnswer>.NotFound:
                return new CodeHostResult<string>.NotFound();
            case CodeHostResult<TokenAnswer>.Unavailable unavailable:
                return new CodeHostResult<string>.Unavailable(unavailable.RetryAt);
            default:
                throw new InvalidOperationException("not a result");
        }
    }

    /// <summary>
    /// A new key for the app to write to <paramref name="repository"/> for
    /// <paramref name="purpose"/>, asked for with that purpose's permissions alone, see
    /// <see cref="WritePermissions.For"/>, and never kept: each call asks GitHub for its own, so a
    /// push key handed to one worker is never another's. No write key is used to read, but for the
    /// <see cref="WritePurpose.RerunCi"/> key reading a commit's workflow runs, which needs Actions
    /// the read token never asks for.
    /// Not found when the installation is gone, the repository is not in it, or it has not granted
    /// what the purpose needs; unavailable for any other failure.
    /// </summary>
    public async Task<CodeHostResult<AppWriteToken>> ForWrite(Repository repository, WritePurpose purpose, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        return await Ask(repository, WritePermissions.For(purpose), cancellationToken) switch
        {
            CodeHostResult<TokenAnswer>.Found found => new CodeHostResult<AppWriteToken>.Found(
                new AppWriteToken(found.Value.Token, repository, purpose, found.Value.ExpiresAt)),
            CodeHostResult<TokenAnswer>.NotFound => new CodeHostResult<AppWriteToken>.NotFound(),
            CodeHostResult<TokenAnswer>.Unavailable unavailable => new CodeHostResult<AppWriteToken>.Unavailable(unavailable.RetryAt),
            _ => throw new InvalidOperationException("not a result"),
        };
    }

    /// <summary>
    /// Whether the installation of <paramref name="repository"/> has granted <c>workflows</c>
    /// <c>write</c>, read from <see cref="Grants"/>: <c>read</c> or nothing is false.
    /// </summary>
    public async Task<CodeHostResult<bool>> WorkflowsGranted(Repository repository, CancellationToken cancellationToken) =>
        Granting(await Grants(repository, cancellationToken), "workflows");

    /// <summary>
    /// Whether the installation of <paramref name="repository"/> has granted <c>actions</c>
    /// <c>write</c>, which the <see cref="WritePurpose.RerunCi"/> key asks for, read from the same
    /// <see cref="Grants"/> as <see cref="WorkflowsGranted"/>: <c>read</c> or nothing is false.
    /// </summary>
    public async Task<CodeHostResult<bool>> ActionsGranted(Repository repository, CancellationToken cancellationToken) =>
        Granting(await Grants(repository, cancellationToken), "actions");

    /// <summary>Whether <paramref name="grants"/> hold <paramref name="permission"/> at
    /// <c>write</c>, or the failure they are.</summary>
    private static CodeHostResult<bool> Granting(CodeHostResult<IReadOnlyDictionary<string, string>> grants, string permission) => grants switch
    {
        CodeHostResult<IReadOnlyDictionary<string, string>>.Found found =>
            new CodeHostResult<bool>.Found(found.Value.TryGetValue(permission, out var level) && level == "write"),
        CodeHostResult<IReadOnlyDictionary<string, string>>.NotFound => new CodeHostResult<bool>.NotFound(),
        CodeHostResult<IReadOnlyDictionary<string, string>>.Unavailable unavailable => new CodeHostResult<bool>.Unavailable(unavailable.RetryAt),
        _ => throw new InvalidOperationException("not a result"),
    };

    /// <summary>
    /// <c>GET /app/installations/{id}</c>, as the app: the <c>permissions</c> the installation of
    /// <paramref name="repository"/> granted, which hold only what it granted. Not found on
    /// <c>404</c>. An answer, found or not found, is kept for <see cref="GrantKept"/> per
    /// installation, so one read serves every grant asked of it in that time; a failure, or an
    /// answer without <c>permissions</c>, is unavailable and never kept, so the next read asks
    /// again.
    /// </summary>
    private async Task<CodeHostResult<IReadOnlyDictionary<string, string>>> Grants(Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var now = time.GetUtcNow();
        if (_grants.TryGetValue(repository.Installation, out var kept) && now - kept.ReadAt < GrantKept)
        {
            return kept.Answer;
        }

        var address = new Uri(string.Create(CultureInfo.InvariantCulture, $"app/installations/{repository.Installation}"), UriKind.Relative);
        using var request = GitHubHttp.Request(HttpMethod.Get, address, GitHubHttp.JsonMediaType);
        request.Headers.Authorization = new("Bearer", AppToken.Make(settings.ClientId, settings.PrivateKey, now));
        var answer = await GitHubHttp.Send(factory, request, cancellationToken);
        if (answer is null)
        {
            return new CodeHostResult<IReadOnlyDictionary<string, string>>.Unavailable(RetryAt: null);
        }

        if (answer.Status is not HttpStatusCode.NotFound && (int)answer.Status is < 200 or > 299)
        {
            return GitHubHttp.Failure<IReadOnlyDictionary<string, string>>(answer, time);
        }

        CodeHostResult<IReadOnlyDictionary<string, string>> read;
        if (answer.Status is HttpStatusCode.NotFound)
        {
            read = new CodeHostResult<IReadOnlyDictionary<string, string>>.NotFound();
        }
        else if (Granted(answer.Body) is { } permissions)
        {
            read = new CodeHostResult<IReadOnlyDictionary<string, string>>.Found(permissions);
        }
        else
        {
            return new CodeHostResult<IReadOnlyDictionary<string, string>>.Unavailable(RetryAt: null);
        }

        _grants[repository.Installation] = (read, now);
        return read;
    }

    /// <summary>What an installation's answer says it granted, or null when it does not parse or
    /// holds no <c>permissions</c>.</summary>
    private static IReadOnlyDictionary<string, string>? Granted(byte[] body)
    {
        try
        {
            return JsonSerializer.Deserialize<InstallationAnswer>(body, Json)?.Permissions;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>An installation as GitHub answers one, of which only what it granted is read.</summary>
    private sealed record InstallationAnswer(IReadOnlyDictionary<string, string>? Permissions);

    /// <summary>
    /// <c>POST /app/installations/{id}/access_tokens</c> with <paramref name="permissions"/> and
    /// <c>repository_ids</c> holding the one repository, as the app. Not found on <c>404</c>, or
    /// on <c>422</c>, which GitHub answers when the repository is not in the installation or a
    /// permission asked for was not granted to it.
    /// </summary>
    private async Task<CodeHostResult<TokenAnswer>> Ask<TPermissions>(Repository repository, TPermissions permissions, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var address = new Uri(
            string.Create(CultureInfo.InvariantCulture, $"app/installations/{repository.Installation}/access_tokens"),
            UriKind.Relative);
        using var request = GitHubHttp.Request(HttpMethod.Post, address, GitHubHttp.JsonMediaType);
        request.Headers.Authorization = new("Bearer", AppToken.Make(settings.ClientId, settings.PrivateKey, time.GetUtcNow()));
        request.Content = JsonContent.Create(new TokenRequest<TPermissions>([repository.Id], permissions), options: Json);

        var answer = await GitHubHttp.Send(factory, request, cancellationToken);
        if (answer is null)
        {
            return new CodeHostResult<TokenAnswer>.Unavailable(RetryAt: null);
        }

        if (answer.Status is HttpStatusCode.NotFound or HttpStatusCode.UnprocessableEntity)
        {
            return new CodeHostResult<TokenAnswer>.NotFound();
        }

        // 201 Created, which GitHub documents; any other success is taken too.
        if ((int)answer.Status is < 200 or > 299)
        {
            return GitHubHttp.Failure<TokenAnswer>(answer, time);
        }

        TokenAnswer? token;
        try
        {
            token = JsonSerializer.Deserialize<TokenAnswer>(answer.Body, Json);
        }
        catch (JsonException)
        {
            token = null;
        }

        return token is null || token.Token.Length == 0
            ? new CodeHostResult<TokenAnswer>.Unavailable(RetryAt: null)
            : new CodeHostResult<TokenAnswer>.Found(token);
    }

    private sealed record TokenRequest<TPermissions>(IReadOnlyList<long> RepositoryIds, TPermissions Permissions);

    private sealed record Permissions(string Contents, string PullRequests, string Issues, string Statuses, string Checks, string Metadata);

    /// <summary>
    /// What a write key asks for: a permission the purpose does not need is null and left out of
    /// the request, so GitHub grants nothing for it. <c>workflows</c> is set by two purposes alone,
    /// <see cref="WritePurpose.PushCi"/> and <see cref="WritePurpose.MergeCi"/>, and <c>actions</c>
    /// by <see cref="WritePurpose.RerunCi"/> alone, each null for every other.
    /// </summary>
    private sealed record WritePermissions(
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Contents,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? PullRequests,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Issues,
        string Metadata,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Workflows = null,
        [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Actions = null)
    {
        /// <summary>Exactly what each purpose needs, see <see cref="WritePurpose"/>.</summary>
        public static WritePermissions For(WritePurpose purpose) => purpose switch
        {
            WritePurpose.Push => new(Contents: "write", PullRequests: null, Issues: null, Metadata: "read"),
            WritePurpose.PushCi => new(Contents: "write", PullRequests: null, Issues: null, Metadata: "read", Workflows: "write"),
            WritePurpose.Post => new(Contents: null, PullRequests: "write", Issues: "write", Metadata: "read"),
            WritePurpose.Merge => new(Contents: "write", PullRequests: "read", Issues: null, Metadata: "read"),
            WritePurpose.MergeCi => new(Contents: "write", PullRequests: null, Issues: null, Metadata: "read", Workflows: "write"),
            WritePurpose.Fetch => new(Contents: "read", PullRequests: null, Issues: null, Metadata: "read"),
            WritePurpose.RerunCi => new(Contents: null, PullRequests: null, Issues: null, Metadata: "read", Actions: "write"),
            _ => throw new ArgumentOutOfRangeException(nameof(purpose), purpose, "not a write purpose"),
        };
    }

    /// <summary>What GitHub answers, the fields read and no more.</summary>
    private sealed record TokenAnswer(string Token, DateTimeOffset ExpiresAt)
    {
        public override string ToString() => $"TokenAnswer {{ ExpiresAt = {ExpiresAt} }}";
    }

    /// <summary>A token kept, which prints when it expires and never itself.</summary>
    private sealed record Kept(string Value, DateTimeOffset ExpiresAt)
    {
        public override string ToString() => $"Kept {{ ExpiresAt = {ExpiresAt} }}";
    }
}