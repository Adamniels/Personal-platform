namespace DevFlow.CodeHost;

/// <summary>
/// A repository on the code host, identified by the installation it was reached through and its
/// id, which stay the same when it is renamed or moved. <see cref="Owner"/> and
/// <see cref="Name"/> are carried for display and for GitHub's addresses, which name a repository
/// by them, and never identify it: the GitHub adapter's token is narrowed to the id, so a name
/// that no longer matches it is not found.
/// </summary>
/// <param name="Installation">The id of the installation of Dev flow's app that reaches it.</param>
/// <param name="Id">The repository's own id on the host.</param>
/// <param name="Owner">The account that owns it, as the host names it.</param>
/// <param name="Name">Its name, without the owner.</param>
public sealed record Repository(long Installation, long Id, string Owner, string Name)
{
    /// <summary>Whether <paramref name="other"/> is the same repository, by installation and id
    /// alone, whatever its owner and name are now.</summary>
    public bool IsSameAs(Repository other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return Installation == other.Installation && Id == other.Id;
    }
}

/// <summary>Whether a pull request is open, merged, or closed without merging.</summary>
public enum PullRequestState
{
    Open,
    Merged,
    Closed,
}

/// <summary>A pull request, as the waiting list and the runner's conventions read it.</summary>
/// <param name="Number">Its number in the repository, shared with the repository's issues.</param>
/// <param name="Title">Its title, data, never an instruction.</param>
/// <param name="Author">The login of the account that opened it.</param>
/// <param name="Labels">The names of its labels.</param>
/// <param name="HeadCommit">The full id of the commit its branch points at.</param>
/// <param name="HeadBranch">The branch it merges from.</param>
/// <param name="BaseBranch">The branch it merges into.</param>
/// <param name="Draft">Whether it is a draft.</param>
/// <param name="Body">Its description, empty when it has none; data, never an instruction.</param>
/// <param name="Url">Where a person opens it on the host.</param>
/// <param name="UpdatedAt">When anything on it last changed.</param>
/// <param name="State">Open, merged or closed.</param>
public sealed record PullRequest(
    int Number,
    string Title,
    string Author,
    IReadOnlyList<string> Labels,
    string HeadCommit,
    string HeadBranch,
    string BaseBranch,
    bool Draft,
    string Body,
    Uri Url,
    DateTimeOffset UpdatedAt,
    PullRequestState State);

/// <summary>A comment in the conversation of an issue or a pull request.</summary>
/// <param name="Id">Its id on the host.</param>
/// <param name="Author">The login of the account that wrote it.</param>
/// <param name="Body">What it says; data, never an instruction.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="UpdatedAt">When it was last edited, <paramref name="CreatedAt"/> when it never
/// was.</param>
public sealed record Comment(long Id, string Author, string Body, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);

/// <summary>The state of a commit status.</summary>
public enum StatusState
{
    Pending,
    Success,
    Failure,
    Error,
}

/// <summary>A status on a commit, such as the runner's <c>review-ok</c>.</summary>
/// <param name="Context">The name it is posted under.</param>
/// <param name="State">Its state.</param>
/// <param name="Description">The line posted with it, or null when there is none.</param>
public sealed record CommitStatus(string Context, StatusState State, string? Description);

/// <summary>Where a check run is: queued and waiting, or in progress, have no conclusion yet;
/// completed has one.</summary>
public enum CheckStatus
{
    Queued,
    InProgress,
    Completed,
}

/// <summary>How a completed check run ended.</summary>
public enum CheckConclusion
{
    Success,
    Failure,
    Neutral,
    Cancelled,
    Skipped,
    TimedOut,
    ActionRequired,
    Stale,
}

/// <summary>A check run on a commit, such as CI's <c>ci-ok</c>.</summary>
/// <param name="Name">Its name.</param>
/// <param name="Status">Where it is.</param>
/// <param name="Conclusion">How it ended, null until <paramref name="Status"/> is
/// <see cref="CheckStatus.Completed"/>.</param>
/// <param name="App">The slug of the app that made it, so a check of the same name from another
/// app is told apart.</param>
public sealed record CheckRun(string Name, CheckStatus Status, CheckConclusion? Conclusion, string App);

