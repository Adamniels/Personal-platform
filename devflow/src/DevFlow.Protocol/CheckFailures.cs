using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DevFlow.Protocol;

/// <summary>
/// The lines of a check's whole output that show what failed, which the worker sends with the
/// check's last lines, so a run that tries again after a failed check, and the card's page, see the
/// failing test however far above the last lines it was printed. Plain code, for any project: a
/// line is a failure when it is one a common test tool prints for one, xUnit's and
/// <c>dotnet test</c>'s, pytest's, Vitest's, <c>cargo test</c>'s, a shell test's <c>FAIL</c> line,
/// and a compiler's error with its code. Each such line is shown with <see cref="Before"/> lines
/// before it and <see cref="After"/> after, where its message is; places that touch are one. At most
/// <see cref="MostLines"/> lines and <see cref="MostCharacters"/> characters, the earliest places
/// first, and a line saying how many failure lines are left out when some are. Empty when nothing is
/// recognised. See "The worker" in devflow/README.md.
/// </summary>
public static partial class CheckFailures
{
    /// <summary>The lines shown before a failure's line.</summary>
    public const int Before = 2;

    /// <summary>The lines shown after a failure's line, where its message is.</summary>
    public const int After = 10;

    /// <summary>The most lines of an excerpt, the lines that say where each place is and what is
    /// left out among them.</summary>
    public const int MostLines = 150;

    /// <summary>The most characters of a line shown; a longer one is cut, with an ellipsis.</summary>
    public const int MostLineCharacters = 300;

    /// <summary>The most characters of an excerpt, which Dev flow also keeps at most, by
    /// <see cref="Cut"/>, a scrubbed one being longer than the value it replaced.</summary>
    public const int MostCharacters = 64_000;

    /// <summary>
    /// The excerpt of <paramref name="output"/>, a check's whole output: each place that shows a
    /// failure, under a line naming its first and last line of the output's, the earliest first,
    /// as many as fit; and a line saying how many are left out, when some are. Colours a tool
    /// printed are removed. Empty when no line is recognised.
    /// </summary>
    public static string Of(string output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var lines = output.Split('\n');
        if (lines.Length > 0 && lines[^1].Length == 0)
        {
            lines = lines[..^1];
        }

        for (var i = 0; i < lines.Length; i++)
        {
            lines[i] = Colour().Replace(lines[i], "").TrimEnd('\r');
        }

        var places = new List<(int First, int Last)>();
        var failures = new List<int>();
        for (var i = 0; i < lines.Length; i++)
        {
            if (!IsFailure(lines[i]))
            {
                continue;
            }

            failures.Add(i);
            var first = Math.Max(0, i - Before);
            var last = Math.Min(lines.Length - 1, i + After);
            if (places.Count > 0 && first <= places[^1].Last + 1)
            {
                places[^1] = (places[^1].First, last);
            }
            else
            {
                places.Add((first, last));
            }
        }

        if (places.Count == 0)
        {
            return "";
        }

        var excerpt = new StringBuilder();
        var used = 0;
        var shown = 0;
        // The output's lines shown, to count the failure lines that are not.
        var shownLines = new List<(int First, int Last)>();
        // Room for the line saying what is left out, and the blank line before it.
        const int Room = MostLines - 2;
        foreach (var (first, last) in places)
        {
            var header = string.Create(CultureInfo.InvariantCulture, $"Lines {first + 1} to {last + 1} of {lines.Length}:\n");
            var take = Math.Min(last - first + 1, Room - used - (shown > 0 ? 2 : 1));
            // A place is shown whole, unless it is the first and alone does not fit.
            if (take < last - first + 1 && shown > 0)
            {
                break;
            }

            var block = new StringBuilder(shown > 0 ? "\n" : "").Append(header);
            for (var i = first; i < first + take; i++)
            {
                var line = lines[i];
                block.Append(line.Length > MostLineCharacters ? $"{line[..MostLineCharacters]}…" : line).Append('\n');
            }

            if (excerpt.Length + block.Length > MostCharacters - 200)
            {
                break;
            }

            excerpt.Append(block);
            shownLines.Add((first, first + take - 1));
            used += take + (shown > 0 ? 2 : 1);
            shown++;
            if (take < last - first + 1)
            {
                break;
            }
        }

        // Each failure line not shown, those cut from a long place among them.
        var leftOut = failures.Count(i => !shownLines.Exists(s => s.First <= i && i <= s.Last));
        if (leftOut > 0)
        {
            excerpt.Append(CultureInfo.InvariantCulture, $"\n{leftOut} more {(leftOut == 1 ? "failure line in the output is" : "failure lines in the output are")} left out.\n");
        }

        return excerpt.ToString();
    }

    /// <summary><paramref name="excerpt"/> as it is when it has at most
    /// <see cref="MostCharacters"/>; otherwise its first ones, one fewer where the cut would split a
    /// surrogate pair. What Dev flow keeps of an excerpt a worker sent.</summary>
    public static string Cut(string excerpt)
    {
        ArgumentNullException.ThrowIfNull(excerpt);
        if (excerpt.Length <= MostCharacters)
        {
            return excerpt;
        }

        var end = char.IsHighSurrogate(excerpt[MostCharacters - 1]) ? MostCharacters - 1 : MostCharacters;
        return excerpt[..end];
    }

    /// <summary>Whether <paramref name="line"/>, its colours removed, is one a common test tool
    /// prints for a failure.</summary>
    public static bool IsFailure(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        return Failure().IsMatch(line);
    }

    // xUnit's [FAIL] and dotnet test's "Failed <name> [4 ms]" and "Failed!"; pytest's section
    // heading, its E lines and short summary, and its "1 failed" line; Vitest's FAIL, its ×, and its
    // "Tests  1 failed"; cargo test's "... FAILED", its "---- <name> stdout ----", a panic and "test
    // result: FAILED"; a shell test's FAIL line; and an error with its code, a compiler's.
    [GeneratedRegex(
        """
        \[FAIL\]\s*$
        |^\s*Failed\s+\S.*\[[^\]]*\d[^\]]*\]\s*$
        |^\s*Failed!\s
        |^_{3,}\s.+\s_{3,}$
        |^E\s{2,}\S
        |^(FAILED|ERROR)\s+\S+(::|\.py\b)
        |^=+\s.*\b\d+\s(failed|errors?)\b.*=+$
        |^\s*FAIL\b
        |^\s*[×✗✕]\s+\S
        |^\s*(Test\sFiles|Tests)\s+\d+\sfailed
        |^test\s\S+\s\.\.\.\sFAILED$
        |^----\s\S+\sstdout\s----$
        |^thread\s'.*'\spanicked\sat\b
        |^test\sresult:\sFAILED\b
        |^error\[E\d+\]:\s
        |\berror\s[A-Z]{2,}\d+:
        """,
        RegexOptions.IgnorePatternWhitespace | RegexOptions.CultureInvariant)]
    private static partial Regex Failure();

    /// <summary>A terminal's colour or cursor escape.</summary>
    [GeneratedRegex(@"\x1B\[[0-9;?]*[ -/]*[@-~]", RegexOptions.CultureInvariant)]
    private static partial Regex Colour();
}