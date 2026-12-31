using System.Diagnostics;
using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace DevFlow.CodeHost;

/// <summary>
/// The fake's side of the app's writes, answered as GitHub answers them and kept in the account's
/// world, so the next read sees them. It issues its own keys, random, an hour long and recorded per
/// account, and takes a write only with one it issued for that account and repository and still
/// within its hour, refusing another as GitHub refuses a key it does not take; a key for another
/// purpose or repository is refused before anything is done, as the adapter refuses it. Every write
/// is recorded as the app's, by <see cref="AppLogin"/> with its key's purpose, see
/// <see cref="Writes"/>. Each repository also has a bare git repository of its own, in a temporary
/// folder, made when its clone address is first asked for, which a worker in a test fetches from
/// and pushes to for real, and which opening a pull request reads its branches from. See "The
/// fake" in devflow/README.md.
/// </summary>
public sealed partial class FakeCodeHost : IDisposable
{
    /// <summary>Who GitHub shows as the author of what the app writes, its slug and
    /// <c>[bot]</c>.</summary>
    public const string AppLogin = "devflow-fake[bot]";

    /// <summary>The no-reply address a worker commits as in the fake, in the form GitHub gives an
    /// app's bot, its id and its login.</summary>
    public const string AppEmail = "70000099+devflow-fake[bot]@users.noreply.github.com";

    /// <summary>What GitHub says with <c>404</c> for removing a label the issue does not carry.</summary>
    public const string LabelMissing = "Label does not exist";

    /// <summary>What GitHub says with <c>422</c> for a pull request it will not open.</summary>
    public const string ValidationFailed = "Validation Failed";

    /// <summary>How long a key the fake issues lasts, as GitHub's installation tokens do.</summary>
    public static readonly TimeSpan KeyLifetime = TimeSpan.FromHours(1);

    /// <summary>How long one git command may take before the fake gives up on it.</summary>
    private static readonly TimeSpan GitTimeout = TimeSpan.FromSeconds(30);

    /// <summary>A key the fake issued: the repository and purpose it is for, and when it ends.</summary>
    private sealed record IssuedKey(long Installation, long Repository, WritePurpose Purpose, DateTimeOffset ExpiresAt);

    /// <summary>Held while a bare repository is made, so two requests never make one twice.</summary>
    private readonly SemaphoreSlim _git = new(1, 1);

    /// <summary>The folder every bare repository of this fake is under, made with the first.</summary>
    private string? _gitRoot;

    /// <summary>Deletes the bare repositories with their folder.</summary>
    public void Dispose()
    {
        _git.Dispose();
        if (_gitRoot is { } root && Directory.Exists(root))
        {
            Directory.Delete(root, recursive: true);
        }
    }

    /// <summary>Unavailable when the account says so, not found for a repository the world does
    /// not hold, for a <see cref="WritePurpose.PushCi"/> or <see cref="WritePurpose.MergeCi"/> key
    /// its installation has not granted Workflows to write for, or a
    /// <see cref="WritePurpose.RerunCi"/> key it has not granted Actions to write for, as GitHub
    /// refuses a permission not granted; and otherwise a new key, recorded for the account and never
    /// given again.</summary>
    public Task<CodeHostResult<AppWriteToken>> ForWrite(Guid userId, Repository repository, WritePurpose purpose, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        lock (_changing)
        {
            var account = Of(userId);
            CodeHostResult<AppWriteToken> result;
            if (account.Unavailable)
            {
                result = new CodeHostResult<AppWriteToken>.Unavailable(RetryAt: null);
            }
            else if (Find(account.World, repository) is null
                || !Grants(account.World.Installations.First(installation => installation.Id == repository.Installation), purpose))
            {
                result = new CodeHostResult<AppWriteToken>.NotFound();
            }
            else
            {
                var value = $"fake_app_{Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20))}";
                var expiresAt = _time.GetUtcNow() + KeyLifetime;
                _accounts[userId] = account with
                {
                    Keys = account.Keys.SetItem(value, new IssuedKey(repository.Installation, repository.Id, purpose, expiresAt)),
                };
                result = new CodeHostResult<AppWriteToken>.Found(new AppWriteToken(value, repository, purpose, expiresAt));
            }

            return Task.FromResult(result);
        }
    }

    /// <summary>Whether <paramref name="installation"/> has granted what a key for
    /// <paramref name="purpose"/> asks for beyond what every installation grants.</summary>
    private static bool Grants(FakeInstallation installation, WritePurpose purpose) => purpose switch
    {
        WritePurpose.PushCi or WritePurpose.MergeCi => installation.Workflows == FakeInstallation.Write,
        WritePurpose.RerunCi => installation.GrantsActions,
        _ => true,
    };

    /// <summary>The repository and purpose the fake issued <paramref name="key"/> for to the
    /// account, or null when it issued no such key; for a test to check what a key handed out
    /// reaches.</summary>
    internal (long Installation, long Repository, WritePurpose Purpose)? Issued(Guid userId, string key) =>
        Of(userId).Keys.TryGetValue(key, out var issued) ? (issued.Installation, issued.Repository, issued.Purpose) : null;