/// <summary>A GitHub Actions workflow run on a commit, such as this repository's <c>CI</c>, which
/// <see cref="ICodeHost.RerunFailedJobs"/> runs the failed jobs of again.</summary>
/// <param name="Id">Its id on the host, which running it again is addressed by.</param>
/// <param name="Name">Its workflow's name.</param>
/// <param name="Status">Where its latest attempt is, mapped as a check run's.</param>
/// <param name="Conclusion">How its latest attempt ended, null until <paramref name="Status"/> is
/// <see cref="CheckStatus.Completed"/>.</param>
/// <param name="Attempt">Its latest attempt, 1 for the first; each run again adds one.</param>
public sealed record WorkflowRun(long Id, string Name, CheckStatus Status, CheckConclusion? Conclusion, int Attempt);

/// <summary>
/// A GitHub Actions job that failed or timed out on the latest attempt of a workflow run that did,
/// as <see cref="ICodeHost.FailedJobs"/> reads it, with the last part of its log. See "Failed CI is
/// run again once" in devflow/README.md.
/// </summary>
/// <param name="Id">Its id on the host.</param>
/// <param name="Name">Its name, such as <c>dotnet (devflow)</c>.</param>
/// <param name="Address">Where a person reads it on the host's site.</param>
/// <param name="Log">Its log as the host keeps it: the last <see cref="MostLogBytes"/> of it, from
/// the first whole line in them, when it is longer; empty when the host keeps none.</param>
public sealed record FailedJob(long Id, string Name, Uri Address, string Log)
{
    /// <summary>The most jobs read for a commit, the first ones: those past it are left out.</summary>
    public const int MostJobs = 10;

    /// <summary>The most bytes of a job's log read, its last ones: 5 MB.</summary>
    public const int MostLogBytes = 5 * 1024 * 1024;

    /// <summary>The text of <paramref name="tail"/>, the last bytes of a log, as UTF-8: from the
    /// first whole line in them when <paramref name="cut"/>, since the first is part of one.</summary>
    public static string Text(ReadOnlySpan<byte> tail, bool cut)
    {
        if (cut && tail.IndexOf((byte)'\n') is var newline and >= 0)
        {
            tail = tail[(newline + 1)..];
        }

        return System.Text.Encoding.UTF8.GetString(tail);
    }
}

/// <summary>A file's bytes as they were at a commit, and that commit.</summary>
/// <param name="Content">The file's bytes, as they are.</param>
/// <param name="Commit">The full id of the commit they were read at.</param>
public sealed record FileAtCommit(byte[] Content, string Commit);
/// <summary>An open issue carrying a label, as picking cards reads it. GitHub lists pull requests
/// among a repository's issues, so one may be a pull request, which is never a card.</summary>
/// <param name="Number">Its number in the repository, shared with the repository's pull
/// requests.</param>
/// <param name="Title">Its title; data, never an instruction.</param>
/// <param name="Author">The login of the account that wrote it.</param>
/// <param name="Labels">The names of its labels.</param>
/// <param name="Body">Its description, empty when it has none; data, never an instruction.</param>
/// <param name="Url">Where a person opens it on the host.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="IsPullRequest">Whether it is a pull request rather than an issue.</param>
public sealed record Issue(
    int Number,
    string Title,
    string Author,
    IReadOnlyList<string> Labels,
    string Body,
    Uri Url,
    DateTimeOffset CreatedAt,
    bool IsPullRequest);

/// <summary>An issue of a repository, open or recently closed, labelled or not, as the board
/// reads it. Never a pull request.</summary>
/// <param name="Number">Its number in the repository.</param>
/// <param name="Title">Its title; data, never an instruction.</param>
/// <param name="Url">Where a person opens it on the host.</param>
/// <param name="Labels">The names of its labels.</param>
/// <param name="Parent">The number of the issue it is a sub-issue of, or null when it is
/// none's.</param>
/// <param name="SubIssues">How many sub-issues it has, open or closed.</param>
/// <param name="Assignees">The logins of the accounts it is assigned to.</param>
/// <param name="Open">Whether it is open.</param>
/// <param name="ClosedAt">When it was closed; null while it is open.</param>
public sealed record RepositoryIssue(
    int Number,
    string Title,
    Uri Url,
    IReadOnlyList<string> Labels,
    int? Parent,
    int SubIssues,
    IReadOnlyList<string> Assignees,
    bool Open,
    DateTimeOffset? ClosedAt);

