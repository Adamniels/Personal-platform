using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

using DevFlow.Protocol;

namespace DevFlow.PullRequests;

/// <summary>What a built card's pull request says, from its report and its run.</summary>
/// <param name="Card">The card's issue number, which the pull request closes.</param>
/// <param name="RunId">The run that built it, which the last line names.</param>
/// <param name="Report">The run's report, read into its form.</param>
/// <param name="Check">The check Dev flow ran, from the project's <c>.devflow/project.json</c>;
/// null for a run handed out before runs kept it.</param>
/// <param name="Commit">The commit the check ran on, the branch's head.</param>
/// <param name="ExitCode">How the check ended.</param>
/// <param name="Pictures">The pictures the worker took of the commit, null when it tried none.</param>
/// <param name="Feature">The number of the feature the card is a card of, null for a card on its
/// own; its pull request goes into the feature's branch, and closes nothing.</param>
/// <param name="OwnRecipe">Whether a trial ran the check on a worker built from the commit's own
/// <c>.devflow/</c>, the card's change touching it, see <see cref="Trials.CardTrials"/>.</param>
public sealed record PullRequestSource(int Card, Guid RunId, Report Report, string? Check, string Commit, int ExitCode, PullRequestPictures? Pictures = null, int? Feature = null, bool OwnRecipe = false);

/// <summary>The pictures a pull request's body embeds: the repository they are in, on
/// <see cref="PageShots.Branch"/>, their names as the worker's result listed them, and its note.</summary>
/// <param name="Owner">The repository's owner, as connected.</param>
/// <param name="Name">The repository's name, as connected.</param>
public sealed record PullRequestPictures(string Owner, string Name, IReadOnlyList<string> Names, string? Note);