    /// <summary>The <c>file://</c> address of the repository's bare git repository, made empty,
    /// with <c>main</c> as its default branch, the first time it is asked for, and the same one
    /// after, kept when a world is staged again. Not found for a repository the world does not
    /// hold, and unavailable when the account says so or git fails.</summary>
    public async Task<CodeHostResult<Uri>> CloneAddress(Guid userId, Repository repository, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var account = Of(userId);
        if (account.Unavailable)
        {
            return new CodeHostResult<Uri>.Unavailable(RetryAt: null);
        }

        if (Find(account.World, repository) is null)
        {
            return new CodeHostResult<Uri>.NotFound();
        }

        await _git.WaitAsync(cancellationToken);
        try
        {
            _gitRoot ??= Directory.CreateTempSubdirectory("devflow-fake-git-").FullName;
            var path = GitPath(userId, repository);
            if (!Directory.Exists(path))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                MakeEmptyRepository(path);
            }

            return new CodeHostResult<Uri>.Found(new Uri(path));
        }
        catch (IOException)
        {
            return new CodeHostResult<Uri>.Unavailable(RetryAt: null);
        }
        finally
        {
            _git.Release();
        }
    }

    /// <summary>The folders an empty bare repository has, as <c>git init --bare</c> makes them.</summary>
    private static readonly string[] EmptyFolders = ["objects/info", "objects/pack", "refs/heads", "refs/tags", "info"];

    /// <summary>An empty bare repository at <paramref name="path"/>, with <c>main</c> as the branch
    /// its <c>HEAD</c> names, written as <c>git init --bare --initial-branch=main</c> writes one,
    /// less its sample hooks, so making one starts no process. It is written beside the path and
    /// moved there whole, so a repository is never seen half made.</summary>
    private static void MakeEmptyRepository(string path)
    {
        var making = string.Create(CultureInfo.InvariantCulture, $"{path}.making-{Guid.NewGuid():N}");
        try
        {
            foreach (var folder in EmptyFolders)
            {
                Directory.CreateDirectory(Path.Combine(making, folder));
            }

            System.IO.File.WriteAllText(Path.Combine(making, "HEAD"), "ref: refs/heads/main\n");
            System.IO.File.WriteAllText(Path.Combine(making, "config"), "[core]\n\trepositoryformatversion = 0\n\tfilemode = true\n\tbare = true\n");
            Directory.Move(making, path);
        }
        finally
        {
            if (Directory.Exists(making))
            {
                Directory.Delete(making, recursive: true);
            }
        }
    }

    /// <summary>
    /// Makes a commit on <paramref name="branch"/> in the repository's git repository, as a worker's
    /// push would leave it, by <paramref name="committer"/>, on top of <paramref name="baseBranch"/>
    /// when it has a commit and as the first commit otherwise, with its tree unchanged but for
    /// <paramref name="files"/>, each path written with its text, so the commit changes them; and points
    /// the branch at it, and any open pull request from the branch at it too, as a push would. The
    /// fake worker's, so a test's chain has a branch to open a pull request from. Its id, or null when the repository is not the world's or git fails.
    /// </summary>
    internal async Task<string?> CommitOnBranch(Guid userId, Repository repository, string branch, string baseBranch, string message, Committer committer, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? files = null)
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        ArgumentNullException.ThrowIfNull(committer);
        if (await CloneAddress(userId, repository, cancellationToken) is not CodeHostResult<Uri>.Found)
        {
            return null;
        }

        await _git.WaitAsync(cancellationToken);
        try
        {
            // The branch is moved wherever it was, as a forced push would move it.
            var parent = await BranchCommit(userId, repository, baseBranch, cancellationToken);
            if (await Import(userId, repository, branch, parent is null ? [] : [parent], message, committer, force: true, cancellationToken, files) is not { } id)
            {
                return null;
            }

            // As GitHub does, an open pull request from the branch now has the commit as its head.
            Change(userId, account => Find(account.World, repository) is { } found
                ? account with
                {
                    World = WithRepository(account.World, repository, found with
                    {
                        PullRequests = [.. found.PullRequests.Select(pull => pull.HeadBranch == branch && pull.State == PullRequestState.Open ? pull with { HeadCommit = id } : pull)],
                    }),
                }
                : account);
            return id;
        }
        finally
        {
            _git.Release();
        }
    }

    /// <summary>
    /// A push by <paramref name="actor"/> of one commit on top of <paramref name="branch"/>, as
    /// <see cref="CommitOnBranch"/> makes it, and listed in the branch's changes as that push, as
    /// GitHub lists one: what a test stages to move a branch, such as the default branch moving on
    /// under a feature. Its id, or null when the repository is not the world's or git fails.
    /// </summary>
    internal async Task<string?> Push(Guid userId, Repository repository, string branch, string message, string actor, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(actor);
        var before = await BranchCommit(userId, repository, branch, cancellationToken);
        if (await CommitOnBranch(userId, repository, branch, branch, message, new Committer(actor, $"{actor}@users.noreply.github.com"), cancellationToken) is not { } after)
        {
            return null;
        }

        var at = _time.GetUtcNow();
        Change(userId, account => Find(account.World, repository) is { } found
            ? account with
            {
                World = WithRepository(account.World, repository, found with
                {
                    Activity = [.. found.Activity ?? [], new FakeActivity(
                        (found.Activity ?? []).Select(each => each.Id).DefaultIfEmpty(0).Max() + 1,
                        branch, before ?? new string('0', after.Length), after, at, ActivityKind.Push, actor)],
                }),
            }
            : account);
        return after;
    }

    /// <summary>
    /// A merge commit on <paramref name="branch"/> in the repository's git repository, as a conflict
    /// job's worker pushes one: by <paramref name="committer"/>, with <paramref name="from"/>, the
    /// commit the branch must be at, and <paramref name="other"/> as its parents, in that order, and
    /// the tree of <paramref name="from"/>, the fake's commits never changing one; the branch moved
    /// to it only from <paramref name="from"/>, and the push listed in its changes as the app's, as
    /// GitHub lists a push with the app's key. Its id, or null when the repository is not the
    /// world's, the branch is elsewhere, either commit is missing or git fails.
    /// </summary>
    internal async Task<string?> MergeOnBranch(Guid userId, Repository repository, string branch, string from, string other, string message, Committer committer, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        ArgumentNullException.ThrowIfNull(committer);
        if (await BranchCommit(userId, repository, branch, cancellationToken) != from
            || !await HasCommit(userId, repository, other, cancellationToken))
        {
            return null;
        }

        string merge;
        await _git.WaitAsync(cancellationToken);
        try
        {
            // Read again under the lock, so the branch is still where the merge goes on top of.
            if (await BranchCommit(userId, repository, branch, cancellationToken) != from
                || await Import(userId, repository, branch, [from, other], message, committer, force: false, cancellationToken) is not { } made)
            {
                return null;
            }

            merge = made;
        }
        finally
        {
            _git.Release();
        }

        var at = _time.GetUtcNow();
        Change(userId, account => Find(account.World, repository) is { } found
            ? account with
            {
                World = WithRepository(account.World, repository, found with
                {
                    Activity = [.. found.Activity ?? [], new FakeActivity(
                        (found.Activity ?? []).Select(each => each.Id).DefaultIfEmpty(0).Max() + 1,
                        branch, from, merge, at, ActivityKind.Push, AppLogin)],
                    // As GitHub does, an open pull request from the branch now has the merge as its head.
                    PullRequests = [.. found.PullRequests.Select(pull => pull.HeadBranch == branch && pull.State == PullRequestState.Open ? pull with { HeadCommit = merge } : pull)],
                }),
            }
            : account);
        return merge;
    }

    /// <summary>Whether the repository's git repository holds the commit with the full id
    /// <paramref name="commit"/>; false before its git repository is made, and for anything that is
    /// not a full id, so nothing else reaches git as an argument. A commit kept loose, as the fake's
    /// own and a small push's are, is read where git keeps it, with no process; git is asked about
    /// anything else, such as an object packed away or a tag.</summary>
    internal async Task<bool> HasCommit(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        if (_gitRoot is null || !FullId().IsMatch(commit) || !Directory.Exists(GitPath(userId, repository)))
        {
            return false;
        }

        if (await IsLooseCommit(GitPath(userId, repository), commit, cancellationToken))
        {
            return true;
        }

        return (await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "cat-file", "-e", $"{commit}^{{commit}}")).Exit == 0;
    }

    /// <summary>How a loose commit's content starts: its type and the space before its size.</summary>
    private static readonly byte[] LooseCommit = "commit "u8.ToArray();

    /// <summary>Whether the object <paramref name="id"/> is kept loose in the bare repository at
    /// <paramref name="gitDir"/> as a commit: its file, compressed with zlib, starts with the type
    /// <c>commit</c>. Git writes a loose object whole and moves it into place, so one there is
    /// complete.</summary>
    private static async Task<bool> IsLooseCommit(string gitDir, string id, CancellationToken cancellationToken)
    {
        var path = Path.Combine(gitDir, "objects", id[..2], id[2..]);
        try
        {
            await using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            await using var inflated = new ZLibStream(file, CompressionMode.Decompress);
            var header = new byte[LooseCommit.Length];
            await inflated.ReadExactlyAsync(header, cancellationToken);
            return header.AsSpan().SequenceEqual(LooseCommit);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            // Not kept loose, packed away meanwhile, or not an object git wrote.
            return false;
        }
    }

    /// <summary>As GitHub reads a commit: unavailable when the account says so, not found for a
    /// repository the world does not hold or a commit its git repository does not; otherwise its
    /// subject and its committer's date, from git.</summary>
    public async Task<CodeHostResult<CommitSummary>> Commit(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        var account = Of(userId);
        if (account.Unavailable)
        {
            return new CodeHostResult<CommitSummary>.Unavailable(RetryAt: null);
        }

        if (Find(account.World, repository) is null || !await HasCommit(userId, repository, commit, cancellationToken))
        {
            return new CodeHostResult<CommitSummary>.NotFound();
        }

        var (exit, output) = await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "log", "-1", "--format=%cI%n%s", commit);
        var lines = output.Split('\n', 2);
        return exit == 0 && lines.Length == 2 && DateTimeOffset.TryParse(lines[0], System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var at)
            ? new CodeHostResult<CommitSummary>.Found(new CommitSummary(lines[1].Trim(), at))
            : new CodeHostResult<CommitSummary>.Unavailable(RetryAt: null);
    }

    /// <summary>The paths <paramref name="head"/> changed since its merge base with
    /// <paramref name="from"/>, both commits its git repository holds, sorted; null when git
    /// fails.</summary>
    private async Task<IReadOnlyList<string>?> DiffNames(Guid userId, Repository repository, string from, string head, CancellationToken cancellationToken)
    {
        var (exit, output) = await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "diff", "--name-only", "--no-renames", $"{from}...{head}");
        return exit == 0
            ? [.. output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Order(StringComparer.Ordinal)]
            : null;
    }

    /// <summary>Whether <paramref name="ancestor"/> is <paramref name="commit"/> or one of its
    /// ancestors, both commits the repository's git repository holds; null when git fails.</summary>
    private async Task<bool?> IsAncestor(Guid userId, Repository repository, string ancestor, string commit, CancellationToken cancellationToken) =>
        (await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "merge-base", "--is-ancestor", ancestor, commit)).Exit switch
        {
            0 => true,
            1 => false,
            _ => null,
        };

    /// <summary>The parents of the commit with the full id <paramref name="commit"/> in the
    /// repository's git repository, first parent first; empty when it holds no such commit.</summary>
    internal async Task<IReadOnlyList<string>> Parents(Guid userId, Repository repository, string commit, CancellationToken cancellationToken)
    {
        if (_gitRoot is null || !FullId().IsMatch(commit) || !Directory.Exists(GitPath(userId, repository)))
        {
            return [];
        }

        // One process: rev-list fails for a commit the repository does not hold.
        var (exit, output) = await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "rev-list", "--parents", "-n", "1", $"{commit}^{{commit}}");
        return exit == 0 ? [.. output.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Skip(1)] : [];
    }

    [System.Text.RegularExpressions.GeneratedRegex("^(?:[0-9a-f]{40}|[0-9a-f]{64})$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex FullId();

    /// <summary>
    /// Puts <paramref name="content"/> at <paramref name="path"/> on <paramref name="branch"/> in
    /// the repository's world, replacing a file there, so <see cref="File"/> answers it: what a
    /// worker's push of its pictures to <c>pr-screenshots</c> leaves for the page to read, for the
    /// fake worker. False when the world does not hold the repository.
    /// </summary>
    public bool PutFile(Guid userId, Repository repository, string path, string branch, byte[] content)
    {
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(content);
        lock (_changing)
        {
            var account = Of(userId);
            if (Find(account.World, repository) is not { } found)
            {
                return false;
            }

            var files = found.Files.Where(file => file.Path != path || file.Branch != branch).Append(new FakeFile(path, branch, [.. content])).ToList();
            _accounts[userId] = account with { World = WithRepository(account.World, repository, found with { Files = files }) };
            return true;
        }
    }

    /// <summary>Whether the repository's git repository has <paramref name="branch"/>, with a
    /// commit; false before its git repository is made.</summary>
    internal async Task<bool> HasBranch(Guid userId, Repository repository, string branch, CancellationToken cancellationToken) =>
        await BranchCommit(userId, repository, branch, cancellationToken) is not null;

    /// <summary>Refused with <c>422</c> unless both branches are in the repository's git
    /// repository and no open pull request is already from the head into the base, as GitHub
    /// refuses; otherwise opened by the app with the next number, its head the branch's commit.</summary>
    public async Task<WriteResult<PullRequest>> OpenPullRequest(Guid userId, AppWriteToken token, Repository repository, string headBranch, string baseBranch, string title, string body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Post, repository);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        var head = await BranchCommit(userId, repository, headBranch, cancellationToken);
        var hasBase = await BranchCommit(userId, repository, baseBranch, cancellationToken) is not null;
        return AsApp<WriteResult<PullRequest>>(userId, token, repository, Unavailable<PullRequest>(), Refused<PullRequest>, found =>
        {
            if (head is null || !hasBase || found.PullRequests.Any(pull =>
                pull.State == PullRequestState.Open && pull.HeadBranch == headBranch && pull.BaseBranch == baseBranch))
            {
                return (Refused<PullRequest>(StatusCodes.Status422UnprocessableEntity, ValidationFailed), null, null);
            }

            var number = NextNumber(found);
            var pull = new PullRequest(number, title, AppLogin, [], head, headBranch, baseBranch, Draft: false, body,
                WebAddress(found, $"pull/{number}"), _time.GetUtcNow(), PullRequestState.Open);
            return (new WriteResult<PullRequest>.Written(pull), found with { PullRequests = [.. found.PullRequests, pull] },
                new FakeWrite("pull_request", repository.Id, number, head, null, body, AppLogin, Post, Title: title, Head: headBranch, Base: baseBranch));
        });
    }

    /// <summary>Refused with <c>404</c> for a number with no pull request; otherwise its body
    /// replaced, whatever its state, as GitHub edits one, and recorded as
    /// <c>pull_request_edited</c>.</summary>
    public Task<WriteResult<PullRequest>> EditPullRequestBody(Guid userId, AppWriteToken token, Repository repository, int number, string body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Post, repository);
        ArgumentNullException.ThrowIfNull(body);
        return Task.FromResult(AsApp<WriteResult<PullRequest>>(userId, token, repository, Unavailable<PullRequest>(), Refused<PullRequest>, found =>
        {
            if (found.PullRequests.FirstOrDefault(pull => pull.Number == number) is not { } pull)
            {
                return (Refused<PullRequest>(StatusCodes.Status404NotFound, NotFoundMessage), null, null);
            }

            var edited = pull with { Body = body, UpdatedAt = _time.GetUtcNow() };
            return (new WriteResult<PullRequest>.Written(edited), found with { PullRequests = [.. found.PullRequests.Select(each => each.Number == number ? edited : each)] },
                new FakeWrite("pull_request_edited", repository.Id, number, null, null, body, AppLogin, Post));
        }));
    }

    /// <summary>Refused with <c>404</c> for a number with neither a pull request, an issue nor a
    /// conversation; otherwise posted by the app at the end of the conversation.</summary>
    public Task<WriteResult<Comment>> CommentOnIssue(Guid userId, AppWriteToken token, Repository repository, int number, string body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Post, repository);
        ArgumentNullException.ThrowIfNull(body);
        return Task.FromResult(AsApp<WriteResult<Comment>>(userId, token, repository, Unavailable<Comment>(), Refused<Comment>, found =>
        {
            if (!Holds(found, number))
            {
                return (Refused<Comment>(StatusCodes.Status404NotFound, NotFoundMessage), null, null);
            }

            var (changed, comment) = WithComment(found, number, AppLogin, body);
            return (new WriteResult<Comment>.Written(comment), changed,
                new FakeWrite("comment", repository.Id, number, null, null, body, AppLogin, Post));
        }));
    }

    /// <summary>Refused with <c>404</c> for a number with neither a pull request nor an issue;
    /// otherwise the label is added, unless it is there already, as GitHub adds.</summary>
    public Task<WriteResult<IReadOnlyList<string>>> AddLabel(Guid userId, AppWriteToken token, Repository repository, int number, string label, CancellationToken cancellationToken) =>
        Label(userId, token, repository, number, label, add: true);

    /// <summary>Refused with <c>404</c> for a number with neither a pull request nor an issue, or
    /// a label it does not carry, <see cref="LabelMissing"/>; otherwise the label is taken off.</summary>
    public Task<WriteResult<IReadOnlyList<string>>> RemoveLabel(Guid userId, AppWriteToken token, Repository repository, int number, string label, CancellationToken cancellationToken) =>
        Label(userId, token, repository, number, label, add: false);

    /// <summary>Refused with <c>404</c> for a number with no issue, a pull request's included, as
    /// the world holds them; otherwise the issue is closed, or opened again, by the app, as it
    /// already was included, and recorded as <c>issue_closed</c> or <c>issue_opened</c>. Closing an
    /// open one keeps the time, as <see cref="FakeIssue.ClosedAt"/>, and opening it clears it.</summary>
    public Task<WriteResult<Issue>> SetIssueState(Guid userId, AppWriteToken token, Repository repository, int number, bool open, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Post, repository);
        return Task.FromResult(AsApp<WriteResult<Issue>>(userId, token, repository, Unavailable<Issue>(), Refused<Issue>, found =>
        {
            if (found.Issues.FirstOrDefault(issue => issue.Number == number) is not { } issue)
            {
                return (Refused<Issue>(StatusCodes.Status404NotFound, NotFoundMessage), null, null);
            }

            return (new WriteResult<Issue>.Written(new Issue(issue.Number, issue.Title, issue.Author, issue.Labels, issue.Body, issue.Url, issue.CreatedAt, IsPullRequest: false)),
                found with { Issues = [.. found.Issues.Select(each => each.Number == number ? each with { Open = open, ClosedAt = open ? null : each.Open ? _time.GetUtcNow() : each.ClosedAt } : each)] },
                new FakeWrite(open ? "issue_opened" : "issue_closed", repository.Id, number, null, null, null, AppLogin, Post));
        }));
    }

    /// <summary>Opened by the app with the next number and the labels, open, blocked by nothing and
    /// never edited, in the world's issues.</summary>
    public Task<WriteResult<Issue>> OpenIssue(Guid userId, AppWriteToken token, Repository repository, string title, string body, IReadOnlyList<string> labels, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Post, repository);
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(labels);
        return Task.FromResult(AsApp<WriteResult<Issue>>(userId, token, repository, Unavailable<Issue>(), Refused<Issue>, found =>
        {
            var number = NextNumber(found);
            var issue = new FakeIssue(number, title, AppLogin, [.. labels.Distinct(StringComparer.Ordinal)], body, WebAddress(found, $"issues/{number}"), _time.GetUtcNow(), Open: true, BlockedBy: [], Edits: []);
            return (new WriteResult<Issue>.Written(new Issue(issue.Number, issue.Title, issue.Author, issue.Labels, issue.Body, issue.Url, issue.CreatedAt, IsPullRequest: false)),
                found with { Issues = [.. found.Issues, issue] },
                new FakeWrite("issue", repository.Id, number, null, null, body, AppLogin, Post, Title: title));
        }));
    }

    /// <summary>As the owner's <see cref="Merge"/>: refused with <c>404</c> for a pull request the
    /// world does not hold, not mergeable unless it is open, head moved unless its head is
    /// <paramref name="commit"/>, and otherwise merged, by the app, landing on its base as
    /// <see cref="WithMerge"/> says, with a merge commit in its git repository when it holds the
    /// base and the head, see <see cref="PrepareMerge"/>.</summary>
    public async Task<MergeResult> MergeAsApp(Guid userId, AppWriteToken token, Repository repository, int number, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Merge, repository);
        ArgumentNullException.ThrowIfNull(commit);
        var prepared = await PrepareMerge(userId, repository, number, commit, cancellationToken);
        var result = AsApp<MergeResult>(userId, token, repository, new MergeResult.Unavailable(RetryAt: null), (status, message) => new MergeResult.Refused(status, message), found =>
        {
            if (found.PullRequests.FirstOrDefault(pull => pull.Number == number) is not { } pull)
            {
                return (new MergeResult.Refused(StatusCodes.Status404NotFound, NotFoundMessage), null, null);
            }

            if (pull.State != PullRequestState.Open)
            {
                return (new MergeResult.NotMergeable(NotMergeableMessage), null, null);
            }

            if (!string.Equals(pull.HeadCommit, commit, StringComparison.Ordinal))
            {
                return (new MergeResult.HeadMoved(), null, null);
            }

            var (changed, mergeCommit) = WithMerge(found, number, AppLogin, prepared?.Commit);
            return (new MergeResult.Merged(mergeCommit), changed,
                new FakeWrite("merge", repository.Id, number, commit, "merge", null, AppLogin, "merge"));
        });
        if (result is MergeResult.Merged && prepared is not null)
        {
            await Land(userId, repository, prepared, cancellationToken);
        }

        return result;
    }

    /// <summary>What GitHub says with <c>404</c> for bringing in a base that is not there.</summary>
    public const string NoBase = "Base does not exist";

    /// <summary>What GitHub says with <c>404</c> for bringing in a head that is not there.</summary>
    public const string NoHead = "Head does not exist";

    /// <summary>
    /// As GitHub brings a branch in: unavailable when the account says so, refused with <c>401</c>
    /// for a key it did not issue for merging in this repository, with <c>404</c> for a repository
    /// the world does not hold or a base or head its git repository does not have; a conflict when
    /// the world lists the base among the repository's <see cref="FakeRepository.Conflicts"/>, since
    /// the fake's commits never change a tree and so never conflict by themselves; nothing to bring
    /// in when the base holds the head's commit already; and otherwise a merge commit in its git
    /// repository, with the base's tree, by GitHub's committer, with the base's commit and the
    /// head's as its parents, the base moved to it only from the commit it was made on. The merge is
    /// recorded as the app's write, <c>branch_merge</c>, with the merging key's purpose,
    /// <c>merge</c> or <c>merge_ci</c>, and listed
    /// in the base's changes as a push by the app, as GitHub lists one made through this endpoint.
    /// </summary>
    public async Task<BringInResult> BringIn(Guid userId, AppWriteToken token, Repository repository, string baseBranch, string head, string message, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(repository, WritePurpose.Merge, WritePurpose.MergeCi);
        ArgumentException.ThrowIfNullOrEmpty(baseBranch);
        ArgumentException.ThrowIfNullOrEmpty(head);
        ArgumentNullException.ThrowIfNull(message);
        var account = Of(userId);
        if (account.Unavailable)
        {
            return new BringInResult.Unavailable(RetryAt: null);
        }

        if (!TakesKey(account, token, repository))
        {
            return new BringInResult.Refused(StatusCodes.Status401Unauthorized, BadCredentials);
        }

        if (Find(account.World, repository) is not { } found)
        {
            return new BringInResult.Refused(StatusCodes.Status404NotFound, NotFoundMessage);
        }

        var into = await BranchCommit(userId, repository, baseBranch, cancellationToken);
        var from = await BranchCommit(userId, repository, head, cancellationToken);
        if (into is null || from is null)
        {
            return new BringInResult.Refused(StatusCodes.Status404NotFound, into is null ? NoBase : NoHead);
        }

        if ((found.Conflicts ?? []).Contains(baseBranch, StringComparer.Ordinal))
        {
            return new BringInResult.Conflict();
        }

        string merge;
        await _git.WaitAsync(cancellationToken);
        try
        {
            if (await IsAncestor(userId, repository, from, into, cancellationToken) == true)
            {
                return new BringInResult.NothingToBringIn();
            }

            if (await BranchCommit(userId, repository, baseBranch, cancellationToken) != into
                || await Import(userId, repository, baseBranch, [into, from], message, MergeCommitter, force: false, cancellationToken) is not { } made)
            {
                return new BringInResult.Unavailable(RetryAt: null);
            }

            merge = made;
        }
        finally
        {
            _git.Release();
        }

        var at = _time.GetUtcNow();
        Change(userId, changed =>
        {
            changed = changed with
            {
                Writes = [.. changed.Writes, new FakeWrite("branch_merge", repository.Id, 0, merge, "merge", message, AppLogin, token.Purpose == WritePurpose.MergeCi ? "merge_ci" : "merge", Head: head, Base: baseBranch)],
            };
            if (Find(changed.World, repository) is not { } current)
            {
                return changed;
            }

            // As on GitHub, an open pull request from the branch now has the merge as its head.
            var activity = current.Activity ?? [];
            var id = activity.Select(each => each.Id).DefaultIfEmpty(0).Max() + 1;
            return changed with
            {
                World = WithRepository(changed.World, repository, current with
                {
                    Activity = [.. activity, new FakeActivity(id, baseBranch, into, merge, at, ActivityKind.Push, AppLogin)],
                    PullRequests = [.. current.PullRequests.Select(pull => pull.HeadBranch == baseBranch && pull.State == PullRequestState.Open ? pull with { HeadCommit = merge } : pull)],
                }),
            };
        });
        return new BringInResult.Merged(merge, from, into);
    }

    /// <summary>A merge commit made in git, not yet on its branch: the branch it goes on, the
    /// commit the branch was at, and the merge commit.</summary>
    private sealed record PreparedMerge(string Branch, string Before, string Commit);

    /// <summary>The committer GitHub names on a merge it makes.</summary>
    private static readonly Committer MergeCommitter = new("GitHub", "noreply@github.com");

    /// <summary>
    /// The merge commit of the pull request with the number, made in the repository's git
    /// repository as GitHub's merge makes one, but on no branch yet: when the git repository holds
    /// its base branch and <paramref name="head"/>, a commit with the base's tree, the fake's
    /// commits never changing one, by GitHub's committer, with the base's commit and the head as its
    /// parents. Null when it does not, which leaves the merge the world's alone, with a commit made
    /// up, as a test that never built anything has it. <see cref="Land"/> moves the base to it once
    /// the merge is made, so a build after it starts from the merge.
    /// </summary>
    private async Task<PreparedMerge?> PrepareMerge(Guid userId, Repository repository, int number, string head, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(repository);
        if (_gitRoot is null || !FullId().IsMatch(head) || !Directory.Exists(GitPath(userId, repository))
            || Find(Of(userId).World, repository) is not { } found
            || found.PullRequests.FirstOrDefault(pull => pull.Number == number) is not { } pull)
        {
            return null;
        }

        var into = pull.BaseBranch is { Length: > 0 } named ? named : found.Default;
        await _git.WaitAsync(cancellationToken);
        try
        {
            string[] who = ["-c", $"user.name={MergeCommitter.Name}", "-c", $"user.email={MergeCommitter.Email}", "--git-dir", GitPath(userId, repository)];
            if (await BranchCommit(userId, repository, into, cancellationToken) is not { } before)
            {
                return null;
            }

            // One process: commit-tree reads the base's tree itself, and fails when the head is
            // not a commit the repository holds.
            var message = string.Create(CultureInfo.InvariantCulture, $"Merge pull request #{number} from {pull.HeadBranch}");
            var merge = await Git(cancellationToken, [.. who, "commit-tree", $"{before}^{{tree}}", "-p", before, "-p", $"{head}^{{commit}}", "-m", message]);
            return merge.Exit == 0 && FullId().IsMatch(merge.Output.Trim()) ? new PreparedMerge(into, before, merge.Output.Trim()) : null;
        }
        finally
        {
            _git.Release();
        }
    }

    /// <summary>Moves the merge's branch to its merge commit, only from the commit it was made
    /// on.</summary>
    private async Task Land(Guid userId, Repository repository, PreparedMerge merge, CancellationToken cancellationToken)
    {
        await _git.WaitAsync(cancellationToken);
        try
        {
            await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "update-ref", $"refs/heads/{merge.Branch}", merge.Commit, merge.Before);
        }
        finally
        {
            _git.Release();
        }
    }

    /// <summary>
    /// As GitHub makes a branch: unavailable when the account says so, refused with <c>401</c> for
    /// a key the account's ledger does not hold for this repository and purpose, or with
    /// <c>404</c> for a repository the world does not hold; otherwise in the repository's git
    /// repository, at the commit <paramref name="from"/> is at, with <c>update-ref</c> told the
    /// branch must not be there, so one that is answers <see cref="BranchResult.Exists"/> and is
    /// never moved. A <paramref name="from"/> with no commit is given the fake's first commit
    /// first, by the app, as a real repository has one, which the fake worker does too. A name git
    /// does not take is refused with <c>422</c>. The branch made is recorded as the app's write,
    /// <c>branch</c>, with the push key's purpose, and listed in its changes as its creation by the
    /// app, after every change the repository lists.
    /// </summary>
    public async Task<BranchResult> MakeBranch(Guid userId, AppWriteToken token, Repository repository, string name, string from, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Push, repository);
        ArgumentException.ThrowIfNullOrEmpty(name);
        ArgumentException.ThrowIfNullOrEmpty(from);
        var account = Of(userId);
        if (account.Unavailable)
        {
            return new BranchResult.Unavailable(RetryAt: null);
        }

        if (!TakesKey(account, token, repository))
        {
            return new BranchResult.Refused(StatusCodes.Status401Unauthorized, BadCredentials);
        }

        if (await CloneAddress(userId, repository, cancellationToken) is not CodeHostResult<Uri>.Found)
        {
            return Find(Of(userId).World, repository) is null
                ? new BranchResult.Refused(StatusCodes.Status404NotFound, NotFoundMessage)
                : new BranchResult.Unavailable(RetryAt: null);
        }

        var head = await BranchCommit(userId, repository, from, cancellationToken)
            ?? await CommitOnBranch(userId, repository, from, from, "The first commit, by the fake", new Committer(AppLogin, AppEmail), cancellationToken);
        if (head is null)
        {
            return new BranchResult.Unavailable(RetryAt: null);
        }

        await _git.WaitAsync(cancellationToken);
        try
        {
            if (!PlainBranch().IsMatch(name) && (await Git(cancellationToken, "check-ref-format", $"refs/heads/{name}")).Exit != 0)
            {
                return new BranchResult.Refused(StatusCodes.Status422UnprocessableEntity, ValidationFailed);
            }

            if (await BranchCommit(userId, repository, name, cancellationToken) is not null
                || (await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "update-ref", $"refs/heads/{name}", head, new string('0', head.Length))).Exit != 0)
            {
                return new BranchResult.Exists();
            }
        }
        finally
        {
            _git.Release();
        }

        // Recorded as the app's write, and listed in the branch's changes as its creation, by the
        // app, as GitHub lists one, so the watch of a feature's branch begins at it.
        var at = _time.GetUtcNow();
        Change(userId, changed =>
        {
            changed = changed with
            {
                Writes = [.. changed.Writes, new FakeWrite("branch", repository.Id, 0, head, null, null, AppLogin, "push", Branch: name)],
            };
            if (Find(changed.World, repository) is not { } found)
            {
                return changed;
            }

            var activity = found.Activity ?? [];
            var id = activity.Select(each => each.Id).DefaultIfEmpty(0).Max() + 1;
            return changed with
            {
                World = WithRepository(changed.World, repository, found with
                {
                    Activity = [.. activity, new FakeActivity(id, name, new string('0', head.Length), head, at, ActivityKind.BranchCreation, AppLogin)],
                }),
            };
        });
        return new BranchResult.Made(head);
    }

    /// <summary>The purpose a post key's writes are recorded with.</summary>
    private const string Post = "post";

    private Task<WriteResult<IReadOnlyList<string>>> Label(Guid userId, AppWriteToken token, Repository repository, int number, string label, bool add)
    {
        ArgumentNullException.ThrowIfNull(token);
        token.Require(WritePurpose.Post, repository);
        ArgumentException.ThrowIfNullOrEmpty(label);
        return Task.FromResult(AsApp<WriteResult<IReadOnlyList<string>>>(userId, token, repository, Unavailable<IReadOnlyList<string>>(), Refused<IReadOnlyList<string>>, found =>
        {
            var pull = found.PullRequests.FirstOrDefault(each => each.Number == number);
            var issue = found.Issues.FirstOrDefault(each => each.Number == number);
            if ((pull?.Labels ?? issue?.Labels) is not { } labels)
            {
                return (Refused<IReadOnlyList<string>>(StatusCodes.Status404NotFound, NotFoundMessage), null, null);
            }

            if (!add && !labels.Contains(label, StringComparer.Ordinal))
            {
                return (Refused<IReadOnlyList<string>>(StatusCodes.Status404NotFound, LabelMissing), null, null);
            }

            IReadOnlyList<string> after = add
                ? labels.Contains(label, StringComparer.Ordinal) ? labels : [.. labels, label]
                : [.. labels.Where(each => each != label)];
            var changed = pull is not null
                ? found with { PullRequests = [.. found.PullRequests.Select(each => each.Number == number ? each with { Labels = after } : each)] }
                : found with { Issues = [.. found.Issues.Select(each => each.Number == number ? Relabelled(each, after, label, add) : each)] };
            return (new WriteResult<IReadOnlyList<string>>.Written(after), changed,
                new FakeWrite(add ? "label_added" : "label_removed", repository.Id, number, null, null, null, AppLogin, Post, Label: label));
        }));
    }

    /// <summary>The issue with <paramref name="after"/> its labels, and the change on its
    /// timeline as <paramref name="actor"/>'s, the app's unless a person made it, when it changed
    /// them, as GitHub records it; adding a label it carries changes nothing.</summary>
    private FakeIssue Relabelled(FakeIssue issue, IReadOnlyList<string> after, string label, bool add, string actor = AppLogin) =>
        add && issue.Labels.Contains(label, StringComparer.Ordinal)
            ? issue
            : issue with
            {
                Labels = after,
                LabelEvents = [.. issue.LabelHistory(), new LabelEvent(label, add ? LabelChange.Added : LabelChange.Removed, actor, _time.GetUtcNow())],
            };

    /// <summary>
    /// One of the app's writes, under the lock: unavailable when the account says so, refused as
    /// GitHub refuses a key it does not take, <c>401</c>, unless the account's ledger holds
    /// <paramref name="token"/> for this repository and purpose and it has not expired, refused
    /// with <c>404</c> for a repository the world does not hold, and otherwise what
    /// <paramref name="write"/> answers. Its changed repository, when it gives one, replaces the
    /// world's, and its write is recorded.
    /// </summary>
    private TResult AsApp<TResult>(
        Guid userId,
        AppWriteToken token,
        Repository repository,
        TResult unavailable,
        Func<int, string, TResult> refused,
        Func<FakeRepository, (TResult Result, FakeRepository? Changed, FakeWrite? Write)> write)
    {
        lock (_changing)
        {
            var account = Of(userId);
            if (account.Unavailable)
            {
                return unavailable;
            }

            if (!TakesKey(account, token, repository))
            {
                return refused(StatusCodes.Status401Unauthorized, BadCredentials);
            }

            if (Find(account.World, repository) is not { } found)
            {
                return refused(StatusCodes.Status404NotFound, NotFoundMessage);
            }

            var (result, changed, recorded) = write(found);
            if (changed is not null && recorded is not null)
            {
                _accounts[userId] = account with
                {
                    World = WithRepository(account.World, repository, changed),
                    Writes = [.. account.Writes, recorded],
                };
            }

            return result;
        }
    }

    /// <summary>Whether the account's ledger holds <paramref name="token"/> for this repository and
    /// purpose, and it has not expired, as GitHub takes a key.</summary>
    private bool TakesKey(Account account, AppWriteToken token, Repository repository) =>
        account.Keys.TryGetValue(token.Value, out var issued)
        && issued.Installation == repository.Installation
        && issued.Repository == repository.Id
        && issued.Purpose == token.Purpose
        && _time.GetUtcNow() < issued.ExpiresAt;

    private static WriteResult<T> Unavailable<T>() => new WriteResult<T>.Unavailable(RetryAt: null);

    private static WriteResult<T> Refused<T>(int status, string message) => new WriteResult<T>.Refused(status, message);

    /// <summary>Whether the number is a pull request, an issue or a conversation of the
    /// repository.</summary>
    private static bool Holds(FakeRepository repository, int number) =>
        repository.PullRequests.Any(pull => pull.Number == number)
        || repository.Issues.Any(issue => issue.Number == number)
        || repository.Conversations.Any(conversation => conversation.Number == number);

    /// <summary>The number after every pull request's, issue's and conversation's, which share
    /// their numbers as GitHub's do.</summary>
    private static int NextNumber(FakeRepository repository) =>
        repository.PullRequests.Select(pull => pull.Number)
            .Concat(repository.Issues.Select(issue => issue.Number))
            .Concat(repository.Conversations.Select(conversation => conversation.Number))
            .DefaultIfEmpty(0).Max() + 1;

    /// <summary>Where a person would open it on GitHub, from the repository's owner and name.</summary>
    private static Uri WebAddress(FakeRepository repository, string rest) =>
        new($"https://github.com/{Uri.EscapeDataString(repository.Owner)}/{Uri.EscapeDataString(repository.Name)}/{rest}");

    /// <summary>The commit the branch points at in the repository's git repository, or null when
    /// it has none, or no git repository has been made for it. Read from the repository's ref
    /// files, as git keeps them, a loose ref first and then <c>packed-refs</c>, so a read starts no
    /// process; git is asked only for a name <see cref="PlainBranch"/> does not take, which never
    /// reaches the files.</summary>
    internal async Task<string?> BranchCommit(Guid userId, Repository repository, string branch, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(branch);
        if (_gitRoot is null || !Directory.Exists(GitPath(userId, repository)))
        {
            return null;
        }

        if (PlainBranch().IsMatch(branch))
        {
            return await ReadBranch(GitPath(userId, repository), branch, cancellationToken);
        }

        var (exit, output) = await Git(cancellationToken, "--git-dir", GitPath(userId, repository), "rev-parse", "--verify", "--quiet", $"refs/heads/{branch}^{{commit}}");
        return exit == 0 ? output.Trim() : null;
    }

    /// <summary>The id <c>refs/heads/</c><paramref name="branch"/> holds in the bare repository at
    /// <paramref name="gitDir"/>: its loose ref when there is one, which git writes whole and moves
    /// into place, and otherwise its line in <c>packed-refs</c>; null when neither has it.</summary>
    private static async Task<string?> ReadBranch(string gitDir, string branch, CancellationToken cancellationToken)
    {
        var name = $"refs/heads/{branch}";
        try
        {
            var loose = Path.Combine(gitDir, name);
            if (System.IO.File.Exists(loose))
            {
                var id = (await System.IO.File.ReadAllTextAsync(loose, cancellationToken)).Trim();
                return FullId().IsMatch(id) ? id : null;
            }

            var packed = Path.Combine(gitDir, "packed-refs");
            if (!System.IO.File.Exists(packed))
            {
                return null;
            }

            foreach (var line in await System.IO.File.ReadAllLinesAsync(packed, cancellationToken))
            {
                var space = line.IndexOf(' ', StringComparison.Ordinal);
                if (space > 0 && line[(space + 1)..] == name && FullId().IsMatch(line[..space]))
                {
                    return line[..space];
                }
            }

            return null;
        }
        catch (IOException)
        {
            // Moved while read, as a branch being deleted.
            return null;
        }
    }

    /// <summary>A branch name git takes, of letters, digits, <c>.</c>, <c>_</c>, <c>-</c> and
    /// <c>/</c> between parts, none starting with a dot or ending with <c>.lock</c> or a dot, and
    /// no <c>..</c>: a part of what <c>git check-ref-format</c> takes, so such a name is never
    /// refused by git and never leaves the repository's <c>refs/heads/</c> as a path.</summary>
    [System.Text.RegularExpressions.GeneratedRegex(@"^(?!.*\.\.)(?:[A-Za-z0-9_-](?:[A-Za-z0-9._-]*[A-Za-z0-9_-])?(?<!\.lock)/)*[A-Za-z0-9_-](?:[A-Za-z0-9._-]*[A-Za-z0-9_-])?(?<!\.lock)$", System.Text.RegularExpressions.RegexOptions.CultureInvariant)]
    private static partial System.Text.RegularExpressions.Regex PlainBranch();

    /// <summary>
    /// One commit by <paramref name="committer"/> on <paramref name="branch"/>, with
    /// <paramref name="parents"/> in order and the first parent's tree, or the empty tree with
    /// none, changed only by <paramref name="files"/>, each path written with its text, made with
    /// one <c>git fast-import</c>: the
    /// commit, the branch moved to it, and its id printed back. Without <paramref name="force"/> the
    /// branch is moved only when the commit holds where it was, as an unforced push. Its id, or null
    /// when git fails or the branch, the committer or a file's path cannot be written into the
    /// stream.
    /// </summary>
    private async Task<string?> Import(Guid userId, Repository repository, string branch, IReadOnlyList<string> parents, string message, Committer committer, bool force, CancellationToken cancellationToken, IReadOnlyDictionary<string, string>? files = null)
    {
        files ??= new Dictionary<string, string>();
        if (branch.Any(c => char.IsControl(c) || char.IsWhiteSpace(c))
            || files.Keys.Any(path => path.Length == 0 || path[0] is '"' or '/' || path.Any(char.IsControl))
            || $"{committer.Name}{committer.Email}".Any(c => char.IsControl(c) || c is '<' or '>')
            || !parents.All(parent => FullId().IsMatch(parent)))
        {
            return null;
        }

        // The message as commit-tree -m writes it, with a newline after; data counts its bytes.
        var text = message + "\n";
        var stream = new StringBuilder();
        stream.Append(CultureInfo.InvariantCulture, $"commit refs/heads/{branch}\n");
        stream.Append("mark :1\n");
        stream.Append(committer.Name.Length > 0 ? $"committer {committer.Name} <{committer.Email}> now\n" : $"committer <{committer.Email}> now\n");
        stream.Append(CultureInfo.InvariantCulture, $"data {Encoding.UTF8.GetByteCount(text)}\n{text}");
        for (var each = 0; each < parents.Count; each++)
        {
            stream.Append(each == 0 ? "from " : "merge ").Append(parents[each]).Append('\n');
        }

        foreach (var (path, content) in files)
        {
            stream.Append(CultureInfo.InvariantCulture, $"M 100644 inline {path}\ndata {Encoding.UTF8.GetByteCount(content)}\n{content}\n");
        }

        stream.Append("\nget-mark :1\n");
        string[] arguments = force
            ? ["--git-dir", GitPath(userId, repository), "fast-import", "--quiet", "--date-format=now", "--force"]
            : ["--git-dir", GitPath(userId, repository), "fast-import", "--quiet", "--date-format=now"];
        var (exit, output) = await Run(stream.ToString(), arguments, cancellationToken);
        var id = output.Trim();
        return exit == 0 && FullId().IsMatch(id) ? id : null;
    }

    /// <summary>The bare repository's folder, per account and repository, by installation and id.</summary>
    private string GitPath(Guid userId, Repository repository) =>
        Path.Combine(_gitRoot!, userId.ToString("N"), string.Create(CultureInfo.InvariantCulture, $"{repository.Installation}-{repository.Id}.git"));

    /// <summary>How many git processes this fake has started, for a test to hold it to as few as
    /// it needs.</summary>
    internal int GitProcesses => Volatile.Read(ref _gitProcesses);

    private int _gitProcesses;

    /// <summary>git with <paramref name="arguments"/> and nothing on its input.</summary>
    private Task<(int Exit, string Output)> Git(CancellationToken cancellationToken, params string[] arguments) =>
        Run(input: null, arguments, cancellationToken);

    /// <summary>git with <paramref name="arguments"/>, and <paramref name="input"/> on its input
    /// when given, never through a shell, never asking for a password, and given
    /// <see cref="GitTimeout"/>: its exit code, or <c>-1</c> when it could not run or took longer,
    /// and what it printed.</summary>
    private async Task<(int Exit, string Output)> Run(string? input, string[] arguments, CancellationToken cancellationToken)
    {
        var start = new ProcessStartInfo("git")
        {
            RedirectStandardInput = input is not null,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        if (input is not null)
        {
            start.StandardInputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
        }

        start.Environment["GIT_TERMINAL_PROMPT"] = "0";
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(GitTimeout);
        try
        {
            using var git = Process.Start(start);
            if (git is null)
            {
                return (-1, "");
            }

            Interlocked.Increment(ref _gitProcesses);
            var output = git.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = git.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                if (input is not null)
                {
                    await git.StandardInput.WriteAsync(input.AsMemory(), timeout.Token);
                    git.StandardInput.Close();
                }

                await git.WaitForExitAsync(timeout.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                git.Kill(entireProcessTree: true);
                return (-1, "");
            }
            catch (IOException)
            {
                // git ended before it read its input.
                await git.WaitForExitAsync(timeout.Token);
                return (-1, "");
            }

            await error;
            return (git.ExitCode, await output);
        }
        catch (System.ComponentModel.Win32Exception)
        {
            // No git on the machine.
            return (-1, "");
        }
    }
}