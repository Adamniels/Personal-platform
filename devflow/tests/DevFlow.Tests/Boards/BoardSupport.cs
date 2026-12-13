using DevFlow.Boards;

namespace DevFlow.Tests.Boards;

/// <summary>What the board's tests share: the project's fix rounds, the user's zone, now, and a
/// card or issue as the board places it.</summary>
internal static class BoardSupport
{
    public const int MostRounds = 3;

    /// <summary>The fix rounds the project gives a whole feature.</summary>
    public const int MostFeatureRounds = 2;

    public static readonly TimeZoneInfo Stockholm = DevFlowTime.DefaultZone;

    public static readonly DateTimeOffset Now = new(2026, 12, 3, 12, 0, 0, TimeSpan.Zero);

    /// <summary>A card on its own, queued unless said.</summary>
    public static BoardEntry Card(int number, string state = "queued") => new()
    {
        Number = number,
        Title = $"Card {number}",
        WebUrl = $"https://github.com/Adamniels/Personal-platform/issues/{number}",
        State = state,
        PickupLabelled = true,
        Started = DevFlow.Cards.CardStore.Started(state, 0),
    };

    /// <summary>An open issue of the project that is no card.</summary>
    public static BoardEntry Issue(int number) => new()
    {
        Number = number,
        Title = $"Issue {number}",
        WebUrl = $"https://github.com/Adamniels/Personal-platform/issues/{number}",
    };

    /// <summary>A labelled feature in <paramref name="state"/>, started two days ago.</summary>
    public static BoardFeature WholeFeature(int number, string state) =>
        new(number, $"Feature {number}", $"https://github.com/Adamniels/Personal-platform/issues/{number}", state, false, Now.AddDays(-2), Now.AddDays(-1));

    /// <summary>Words joined, so a row of a table compares as one value.</summary>
    public static string Joined(IEnumerable<string> words) => string.Join(", ", words);
}