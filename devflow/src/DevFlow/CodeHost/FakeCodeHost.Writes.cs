using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace DevFlow.CodeHost;

/// <summary>A write the fake took, as GitHub records one: what was done, to which issue or pull
/// request, and who did it, a person by their access token or the app by a key it made for a
/// purpose. <c>GET /devflow/api/fake/writes</c> lists them, so a test asserts who wrote. The fields
/// after <paramref name="By"/> are left out of the JSON when null, so a person's write reads as it
/// always has.</summary>
/// <param name="Kind"><c>merge</c>, <c>comment</c>, <c>label_added</c>, <c>label_removed</c> or
/// <c>issue_closed</c>, by a person or the app; or, by the app alone, <c>pull_request</c>,
/// <c>issue</c>, <c>issue_opened</c>, <c>pull_request_edited</c>, <c>branch</c>,
/// <c>branch_merge</c>, a branch brought into another, or <c>rerun_failed_jobs</c>, a workflow
/// run's failed jobs run again.</param>
/// <param name="Repository">The repository's id.</param>
/// <param name="Number">The issue's or pull request's number, the new one for what was
/// opened; 0 for a branch made or a run run again.</param>
/// <param name="Commit">For a merge, the commit its head had to be; for a pull request opened, its
/// head commit; for a branch made, the commit it was made at; for a branch brought in, the merge
/// commit made; for a run run again, the commit it is on; otherwise null.</param>
/// <param name="Method">For a merge or a branch brought in, how it merged, always <c>merge</c>, a
/// merge commit; otherwise null.</param>
/// <param name="Body">For a comment, a pull request, its body edited, or an issue, its text exactly; for a branch
/// brought in, its merge commit's message; otherwise null.</param>
/// <param name="By">The login GitHub would show: the person's whose access token made it, or the
/// app's, <see cref="FakeCodeHost.AppLogin"/>.</param>
/// <param name="Purpose">For the app's write, the purpose of the key that made it, <c>post</c>,
/// <c>merge</c>, <c>merge_ci</c>, <c>push</c> or <c>rerun_ci</c>; null for a person's, which is
/// how a test tells the two apart.</param>
/// <param name="Title">For a pull request or an issue opened, its title.</param>
/// <param name="Head">For a pull request opened or a branch brought in, the branch it merges
/// from.</param>
/// <param name="Base">For a pull request opened or a branch brought in, the branch it merges
/// into.</param>
/// <param name="Label">For a label added or removed, its name.</param>
/// <param name="Branch">For a branch made, its name.</param>
/// <param name="Run">For a workflow run's failed jobs run again, the run's id.</param>
public sealed record FakeWrite(
    string Kind,
    long Repository,
    int Number,
    string? Commit,
    string? Method,
    string? Body,
    string By,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Purpose = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Title = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Head = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Base = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Label = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Branch = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] long? Run = null);

/// <summary>
/// The fake's writes as a person, <see cref="ICodeHost.Merge"/>, <see cref="ICodeHost.Comment"/>,
/// <see cref="ICodeHost.Unlabel"/>, <see cref="ICodeHost.Label"/> and <see cref="ICodeHost.Close"/>,
/// answered as GitHub answers them and kept in the account's world: a merged pull request is merged
/// there, a comment is in its conversation by the person, a label put on or taken off is so with
/// the person on its timeline, and a closed issue is closed, so the next read sees each. Each takes only
/// the account's current access token, from its sign in, and is refused as GitHub refuses a token
/// it does not take otherwise. Every write taken is recorded, see <see cref="Writes"/>. See "The
/// fake" in devflow/README.md.
/// </summary>
public sealed partial class FakeCodeHost
{
    /// <summary>What GitHub says for a pull request it will not merge, closed among them.</summary>
    public const string NotMergeableMessage = "Pull Request is not mergeable";

    /// <summary>What GitHub says for a token it does not take, with <c>401</c>.</summary>
    public const string BadCredentials = "Bad credentials";

    /// <summary>What GitHub says with <c>404</c>.</summary>
    public const string NotFoundMessage = "Not Found";

    /// <summary>The writes the fake took for the account, oldest first, kept when a world is
    /// staged again.</summary>
    public IReadOnlyList<FakeWrite> Writes(Guid userId) => Of(userId).Writes;

