using System.Globalization;

namespace DevFlow.Fixing;

/// <summary>
/// The rounds a card is fixed in and what a card says while it is: a <c>changes</c> verdict starts a
/// round, as do a failed recheck and CI that failed for good on an approved head, at most the
/// project's <c>fix_rounds_card</c> of them, read when the verdict is judged, and
/// the owner's comment on the card's open pull request starts a fix that is not one. See "Fixing" in devflow/README.md, and in
/// devflow/docs/devflow-architecture.md for why.
/// </summary>
public static class FixRounds
{
    /// <summary>Why a card whose review asked for changes after its last round is stopped.</summary>
    public const string UsedUp = "Fix rounds used up";

    /// <summary>What a card says when the owner's comment on its pull request sent it back.</summary>
    public const string Commented = "You commented on its pull request; a fix runs next";

    /// <summary>What a card says when its review asked for changes and round
    /// <paramref name="round"/> of <paramref name="most"/> is next.</summary>
    public static string Asked(int round, int most) =>
        string.Create(CultureInfo.InvariantCulture, $"Round {round} of {most}: the reviewer asked for changes; a fix runs next");

    /// <summary>What a card says when the check failed on the merge commit Dev flow made bringing its
    /// base in, its recheck, and round <paramref name="round"/> of <paramref name="most"/> is
    /// next.</summary>
    public static string CheckFailed(int round, int most) =>
        string.Create(CultureInfo.InvariantCulture, $"Round {round} of {most}: the check failed once its base was brought in; a fix runs next");

    /// <summary>What a card says when CI failed for good on its approved head, the failed jobs'
    /// logs were read, and round <paramref name="round"/> of <paramref name="most"/> is next, see
    /// <see cref="CiFixes"/>.</summary>
    public static string CiFailed(int round, int most) =>
        string.Create(CultureInfo.InvariantCulture, $"Round {round} of {most}: CI failed; a fix runs next");

    /// <summary>What a card says when CI failed on it, <paramref name="ciFailed"/> as the merge check
    /// words it, and no fix round is left for it, or the project gives none: it waits for the owner,
    /// never stopped.</summary>
    public static string CiUsedUp(string ciFailed) => $"{ciFailed}; the fix rounds are used up";

    /// <summary>What a card says when the fix its failed CI, <paramref name="ciFailed"/>, started
    /// moved nothing on its branch: its developer found the failure not the card's, and the owner
    /// reads why.</summary>
    public static string CiUnchanged(string ciFailed) => $"{ciFailed}; the developer changed nothing";

    /// <summary>What a setup says when the trial of its recipe failed and round
    /// <paramref name="round"/> of <paramref name="most"/> is next.</summary>
    public static string TrialFailed(int round, int most) =>
        string.Create(CultureInfo.InvariantCulture, $"Round {round} of {most}: the trial of its recipe failed; a fix runs next");

    /// <summary>What a card says while its fix waits to be handed out: round
    /// <paramref name="round"/>'s line, <see cref="CheckFailed"/>'s when a failed recheck started it,
    /// <paramref name="checkFailed"/>, <see cref="CiFailed"/>'s when failed CI did,
    /// <paramref name="ciFailed"/>, and otherwise <see cref="Asked"/>'s, or <see cref="Commented"/>
    /// for the owner's comment.</summary>
    public static string Waiting(int? round, int most, bool checkFailed = false, bool ciFailed = false) => round is { } r
        ? checkFailed ? CheckFailed(r, most) : ciFailed ? CiFailed(r, most) : Asked(r, most)
        : Commented;

    /// <summary>What a card says while its fix runs: round <paramref name="round"/> of
    /// <paramref name="most"/>, or a line of its own for the owner's comment.</summary>
    public static string Fixing(int? round, int most) => round is { } r
        ? string.Create(CultureInfo.InvariantCulture, $"Round {r} of {most}: the developer is fixing it")
        : "The developer is answering your comment";
}