/// <summary>
/// A built card's pull request body, in the layout this repository's runner wrote its own, so
/// the owner reads Dev flow's pull requests as he read the runner's: Summary with the one <c>Closes</c> line, or for a card of a
/// feature the feature it is a card of, Tasks, Decisions the
/// agent made, Verification, Follow ups, and a last line that leads back to the card and the run.
/// See "The pull request Dev flow opens" in devflow/README.md.
/// </summary>
public static partial class PullRequestText
{
    /// <summary>The body, its sections in their order, each a level two heading with a blank line
    /// around it, and a newline at its end.</summary>
    public static string Body(PullRequestSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var report = source.Report;
        var body = new StringBuilder();
        Section(body, "Summary");
        body.Append(Text(report.Summary)).Append("\n\n");
        // GitHub's closing keywords close an issue only from a pull request into the default
        // branch, so a card of a feature, whose pull request goes into the feature's branch, says
        // whose it is instead; the app closes the card itself when it lands there.
        body.Append(source.Feature is { } feature
            ? string.Create(CultureInfo.InvariantCulture, $"Card #{source.Card} of the feature #{feature}.\n\n")
            : string.Create(CultureInfo.InvariantCulture, $"Closes #{source.Card}\n\n"));

        Section(body, "Tasks");
        List(body, report.Tasks.Select(task => $"[{(task.Done ? 'x' : ' ')}] {Text(task.Text)}"));

        Section(body, "Decisions the agent made");
        List(body, report.Decisions.Select(Decision));

        Section(body, "Verification");
        body.Append(CultureInfo.InvariantCulture, $"Dev flow ran {Code(source.Check ?? "the project's check")} on {source.Commit[..Math.Min(7, source.Commit.Length)]}: exit {source.ExitCode}.");
        if (source.OwnRecipe)
        {
            // The change touches .devflow/, so the check ran on a worker built from it, not on the
            // default branch's recipe.
            body.Append(CultureInfo.InvariantCulture, $" {Trials.CardTrials.OwnRecipe}: the change touches `.devflow/`, so a worker built from that commit's `.devflow/` ran it.");
        }

        body.Append("\n\n");
        foreach (var test in report.Tests)
        {
            body.Append(CultureInfo.InvariantCulture, $"- {Text(test.What)}: {Text(test.Result)}\n");
        }

        if (report.Tests.Count > 0)
        {
            body.Append('\n');
        }

        Pages(body, report.Pages);

        if (source.Pictures is { } pictures)
        {
            Pictures(body, source, pictures);
        }

        Section(body, "Follow ups");
        List(body, report.FollowUps.Select(Text));

        body.Append(CultureInfo.InvariantCulture, $"Built by Dev flow for #{source.Card}, run {source.RunId}.\n");
        return body.ToString();
    }

    /// <summary>The pages the change affects, under Verification, each with why, and one the agent
    /// did not look at itself marked so; nothing when the report names none. A page not looked at
    /// stops nothing by itself.</summary>
    private static void Pages(StringBuilder body, IReadOnlyList<ReportPage> pages)
    {
        if (pages.Count == 0)
        {
            return;
        }

        body.Append("The pages the change affects:\n\n");
        foreach (var page in pages)
        {
            var parts = new List<string> { $"{Code(page.Path)}:" };
            AddSentence(parts, "", page.Why);
            if (!page.Looked)
            {
                parts.Add(NotLooked);
            }

            body.Append("- ").Append(string.Join(' ', parts)).Append('\n');
        }

        body.Append('\n');
    }

    /// <summary>How a page the agent did not look at is marked in the body.</summary>
    internal const string NotLooked = "**The agent did not look at this page.**";

    /// <summary>
    /// The pictures, under Verification, as this repository's agents embed theirs: each an image
    /// whose address is the file on <see cref="PageShots.Branch"/>, under the commit's folder, with
    /// the owner and name escaped and the picture's name one the result's rules allowed; then the
    /// worker's note, as text. The addresses need a GitHub session, as every image in a private
    /// repository's body does, and the page never reads them.
    /// </summary>
    private static void Pictures(StringBuilder body, PullRequestSource source, PullRequestPictures pictures)
    {
        var names = pictures.Names.Where(PageShots.IsName).ToList();
        if (names.Count > 0)
        {
            body.Append("Screenshots the worker took of the commit, desktop and 390px phone width:\n\n");
            var folder = PageShots.Folder(source.Card, source.Commit);
            foreach (var name in names)
            {
                body.Append(CultureInfo.InvariantCulture, $"![{name}](https://github.com/{Uri.EscapeDataString(pictures.Owner)}/{Uri.EscapeDataString(pictures.Name)}/blob/{PageShots.Branch}/{folder}/{name}.png?raw=true)\n");
            }

            body.Append('\n');
        }

        if (pictures.Note is { } note && Text(note) is { Length: > 0 } said)
        {
            body.Append(said).Append("\n\n");
        }
    }

    /// <summary>A decision as one line, headed by its question in bold where it has one: then what
    /// was chosen, after <c>Chosen:</c> when a question heads it, the alternative and why, each a
    /// sentence and each left out when the agent wrote nothing for it; one marked for the owner
    /// begins <c>**For you.**</c>. A decision stored before decisions had a question is headed by
    /// what was chosen, as before.</summary>
    internal static string Decision(ReportDecision decision)
    {
        ArgumentNullException.ThrowIfNull(decision);
        var parts = new List<string>();
        if (decision.ForOwner)
        {
            parts.Add("**For you.**");
        }

        var asked = decision.Question is { } question ? Text(question) : "";
        if (asked.Length > 0)
        {
            parts.Add($"**{asked}**");
        }

        AddSentence(parts, asked.Length > 0 ? "Chosen: " : "", decision.Chosen);
        AddSentence(parts, "Alternative: ", decision.Alternative);
        AddSentence(parts, "Why: ", decision.Why);
        return string.Join(' ', parts);
    }

    private static void AddSentence(List<string> parts, string label, string text)
    {
        var said = Text(text);
        if (said.Length == 0)
        {
            return;
        }

        parts.Add(label + (said[^1] is '.' or '!' or '?' ? said : said + "."));
    }

    private static void Section(StringBuilder body, string heading) =>
        body.Append("## ").Append(heading).Append("\n\n");

    /// <summary>Each item as a list item, or <c>None.</c> when there is none.</summary>
    private static void List(StringBuilder body, IEnumerable<string> items)
    {
        var any = false;
        foreach (var item in items)
        {
            body.Append("- ").Append(item).Append('\n');
            any = true;
        }

        body.Append(any ? "\n" : "None.\n\n");
    }

    /// <summary>
    /// Text from the report, the agent's and so data, made safe to place inside one of the body's
    /// sections: one line, so it cannot begin a block of its own, a heading, a fence, a quote or a
    /// table; <c>&amp;</c>, <c>&lt;</c> and <c>&gt;</c> written as entities, so no HTML, a comment
    /// that would hide the sections after it among them, is inserted; its backslashes and backticks
    /// escaped, so no backslash of the agent's can undo an escape and the only code spans are the
    /// ones made here; a <c>#</c> it begins with escaped, so a list item cannot hold a heading; a
    /// closing keyword followed by an issue, <c>Closes #12</c>, <c>fixes owner/name#3</c> or an
    /// issue's address, with the keyword in a code span, so it closes nothing; and an <c>@</c>
    /// mention in a code span, so the app notifies nobody. What it says is kept, to be read.
    /// </summary>
    internal static string Text(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var c in OneLine(text))
        {
            line.Append(c switch
            {
                '&' => "&amp;",
                '<' => "&lt;",
                '>' => "&gt;",
                '\\' => "\\\\",
                '`' => "\\`",
                _ => c.ToString(),
            });
        }

        var safe = line.ToString();
        if (safe.StartsWith('#'))
        {
            safe = "\\" + safe;
        }

        safe = ClosingKeyword().Replace(safe, match => $"`{match.Value}`");
        return Mention().Replace(safe, match => $"`{match.Value}`");
    }