    /// <summary>Not found for a repository or pull request the world does not hold, not
    /// mergeable unless it is open, head moved unless its head is <paramref name="commit"/>, and
    /// otherwise merged, as the person, with a merge commit in its git repository when it holds
    /// the base and the head, see <see cref="PrepareMerge"/>.</summary>
    public async Task<MergeResult> Merge(Guid userId, UserAccessToken token, Repository repository, int number, string commit, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(commit);
        var prepared = await PrepareMerge(userId, repository, number, commit, cancellationToken);
        var result = MergeAs(userId, token, repository, number, commit, prepared);
        if (result is MergeResult.Merged && prepared is not null)
        {
            await Land(userId, repository, prepared, cancellationToken);
        }

        return result;
    }

    /// <summary>The person's merge, under the lock, with the merge commit
    /// <paramref name="prepared"/> made when there is one.</summary>
    private MergeResult MergeAs(Guid userId, UserAccessToken token, Repository repository, int number, string commit, PreparedMerge? prepared)
    {
        lock (_changing)
        {
            var account = Of(userId);
            MergeResult result;
            if (account.Unavailable)
            {
                result = new MergeResult.Unavailable(RetryAt: null);
            }
            else if (ActingAs(userId, token.Value) is not { } person)
            {
                result = new MergeResult.Refused(StatusCodes.Status401Unauthorized, BadCredentials);
            }
            else if (Find(account.World, repository) is not { } found
                || found.PullRequests.FirstOrDefault(pull => pull.Number == number) is not { } pull)
            {
                result = new MergeResult.Refused(StatusCodes.Status404NotFound, NotFoundMessage);
            }
            else if (pull.State != PullRequestState.Open)
            {
                result = new MergeResult.NotMergeable(NotMergeableMessage);
            }
            else if (!string.Equals(pull.HeadCommit, commit, StringComparison.Ordinal))
            {
                result = new MergeResult.HeadMoved();
            }
            else
            {
                var (changed, mergeCommit) = WithMerge(found, number, person.Login, prepared?.Commit);
                _accounts[userId] = account with
                {
                    World = WithRepository(account.World, repository, changed),
                    Writes = [.. account.Writes, new FakeWrite("merge", repository.Id, number, commit, "merge", null, person.Login)],
                };
                result = new MergeResult.Merged(mergeCommit);
            }

            return result;
        }
    }

    /// <summary>Not found for a repository the world does not hold, or a number with neither a
    /// pull request, an issue nor a conversation; otherwise posted, as the person, at the end of the
    /// conversation, with an id after every comment in the repository.</summary>
    public Task<CommentResult> Comment(Guid userId, UserAccessToken token, Repository repository, int number, string body, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentNullException.ThrowIfNull(body);
        lock (_changing)
        {
            var account = Of(userId);
            CommentResult result;
            if (account.Unavailable)
            {
                result = new CommentResult.Unavailable(RetryAt: null);
            }
            else if (ActingAs(userId, token.Value) is not { } person)
            {
                result = new CommentResult.Refused(StatusCodes.Status401Unauthorized, BadCredentials);
            }
            else if (Find(account.World, repository) is not { } found || !Holds(found, number))
            {
                result = new CommentResult.Refused(StatusCodes.Status404NotFound, NotFoundMessage);
            }
            else
            {
                var (changed, comment) = WithComment(found, number, person.Login, body);
                _accounts[userId] = account with
                {
                    World = WithRepository(account.World, repository, changed),
                    Writes = [.. account.Writes, new FakeWrite("comment", repository.Id, number, null, null, body, person.Login)],
                };
                result = new CommentResult.Posted(comment.Id);
            }

            return Task.FromResult(result);
        }
    }