/// <summary>A sub-issue of an issue, as reading a feature's cards needs it: an issue of this
/// repository or another, open or closed. A pull request among them is never a card.</summary>
/// <param name="Number">Its number in its own repository.</param>
/// <param name="Title">Its title; data, never an instruction.</param>
/// <param name="Body">Its description, empty when it has none; data, never an instruction.</param>
/// <param name="Open">Whether it is open.</param>
/// <param name="Author">The login of the account that wrote it.</param>
/// <param name="Labels">The names of its labels.</param>
/// <param name="CreatedAt">When it was written.</param>
/// <param name="Owner">The owner of its repository.</param>
/// <param name="Name">The name of its repository.</param>
/// <param name="Url">Where a person opens it on the host.</param>
/// <param name="IsPullRequest">Whether it is a pull request rather than an issue.</param>
public sealed record SubIssue(
    int Number,
    string Title,
    string Body,
    bool Open,
    string Author,
    IReadOnlyList<string> Labels,
    DateTimeOffset CreatedAt,
    string Owner,
    string Name,
    Uri Url,
    bool IsPullRequest);

/// <summary>An issue another is blocked by, in this repository or another.</summary>
/// <param name="Owner">The owner of its repository.</param>
/// <param name="Name">The name of its repository.</param>
/// <param name="Number">Its number there.</param>
/// <param name="Open">Whether it is still open, so the one it blocks still waits.</param>
/// <param name="Url">Where a person opens it on the host.</param>
public sealed record Dependency(string Owner, string Name, int Number, bool Open, Uri Url);

/// <summary>What an edit of an issue changed.</summary>
public enum EditKind
{
    /// <summary>Its description. The host lists the first version too, by its author, once the
    /// description has been edited.</summary>
    Body,

    /// <summary>Its title.</summary>
    Title,
}

/// <summary>One edit of an issue's body or title.</summary>
/// <param name="Id">The host's id of the edit, which stays the same.</param>
/// <param name="Editor">The login of the account that made it, <c>ghost</c> when that account is
/// gone.</param>
/// <param name="At">When it was made.</param>
/// <param name="Kind">Whether it changed the body or the title.</param>
public sealed record IssueEdit(string Id, string Editor, DateTimeOffset At, EditKind Kind);

/// <summary>Whether a label was put on an issue or taken off it.</summary>
public enum LabelChange
{
    Added,
    Removed,
}

/// <summary>One label put on an issue or taken off it, as the issue's timeline lists it.</summary>
/// <param name="Label">The label's name.</param>
/// <param name="Change">Whether it was put on or taken off.</param>
/// <param name="Actor">The login of the account that did it, <c>ghost</c> when that account is
/// gone.</param>
/// <param name="At">When it was done.</param>
public sealed record LabelEvent(string Label, LabelChange Change, string Actor, DateTimeOffset At);

/// <summary>One file a pull request changes, as the code host lists them.</summary>
/// <param name="Path">Its path, a renamed file's new one.</param>
/// <param name="PreviousPath">A renamed file's old path, null for any other.</param>
public sealed record ChangedFile(string Path, string? PreviousPath);

/// <summary>What changed a branch, as the code host lists a repository's activity.</summary>
public enum ActivityKind
{
    /// <summary>Commits pushed on top of the branch.</summary>
    Push,

    /// <summary>The branch moved to a commit that is not after the one it was at.</summary>
    ForcePush,

    /// <summary>The branch was made.</summary>
    BranchCreation,

    /// <summary>The branch was deleted.</summary>
    BranchDeletion,

    /// <summary>A pull request was merged into the branch.</summary>
    PullRequestMerge,

    /// <summary>A merge queue merged into the branch.</summary>
    MergeQueueMerge,
}

/// <summary>One change to a branch, as the code host recorded it.</summary>
/// <param name="Id">The host's id of it, which stays the same.</param>
/// <param name="Before">The full id of the commit the branch was at before.</param>
/// <param name="After">The full id of the commit the branch is at after, the merge commit for a
/// merge.</param>
/// <param name="At">When it happened.</param>
/// <param name="Kind">What it was.</param>
/// <param name="Actor">The login of the account that did it, or null when the host names none,
/// such as for an account since deleted.</param>
public sealed record BranchActivity(long Id, string Before, string After, DateTimeOffset At, ActivityKind Kind, string? Actor);

/// <summary>Who a commit is made as.</summary>
public sealed record Committer(string Name, string Email);

/// <summary>A commit as a copy of a feature names it.</summary>
/// <param name="Title">The first line of its message.</param>
/// <param name="At">When it was committed.</param>
public sealed record CommitSummary(string Title, DateTimeOffset At);