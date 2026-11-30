using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Protocol;

namespace DevFlow.Tests.Setup;

/// <summary>
/// A setup's report answers a review as a card's does, as Settled in the slice "Replies name the
/// finding they answer": it carries <c>replies</c> in the same form, <c>{to, answer}</c>, empty on a
/// first setup, and its <c>decisions</c> keep only real decisions. A setup report stored before it
/// had <c>replies</c> still reads, by <see cref="SetupReport.TryReadStored"/>. See "Setting up a
/// project" in devflow/README.md.
/// </summary>
public sealed class SetupReportTests
{
    [Fact]
    public void ASetupReportHasReplies()
    {
        // A first setup answers nothing: its replies are empty.
        var first = SetupRunTests.Report();
        Assert.True(SetupReport.TryRead(JsonSerializer.SerializeToElement(first), out var read, out var error), error);
        Assert.Empty(read.Replies);

        // A fix's replies, each naming a label.
        var fix = SetupRunTests.Report();
        fix["replies"] = new JsonArray(
            new JsonObject { ["to"] = "B1", ["answer"] = "Installed only what the check needs." },
            new JsonObject { ["to"] = "C1", ["answer"] = "Dropped Redis, as you asked." });
        Assert.True(SetupReport.TryRead(JsonSerializer.SerializeToElement(fix), out var fixedUp, out error), error);
        Assert.Equal(["B1", "C1"], fixedUp.Replies.Select(reply => reply.To));

        // The form is a card's: `to` is a label, `finding` is not in it, and `replies` is required.
        fix["replies"] = new JsonArray(new JsonObject { ["to"] = "the recipe", ["answer"] = "Fixed." });
        Assert.False(SetupReport.TryRead(JsonSerializer.SerializeToElement(fix), out _, out error));
        Assert.StartsWith("replies:", error, StringComparison.Ordinal);
        fix["replies"] = new JsonArray(new JsonObject { ["finding"] = "The recipe", ["answer"] = "Fixed." });
        Assert.False(SetupReport.TryRead(JsonSerializer.SerializeToElement(fix), out _, out _));
        fix.Remove("replies");
        Assert.False(SetupReport.TryRead(JsonSerializer.SerializeToElement(fix), out _, out _));
        Assert.Contains("replies", SetupReport.Schema()["required"]!.AsArray().Select(name => (string)name!));

        // A setup report stored before it had replies still reads, with none.
        Assert.True(SetupReport.TryReadStored(JsonSerializer.SerializeToElement(fix), out var stored));
        Assert.Empty(stored.Replies);
        Assert.Equal("Wrote a recipe with Postgres, and a check that starts it.", stored.Summary);
    }
}