    /// <summary>A keyword GitHub closes an issue with, when what follows it, after an optional
    /// colon, is an issue: <c>#12</c>, <c>GH-12</c>, <c>owner/name#12</c> or an address. Emphasis
    /// around the keyword or the issue, <c>**Closes** #12</c> or <c>fixes _#12_</c>, does not hide
    /// one, since whether GitHub reads through it is not something to rely on.</summary>
    [GeneratedRegex(@"(?<![a-z0-9])(?:close[sd]?|fix(?:e[sd])?|resolve[sd]?)(?![a-z0-9])(?=[*_]*:?[*_]*\s+[*_]*(?:#\d|GH-\d|[\w.-]+/[\w.-]+#\d|https?://))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ClosingKeyword();

    /// <summary>An <c>@</c> mention of a login or a team, as GitHub notifies one: not inside a word,
    /// such as an address.</summary>
    [GeneratedRegex(@"(?<!\w)@[A-Za-z0-9](?:[A-Za-z0-9-]{0,38})(?:/[A-Za-z0-9_.-]+)?", RegexOptions.CultureInvariant)]
    private static partial Regex Mention();

    /// <summary>Every kind of line break made a space, and the ends trimmed.</summary>
    private static string OneLine(string text)
    {
        var line = new StringBuilder(text.Length);
        foreach (var c in text)
        {
            line.Append(c is '\r' or '\n' or '\u0085' or '\u2028' or '\u2029' or '\v' or '\f' ? ' ' : c);
        }

        return line.ToString().Trim();
    }

    /// <summary>A code span of <paramref name="text"/> made one line, fenced with one backtick more
    /// than its longest run of them, and padded when it begins or ends with one, as CommonMark
    /// reads a code span.</summary>
    internal static string Code(string text)
    {
        var line = OneLine(text);
        var longest = 0;
        var run = 0;
        foreach (var c in line)
        {
            run = c == '`' ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }

        var fence = new string('`', longest + 1);
        var pad = line.StartsWith('`') || line.EndsWith('`') ? " " : "";
        return $"{fence}{pad}{line}{pad}{fence}";
    }
}