    /// <summary>Refused with <c>404</c> for a repository the world does not hold or a number with no
    /// issue, and with <see cref="LabelMissing"/> for a label the issue does not carry; otherwise
    /// the label is taken off, by the person, on the issue's timeline, and recorded as
    /// <c>label_removed</c> by them.</summary>
    public Task<UnlabelResult> Unlabel(Guid userId, UserAccessToken token, Repository repository, int number, string label, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(label);
        lock (_changing)
        {
            var account = Of(userId);
            UnlabelResult result;
            if (account.Unavailable)
            {
                result = new UnlabelResult.Unavailable(RetryAt: null);
            }
            else if (ActingAs(userId, token.Value) is not { } person)
            {
                result = new UnlabelResult.Refused(StatusCodes.Status401Unauthorized, BadCredentials);
            }
            else if (Find(account.World, repository) is not { } found
                || found.Issues.FirstOrDefault(issue => issue.Number == number) is not { } issue)
            {
                result = new UnlabelResult.Refused(StatusCodes.Status404NotFound, NotFoundMessage);
            }
            else if (!issue.Labels.Contains(label, StringComparer.Ordinal))
            {
                result = new UnlabelResult.Refused(StatusCodes.Status404NotFound, LabelMissing);
            }
            else
            {
                var changed = found with
                {
                    Issues = [.. found.Issues.Select(each => each.Number == number
                        ? Relabelled(each, [.. each.Labels.Where(kept => kept != label)], label, add: false, person.Login)
                        : each)],
                };
                _accounts[userId] = account with
                {
                    World = WithRepository(account.World, repository, changed),
                    Writes = [.. account.Writes, new FakeWrite("label_removed", repository.Id, number, null, null, null, person.Login, Label: label)],
                };
                result = new UnlabelResult.Removed();
            }

            return Task.FromResult(result);
        }
    }

    /// <summary>Refused with <c>404</c> for a repository the world does not hold or a number with no
    /// issue; otherwise the label is on, put on by the person, on the issue's timeline unless it
    /// carried it already, as GitHub adds, and recorded as <c>label_added</c> by them.</summary>
    public Task<LabelResult> Label(Guid userId, UserAccessToken token, Repository repository, int number, string label, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(repository);
        ArgumentException.ThrowIfNullOrEmpty(label);
        return Task.FromResult(AsPerson<LabelResult>(
            userId,
            token,
            repository,
            new LabelResult.Unavailable(RetryAt: null),
            (status, message) => new LabelResult.Refused(status, message),
            (issue, login) => (
                new LabelResult.Added(),
                Relabelled(issue, issue.Labels.Contains(label, StringComparer.Ordinal) ? issue.Labels : [.. issue.Labels, label], label, add: true, login),
                new FakeWrite("label_added", repository.Id, number, null, null, null, login, Label: label)),
            number));
    }

    /// <summary>Refused with <c>404</c> for a repository the world does not hold or a number with no
    /// issue; otherwise the issue is closed, by the person, one closed already included, keeping
    /// when it was first closed, and recorded as <c>issue_closed</c> by them.</summary>
    public Task<CloseResult> Close(Guid userId, UserAccessToken token, Repository repository, int number, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        ArgumentNullException.ThrowIfNull(repository);
        return Task.FromResult(AsPerson<CloseResult>(
            userId,
            token,
            repository,
            new CloseResult.Unavailable(RetryAt: null),
            (status, message) => new CloseResult.Refused(status, message),
            (issue, login) => (
                new CloseResult.Closed(),
                issue with { Open = false, ClosedAt = issue.Open ? _time.GetUtcNow() : issue.ClosedAt },
                new FakeWrite("issue_closed", repository.Id, number, null, null, null, login)),
            number));
    }

    /// <summary>
    /// One of a person's writes to an issue, under the lock: unavailable when the account says so,
    /// refused as GitHub refuses a token it does not take, <c>401</c>, unless
    /// <paramref name="token"/> is the account's current one, refused with <c>404</c> for a
    /// repository the world does not hold or a number with no issue, and otherwise what
    /// <paramref name="write"/> answers, its issue replacing the world's and its write recorded.
    /// </summary>
    private TResult AsPerson<TResult>(
        Guid userId,
        UserAccessToken token,
        Repository repository,
        TResult unavailable,
        Func<int, string, TResult> refused,
        Func<FakeIssue, string, (TResult Result, FakeIssue Changed, FakeWrite Write)> write,
        int number)
    {
        lock (_changing)
        {
            var account = Of(userId);
            if (account.Unavailable)
            {
                return unavailable;
            }

            if (ActingAs(userId, token.Value) is not { } person)
            {
                return refused(StatusCodes.Status401Unauthorized, BadCredentials);
            }

            if (Find(account.World, repository) is not { } found
                || found.Issues.FirstOrDefault(issue => issue.Number == number) is not { } issue)
            {
                return refused(StatusCodes.Status404NotFound, NotFoundMessage);
            }

            var (result, changed, written) = write(issue, person.Login);
            _accounts[userId] = account with
            {
                World = WithRepository(account.World, repository, found with { Issues = [.. found.Issues.Select(each => each.Number == number ? changed : each)] }),
                Writes = [.. account.Writes, written],
            };
            return result;
        }
    }

