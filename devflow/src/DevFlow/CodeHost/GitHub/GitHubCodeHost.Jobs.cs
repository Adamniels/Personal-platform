using System.Globalization;
using System.Text.Json;

namespace DevFlow.CodeHost.GitHub;

/// <summary>
/// What handing out a job reads, as the app, with the read only token every read has: the
/// repository's default branch, which the job's branch is made from, and the app's bot, which a
/// worker commits as. See "Jobs" in devflow/README.md.
/// </summary>
public sealed partial class GitHubCodeHost
{
    /// <summary>The app's bot once read; it never changes while the app is the same.</summary>
    private Committer? _committer;

    /// <summary><c>GET /repos/{owner}/{repo}</c>, of which <c>default_branch</c> is read; an empty
    /// one is an answer that does not parse.</summary>
    public async Task<CodeHostResult<string>> DefaultBranch(Guid userId, Repository repository, CancellationToken cancellationToken) =>
        Map(
            await One<RepositoryInfoAnswer>(repository, Repo(repository), cancellationToken),
            answer => answer.DefaultBranch is { Length: > 0 } branch ? branch : throw new JsonException("no default branch"));

    /// <summary><c>GET /repos/{owner}/{repo}/git/ref/heads/{branch}</c>, of which the commit is
    /// read, the smallest answer that names it; each segment of the branch escaped, its slashes
    /// kept. A commit id that is not 40 or 64 lowercase hex digits is an answer that does not
    /// parse.</summary>
    public async Task<CodeHostResult<string>> BranchHead(Guid userId, Repository repository, string branch, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        var segments = string.Join('/', branch.Split('/').Select(Uri.EscapeDataString));
        return Map(
            await One<HeadRefAnswer>(repository, $"{Repo(repository)}/git/ref/heads/{segments}", cancellationToken),
            answer => answer.Object?.Sha is { } sha && CommitId().IsMatch(sha) ? sha : throw new JsonException("no commit id"));
    }

    /// <summary>A branch's ref as GitHub answers one, of which only the commit is read.</summary>
    private sealed record HeadRefAnswer(HeadRefObject? Object);

    /// <summary>What a branch's ref points at.</summary>
    private sealed record HeadRefObject(string? Sha);

    /// <summary>
    /// <c>GET /users/{slug}[bot]</c>, the app's bot, read once and kept: its login, and GitHub's
    /// no-reply address for it, <c>{id}+{login}@users.noreply.github.com</c>, which GitHub ties a
    /// commit to the bot by. An answer for another account than the one asked for is an answer that
    /// does not parse, and nothing is kept.
    /// </summary>
    public async Task<CodeHostResult<Committer>> AppCommitter(Guid userId, Repository repository, CancellationToken cancellationToken)
    {
        if (Volatile.Read(ref _committer) is { } kept)
        {
            return new CodeHostResult<Committer>.Found(kept);
        }

        var bot = $"{_settings.AppSlug}[bot]";
        var read = Map(await One<BotAnswer>(repository, $"users/{Escape(bot)}", cancellationToken), answer =>
            string.Equals(answer.Login, bot, StringComparison.OrdinalIgnoreCase) && answer.Id > 0
                ? new Committer(answer.Login, string.Create(CultureInfo.InvariantCulture, $"{answer.Id}+{answer.Login}@users.noreply.github.com"))
                : throw new JsonException("an account that is not the app's bot"));
        if (read is CodeHostResult<Committer>.Found { Value: var committer })
        {
            Volatile.Write(ref _committer, committer);
        }

        return read;
    }

