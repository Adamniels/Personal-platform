using DevFlow.Protocol;

namespace DevFlow.Worker.Tests.Build;

/// <summary>
/// The lines of a check's whole output that show what failed, which the worker sends with the
/// check's last lines: the lines common test tools print for a failure, with some lines around
/// each, within a fixed size. See "The worker" in devflow/README.md.
/// </summary>
public sealed class CheckFailuresTests
{
    /// <summary><paramref name="count"/> lines of a passing area, numbered from
    /// <paramref name="from"/>.</summary>
    private static string Noise(int count, int from = 1) =>
        string.Concat(Enumerable.Range(from, count).Select(i => $"  passed step {i}\n"));

    [Fact]
    public void AnXunitFailureFarAboveTheLastLinesIsFoundWithItsMessage()
    {
        // As #563's check: two failed tests at line 752 of 1 622, the check going on after.
        var output = Noise(745)
            + "[xUnit.net 00:00:05.12]     DevFlow.Tests.ReasonTests.TheGatesReasonsBecomeWords [FAIL]\n"
            + "[xUnit.net 00:00:05.12]       Assert.Equal() Failure: Strings differ\n"
            + "  Failed DevFlow.Tests.ReasonTests.TheMentionsTheReaderKnowsAreTheRunners [4 ms]\n"
            + "  Error Message:\n"
            + "   Assert.Contains() Failure: Sub-string not found\n"
            + "  Stack Trace:\n"
            + "     at DevFlow.Tests.ReasonTests.TheMentionsTheReaderKnowsAreTheRunners() in ReasonTests.cs:line 40\n"
            + "Failed!  - Failed:     2, Passed:  1479, Skipped:     0, Total:  1481, Duration: 3 m\n"
            + Noise(860, 800)
            + "FAIL dotnet-devflow (346s)\n"
            + "check: failed\n";

        var excerpt = CheckFailures.Of(output);

        Assert.Contains("DevFlow.Tests.ReasonTests.TheGatesReasonsBecomeWords [FAIL]", excerpt, StringComparison.Ordinal);
        Assert.Contains("Assert.Equal() Failure: Strings differ", excerpt, StringComparison.Ordinal);
        Assert.Contains("Failed DevFlow.Tests.ReasonTests.TheMentionsTheReaderKnowsAreTheRunners [4 ms]", excerpt, StringComparison.Ordinal);
        Assert.Contains("Assert.Contains() Failure: Sub-string not found", excerpt, StringComparison.Ordinal);
        Assert.Contains("FAIL dotnet-devflow (346s)", excerpt, StringComparison.Ordinal);
        // Where each place is, and the lines before it.
        Assert.Contains("Lines 744 to 763 of 1615:", excerpt, StringComparison.Ordinal);
        Assert.Contains("  passed step 744\n", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("  passed step 700\n", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("left out", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void PytestsFailuresAreFound()
    {
        var output = Noise(40)
            + "______________________________ test_reads_a_card ______________________________\n"
            + "\n"
            + "    def test_reads_a_card():\n"
            + ">       assert read(1) == 2\n"
            + "E       assert 1 == 2\n"
            + "E        +  where 1 = read(1)\n"
            + "\n"
            + "tests/test_cards.py:12: AssertionError\n"
            + Noise(40, 100)
            + "=========================== short test summary info ============================\n"
            + "FAILED tests/test_cards.py::test_reads_a_card - assert 1 == 2\n"
            + "========================= 1 failed, 88 passed in 2.31s =========================\n";

        var excerpt = CheckFailures.Of(output);

        Assert.Contains("test_reads_a_card ____", excerpt, StringComparison.Ordinal);
        Assert.Contains("E       assert 1 == 2", excerpt, StringComparison.Ordinal);
        Assert.Contains("tests/test_cards.py:12: AssertionError", excerpt, StringComparison.Ordinal);
        Assert.Contains("FAILED tests/test_cards.py::test_reads_a_card - assert 1 == 2", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void VitestsFailuresAreFoundWithoutTheirColours()
    {
        var output = Noise(30)
            + " \u001b[31m×\u001b[39m src/card.test.tsx > Card > shows the excerpt 12ms\n"
            + Noise(30, 200)
            + "\u001b[31m FAIL \u001b[39m src/card.test.tsx > Card > shows the excerpt\n"
            + "AssertionError: expected 'a' to be 'b' // Object.is equality\n"
            + " ❯ src/card.test.tsx:40:18\n"
            + Noise(30, 300)
            + " Test Files  1 failed | 40 passed (41)\n"
            + "      Tests  1 failed | 600 passed (601)\n";

        var excerpt = CheckFailures.Of(output);

        Assert.Contains(" × src/card.test.tsx > Card > shows the excerpt 12ms", excerpt, StringComparison.Ordinal);
        Assert.Contains(" FAIL  src/card.test.tsx > Card > shows the excerpt", excerpt, StringComparison.Ordinal);
        Assert.Contains("AssertionError: expected 'a' to be 'b'", excerpt, StringComparison.Ordinal);
        Assert.Contains("Tests  1 failed | 600 passed (601)", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("\u001b", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void CargoTestsFailuresAreFound()
    {
        var output = Noise(30)
            + "test cards::reads_a_card ... FAILED\n"
            + Noise(30, 100)
            + "failures:\n"
            + "\n"
            + "---- cards::reads_a_card stdout ----\n"
            + "thread 'cards::reads_a_card' panicked at src/cards.rs:12:5:\n"
            + "assertion `left == right` failed\n"
            + "  left: 1\n"
            + " right: 2\n"
            + Noise(30, 200)
            + "test result: FAILED. 40 passed; 1 failed; 0 ignored\n";

        var excerpt = CheckFailures.Of(output);

        Assert.Contains("test cards::reads_a_card ... FAILED", excerpt, StringComparison.Ordinal);
        Assert.Contains("thread 'cards::reads_a_card' panicked at src/cards.rs:12:5:", excerpt, StringComparison.Ordinal);
        Assert.Contains("assertion `left == right` failed", excerpt, StringComparison.Ordinal);
        Assert.Contains("test result: FAILED. 40 passed; 1 failed; 0 ignored", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheShellTestsFailLinesAreFound()
    {
        var output = Noise(30)
            + "ok   the gate merges a low risk pull request\n"
            + "FAIL the gate leaves a high risk pull request to the owner\n"
            + "ok   the gate reads the verdict\n"
            + Noise(30, 100);

        var excerpt = CheckFailures.Of(output);

        Assert.Contains("FAIL the gate leaves a high risk pull request to the owner", excerpt, StringComparison.Ordinal);
        Assert.Contains("ok   the gate merges a low risk pull request", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void ACheckThatPrintsNothingKnownHasNoExcerpt()
    {
        Assert.Equal("", CheckFailures.Of(Noise(500) + "something went wrong\nexit 1\n"));
        Assert.Equal("", CheckFailures.Of(""));
        // Words that only look like a failure inside a sentence are not one.
        Assert.Equal("", CheckFailures.Of("the tests that failed before now pass\nno FAILures here\n"));
    }

    [Fact]
    public void PlacesThatTouchAreOne()
    {
        var output = Noise(10) + "FAIL one\n" + Noise(3, 20) + "FAIL two\n" + Noise(30, 40);

        var excerpt = CheckFailures.Of(output);

        Assert.Single(excerpt.Split("Lines ", StringSplitOptions.None).Skip(1));
        Assert.Contains("FAIL one\n", excerpt, StringComparison.Ordinal);
        Assert.Contains("FAIL two\n", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void TheExcerptHasAFixedSizeAndSaysHowManyFailuresItLeavesOut()
    {
        var output = string.Concat(Enumerable.Range(1, 100).Select(i => $"{Noise(20)}FAIL test {i}\n"));

        var excerpt = CheckFailures.Of(output);

        Assert.True(excerpt.Split('\n').Length <= CheckFailures.MostLines + 2, $"{excerpt.Split('\n').Length} lines");
        Assert.True(excerpt.Length <= CheckFailures.MostCharacters);
        Assert.Contains("FAIL test 1\n", excerpt, StringComparison.Ordinal);
        var shown = Enumerable.Range(1, 100).Count(i => excerpt.Contains($"FAIL test {i}\n", StringComparison.Ordinal));
        Assert.Contains($"{100 - shown} more failure lines in the output are left out.", excerpt, StringComparison.Ordinal);
        Assert.EndsWith("are left out.\n", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void FailuresThatTouchPastTheSizeAreCountedAsLeftOut()
    {
        // As a test class failing whole: 40 failures one after another, each within the lines
        // after the one before, so they are one place, longer than the excerpt.
        var output = Noise(30)
            + string.Concat(Enumerable.Range(1, 40).Select(i => $"FAIL test {i}\n{Noise(8, i * 10)}"))
            + Noise(30, 1000);

        var excerpt = CheckFailures.Of(output);

        Assert.True(excerpt.Split('\n').Length <= CheckFailures.MostLines + 2, $"{excerpt.Split('\n').Length} lines");
        Assert.Single(excerpt.Split("Lines ", StringSplitOptions.None).Skip(1));
        Assert.Contains("FAIL test 1\n", excerpt, StringComparison.Ordinal);
        Assert.DoesNotContain("FAIL test 40\n", excerpt, StringComparison.Ordinal);
        var shown = Enumerable.Range(1, 40).Count(i => excerpt.Contains($"FAIL test {i}\n", StringComparison.Ordinal));
        Assert.Contains($"{40 - shown} more failure lines in the output are left out.", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void ALoggersErrorLineIsNotAFailure()
    {
        Assert.False(CheckFailures.IsFailure("ERROR Could not reach the cache, going on without it"));
        Assert.False(CheckFailures.IsFailure("error: pathspec 'x' did not match any file(s) known to git"));
        Assert.True(CheckFailures.IsFailure("ERROR tests/test_cards.py::test_reads_a_card - KeyError: 'a'"));
        Assert.True(CheckFailures.IsFailure("ERROR tests/test_cards.py - ImportError: no module named x"));
        Assert.True(CheckFailures.IsFailure("FAILED tests/test_cards.py::test_reads_a_card - assert 1 == 2"));
        Assert.True(CheckFailures.IsFailure("error[E0308]: mismatched types"));
    }

    [Fact]
    public void ALongLineIsCut()
    {
        var excerpt = CheckFailures.Of($"FAIL {new string('x', 5000)}\n");

        Assert.True(excerpt.Length < 1000, $"{excerpt.Length} characters");
        Assert.Contains("FAIL xxx", excerpt, StringComparison.Ordinal);
    }

    [Fact]
    public void WhatDevFlowKeepsIsCutToTheSameSize()
    {
        Assert.Equal("short", CheckFailures.Cut("short"));
        Assert.Equal(CheckFailures.MostCharacters, CheckFailures.Cut(new string('x', CheckFailures.MostCharacters * 2)).Length);
    }
}