    /// <summary>The repository with a comment by <paramref name="author"/> at the end of the
    /// conversation with the number, made when there is none, at the fake's now, with an id after
    /// every comment in the repository; and the comment.</summary>
    private (FakeRepository Changed, Comment Comment) WithComment(FakeRepository found, int number, string author, string body)
    {
        var now = _time.GetUtcNow();
        var id = found.Conversations.SelectMany(conversation => conversation.Comments).Select(comment => comment.Id).DefaultIfEmpty(0).Max() + 1;
        var comment = new Comment(id, author, body, now, now);
        var conversations = found.Conversations.Any(conversation => conversation.Number == number)
            ? found.Conversations.Select(conversation => conversation.Number == number
                ? conversation with { Comments = [.. conversation.Comments, comment] }
                : conversation)
            : [.. found.Conversations, new FakeConversation(number, [comment])];
        return (found with { Conversations = [.. conversations] }, comment);
    }

    /// <summary>
    /// The repository with the pull request merged, now, and the merge landed on its base, the
    /// default branch unless it names another, as a change by <paramref name="actor"/>, as GitHub
    /// lists one: after the branch's last change, from the commit that left it at, or forty zeros
    /// before any, to <paramref name="mergeCommit"/>, the one made in its git repository, or a new
    /// one, random, without; and that commit. Merged into the default branch, each issue of the
    /// repository its body names with a closing keyword is closed, as GitHub closes it, see
    /// <see cref="Closes"/>. The files staged on its branch are staged on the branch it merges into.
    /// Its git repository is not changed here.
    /// </summary>
    private (FakeRepository Changed, string Commit) WithMerge(FakeRepository found, int number, string actor, string? mergeCommit)
    {
        var now = _time.GetUtcNow();
        var activity = found.Activity ?? [];
        var pull = found.PullRequests.FirstOrDefault(each => each.Number == number);
        var into = pull?.BaseBranch is { Length: > 0 } named ? named : found.Default;
        var before = activity.LastOrDefault(each => each.Branch == into)?.After ?? new string('0', 40);
        var commit = mergeCommit ?? Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(20));
        var id = activity.Select(each => each.Id).DefaultIfEmpty(0).Max() + 1;
        var closed = into == found.Default ? Closes(pull?.Body) : new HashSet<int>();
        // The files staged on its branch land on the branch it merges into, as a merge brings them
        // there, each replacing the one at its path.
        var brought = pull is null ? [] : found.Files.Where(file => file.Branch == pull.HeadBranch).Select(file => file with { Branch = into }).ToList();
        return (found with
        {
            Files = [.. found.Files.Where(file => file.Branch != into || !brought.Any(each => each.Path == file.Path)), .. brought],
            PullRequests = [.. found.PullRequests.Select(each => each.Number == number ? each with { State = PullRequestState.Merged, UpdatedAt = now } : each)],
            Issues = [.. found.Issues.Select(each => closed.Contains(each.Number) ? each with { Open = false, ClosedAt = each.Open ? now : each.ClosedAt } : each)],
            Activity = [.. activity, new FakeActivity(id, into, before, commit, now, ActivityKind.PullRequestMerge, actor)],
        }, commit);
    }

    /// <summary>The numbers of the issues in the same repository that <paramref name="body"/>
    /// names after one of GitHub's closing keywords, <c>close</c>, <c>fix</c> and <c>resolve</c>
    /// in any of their forms and any case, as <c>Closes #12</c> or <c>fixes: #12</c>.</summary>
    internal static IReadOnlySet<int> Closes(string? body) =>
        body is null
            ? new HashSet<int>()
            : ClosingKeyword().Matches(body).Select(match => int.Parse(match.Groups["number"].Value, CultureInfo.InvariantCulture)).ToHashSet();

    [GeneratedRegex(@"\b(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?):?\s+#(?<number>[0-9]{1,9})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClosingKeyword();

    /// <summary>The world with <paramref name="repository"/>'s entry, found by installation and
    /// id, replaced by <paramref name="changed"/>.</summary>
    private static FakeWorld WithRepository(FakeWorld world, Repository repository, FakeRepository changed) =>
        world with
        {
            Installations = [.. world.Installations.Select(installation => installation.Id != repository.Installation
                ? installation
                : installation with
                {
                    Repositories = [.. installation.Repositories.Select(each => each.Id == repository.Id ? changed : each)],
                })],
        };
}