    /// <summary>Whether the repository's installation has granted the app <c>workflows</c>
    /// <c>write</c>, read as the app and kept for five minutes, see
    /// <see cref="InstallationTokens.WorkflowsGranted"/>.</summary>
    public Task<CodeHostResult<bool>> WorkflowsGranted(Guid userId, Repository repository, CancellationToken cancellationToken) =>
        _tokens.WorkflowsGranted(repository, cancellationToken);

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/compare/{from}...{head}?per_page=1</c>, as the app: the files
    /// <paramref name="head"/> changed since the two parted, its first page holding every file
    /// GitHub lists, at most 300, and one commit, since the commits are not read. Each by its
    /// <c>filename</c>, and a renamed one by its <c>previous_filename</c> too, each path once, as
    /// <c>git diff --no-renames</c> lists them: a file moved out of a folder changed that folder.
    /// Anything but two full commit ids is never sent.
    /// </summary>
    public async Task<CodeHostResult<IReadOnlyList<string>>> ChangedFiles(Guid userId, Repository repository, string from, string head, CancellationToken cancellationToken)
    {
        if (!FullCommit(from) || !FullCommit(head))
        {
            throw new ArgumentException("a comparison is of two full commit ids");
        }

        return Map(
            await One<CompareAnswer>(repository, $"{Repo(repository)}/compare/{from}...{head}?per_page=1", cancellationToken),
            answer => (IReadOnlyList<string>)[.. (answer.Files ?? []).SelectMany(file => file switch
                {
                    { Filename: not { Length: > 0 } } => throw new JsonException("a file with no name"),
                    { PreviousFilename: { Length: > 0 } previous } => new[] { file.Filename, previous },
                    _ => new[] { file.Filename },
                })
                .Distinct(StringComparer.Ordinal).Take(ICodeHost.MostChangedFiles)]);
    }

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/compare/{commit}...{head}?per_page=1</c>, as the app: the head
    /// holds the commit when GitHub counts it <c>behind_by</c> none, nothing on the commit's side
    /// the head lacks. One commit a page, since only the count is read; an answer without it does
    /// not parse, and is never taken as holding. Anything but two full commit ids is never sent.
    /// </summary>
    public async Task<CodeHostResult<bool>> Holds(Guid userId, Repository repository, string head, string commit, CancellationToken cancellationToken)
    {
        if (!FullCommit(head) || !FullCommit(commit))
        {
            throw new ArgumentException("a comparison is of two full commit ids");
        }

        return Map(
            await One<HoldsAnswer>(repository, $"{Repo(repository)}/compare/{commit}...{head}?per_page=1", cancellationToken),
            answer => answer.BehindBy is { } behind ? behind == 0 : throw new JsonException("a comparison with no behind_by"));
    }

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/compare/{from}...{head}?per_page=1</c>, as the app: the commits
    /// GitHub counts the head <c>ahead_by</c>, those it has that <paramref name="from"/> does not. One
    /// commit a page, since only the count is read; an answer without it does not parse. Anything
    /// but two full commit ids is never sent.
    /// </summary>
    public async Task<CodeHostResult<int>> Ahead(Guid userId, Repository repository, string from, string head, CancellationToken cancellationToken)
    {
        if (!FullCommit(from) || !FullCommit(head))
        {
            throw new ArgumentException("a comparison is of two full commit ids");
        }

        return Map(
            await One<AheadAnswer>(repository, $"{Repo(repository)}/compare/{from}...{head}?per_page=1", cancellationToken),
            answer => answer.AheadBy is { } ahead and >= 0 ? ahead : throw new JsonException("a comparison with no ahead_by"));
    }

    /// <summary>
    /// <c>GET /repos/{owner}/{repo}/pulls/{number}/files?per_page=100</c>, as the app, paged to the
    /// end, at most 3000 files, GitHub's limit: each by its <c>filename</c>, and a renamed one's
    /// <c>previous_filename</c> beside it. A file with no name is an answer that does not parse,
    /// and a page that fails fails the whole, since a missing file could be the one that decides.
    /// </summary>
    public async Task<CodeHostResult<IReadOnlyList<ChangedFile>>> PullRequestFiles(Guid userId, Repository repository, int number, CancellationToken cancellationToken) =>
        Map(
            await List<IReadOnlyList<PullFileAnswer>, PullFileAnswer>(Invariant($"{Repo(repository)}/pulls/{number}/files?per_page=100"), page => page, AsApp(repository, cancellationToken)),
            files => (IReadOnlyList<ChangedFile>)[.. files.Select(file => new ChangedFile(
                file.Filename is { Length: > 0 } name ? name : throw new JsonException("a file with no name"),
                file.PreviousFilename is { Length: > 0 } previous ? previous : null))]);

    /// <summary>A full commit id, 40 or 64 lowercase hex digits.</summary>
    private static bool FullCommit(string? commit) =>
        commit is { Length: 40 or 64 } && commit.All(c => char.IsAsciiDigit(c) || c is >= 'a' and <= 'f');

    private sealed record CompareAnswer(IReadOnlyList<CompareFile>? Files);

    /// <summary>A file as a compare lists it: <c>previous_filename</c> only on a rename.</summary>
    private sealed record CompareFile(string? Filename, string? PreviousFilename = null);

    /// <summary>A comparison as <see cref="Holds"/> reads it: how many commits of the base's side
    /// the head lacks.</summary>
    private sealed record HoldsAnswer(int? BehindBy);

    /// <summary>A comparison as <see cref="Ahead"/> reads it: how many commits of the head's side
    /// the base lacks.</summary>
    private sealed record AheadAnswer(int? AheadBy);

    /// <summary>A file as GitHub lists it: <c>previous_filename</c> only on a rename.</summary>
    private sealed record PullFileAnswer(string? Filename, string? PreviousFilename = null);

    private sealed record RepositoryInfoAnswer(string DefaultBranch);

    private sealed record BotAnswer(string Login, long Id);
}