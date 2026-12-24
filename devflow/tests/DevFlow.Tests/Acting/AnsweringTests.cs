using System.Text.Json;
using System.Text.Json.Nodes;

using DevFlow.Reading;
using DevFlow.Tests.Boards;
using DevFlow.Tests.Features;
using DevFlow.Tests.PullRequests;

using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DevFlow.Tests.Acting;

/// <summary>
/// When an action from the page answers. Once GitHub did what was asked, merging a card or a
/// feature, every send back and every action of the board's route ask for the project's read, do
/// not wait for it, and answer <c>204</c>, so the page hears as soon as GitHub has and follows the
/// result itself; the read goes on without the request. A refusal for which the project is read
/// first still waits for that read, since it says it was read again. Against real Postgres and the
/// fake code host, the read held where the fake lists the open pull requests. See "Acting from the
/// page" in devflow/README.md and devflow/docs/devflow-architecture.md.
/// </summary>
public sealed class AnsweringTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    private static Guid User => Jobs.Jobs.User;

    /// <summary>Longer than any answer that does not wait for the read takes, and far shorter
    /// than the test's own limit: the app's clock does not move by itself, so a route that waits
    /// for the held read would wait past it.</summary>
    private static readonly TimeSpan Answers = TimeSpan.FromSeconds(30);

    /// <summary>Each action a route answers at once, as the page asks for it.</summary>
    public static TheoryData<string> Succeeding() =>
    [
        "merge a card", "send back a waiting card",
        "merge a feature", "send back a feature",
        "send back a landed card", "send back a decision",
        "start", "back_to_backlog", "hold", "release", "review", "unreview", "priority", "done",
    ];

    [Theory]
    [MemberData(nameof(Succeeding))]
    public async Task ASuccessfulActionAnswersBeforeTheProjectIsRead(string action)
    {
        await using var jobs = await Ready(action);
        var press = await Press(jobs, action);
        var lists = jobs.Routes.Host.Lists(User);
        var hold = Hold(jobs);

        var answer = await press(null).WaitAsync(Answers, Ct);

        Assert.True(answer.Response.StatusCode == StatusCodes.Status204NoContent, $"{action}: {answer.Response.StatusCode} {await Harness.Body(answer)}");
        // The read it asked for has started and is held: the answer did not wait for it.
        await jobs.Routes.Host.ListStarted.Task.WaitAsync(Answers, Ct);
        Assert.False(Refresher(jobs).Settled(jobs.Project).IsCompleted);

        // Let through, the read runs to its end, and is stored.
        await Release(jobs, hold);
        Assert.True(jobs.Routes.Host.Lists(User) > lists);
        Assert.NotNull((await DevFlow.Tests.Reading.Reading.StoredRead(jobs.Routes.Database, jobs.Project))?.LastSuccessAt);
    }

    /// <summary>Each refusal the project is read for first.</summary>
    public static TheoryData<string> ReadFirst() => ["a head that moved", "GitHub not answering"];

    [Theory]
    [MemberData(nameof(ReadFirst))]
    public async Task ARefusedActionStillWaitsForTheRead(string refusal)
    {
        await using var jobs = await Ready(refusal == "a head that moved" ? "merge a card" : "hold");
        Func<CancellationToken?, Task<HttpContext>> press;
        int status;
        if (refusal == "a head that moved")
        {
            press = aborted => jobs.Routes.App.SendJson("POST", $"/devflow/api/projects/{jobs.Project}/cards/{WaitingCard}/merge", Contract.Token, JsonSerializer.Serialize(new { head_commit = new string('f', 40) }), aborted);
            status = StatusCodes.Status409Conflict;
        }
        else
        {
            press = await Press(jobs, "hold");
            jobs.Fake.SetUnavailable(User, unavailable: true);
            status = StatusCodes.Status503ServiceUnavailable;
        }

        var hold = Hold(jobs);

        var answer = press(null);

        // Not answered while the read is held.
        await jobs.Routes.Host.ListStarted.Task.WaitAsync(Answers, Ct);
        await Task.Delay(500, Ct);
        Assert.False(answer.IsCompleted);

        // Answered once it is done, saying it was read again.
        await Release(jobs, hold);
        var problem = await Acting.Problem(await answer.WaitAsync(Answers, Ct), status);
        Assert.Contains("read again", (string)problem["detail"]!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task TheReadGoesOnWhenThePageIsGone()
    {
        await using var jobs = await Ready("merge a card");
        var press = await Press(jobs, "merge a card");
        var lists = jobs.Routes.Host.Lists(User);
        var hold = Hold(jobs);
        using var page = CancellationTokenSource.CreateLinkedTokenSource(Ct);
        // The browser gives the request up just after GitHub merged.
        jobs.Routes.Host.AfterMerge = () =>
        {
            page.Cancel();
            return Task.CompletedTask;
        };

        try
        {
            await press(page.Token).WaitAsync(Answers, Ct);
        }
        catch (OperationCanceledException) when (page.IsCancellationRequested)
        {
        }

        Assert.True(page.IsCancellationRequested);
        Assert.Single(jobs.Fake.Writes(User), write => write.Kind == "merge");

        // The read goes on, and stores the card merged, though nobody waits for it.
        await jobs.Routes.Host.ListStarted.Task.WaitAsync(Answers, Ct);
        await Release(jobs, hold);
        Assert.True(jobs.Routes.Host.Lists(User) > lists);
        Assert.Equal("done", (await Built.Card(jobs, WaitingCard)).State);
    }

    /// <summary>The card that waits for the owner, with Merge offered.</summary>
    private const int WaitingCard = 4;

    private static ProjectRefresher Refresher(Jobs.Jobs jobs) => jobs.Routes.App.Services.GetRequiredService<ProjectRefresher>();

    /// <summary>Holds the project's next read where it lists the open pull requests.</summary>
    private static TaskCompletionSource Hold(Jobs.Jobs jobs)
    {
        var hold = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.Routes.Host.ListStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        jobs.Routes.Host.Hold = hold;
        return hold;
    }

    /// <summary>Lets the held read through, and waits for every read of the project to end.</summary>
    private static async Task Release(Jobs.Jobs jobs, TaskCompletionSource hold)
    {
        jobs.Routes.Host.Hold = null;
        hold.SetResult();
        await Refresher(jobs).Settled(jobs.Project).WaitAsync(Answers, Ct);
    }

    /// <summary>A world in which <paramref name="action"/> is offered.</summary>
    private static async Task<Jobs.Jobs> Ready(string action)
    {
        switch (action)
        {
            case "merge a card" or "send back a waiting card":
                {
                    var jobs = await Jobs.Jobs.Start([Jobs.Jobs.Card(WaitingCard)], signIn: true);
                    var ran = await Built.Run(jobs, Built.Prepared());
                    await Merging.Merged.Waits(jobs, "always");
                    Merging.Merged.Ci(jobs, (string)ran["head_commit"]!, Merging.Merged.GreenRuns, Merging.Merged.GreenStatuses);
                    await Built.Review(jobs);
                    return jobs;
                }

            case "merge a feature" or "send back a feature":
                {
                    var jobs = await FeatureMerging.Feature();
                    await FeatureMerging.Reviewed(jobs);
                    return jobs;
                }

            case "send back a landed card" or "send back a decision":
                {
                    var jobs = await Ending.Feature(signIn: true);
                    await FeaturePage.Landed(jobs);
                    await FeatureMerging.Tell(jobs);
                    return jobs;
                }

            default:
                // The board's own world, the label the action takes off already on.
                return await Jobs.Jobs.Start(
                    BoardActTests.World(action switch
                    {
                        "release" => ["devflow-hold"],
                        "unreview" => ["devflow-review"],
                        _ => [],
                    }),
                    signIn: true);
        }
    }

    /// <summary>What the page sends for <paramref name="action"/>, read from what is stored now,
    /// given up when the token it is sent with is cancelled.</summary>
    private static async Task<Func<CancellationToken?, Task<HttpContext>>> Press(Jobs.Jobs jobs, string action)
    {
        var projects = $"/devflow/api/projects/{jobs.Project}";
        var comment = JsonSerializer.Serialize(new { comment = "Name it EmptyList." });
        Task<HttpContext> Post(string path, string json, CancellationToken? aborted) =>
            jobs.Routes.App.SendJson("POST", path, Contract.Token, json, aborted);

        switch (action)
        {
            case "merge a card":
                {
                    var head = (string)(await Built.Get(jobs, "/devflow/api/waiting")).Body!["cards"]![0]!["head_commit"]!;
                    return aborted => Post($"{projects}/cards/{WaitingCard}/merge", JsonSerializer.Serialize(new { head_commit = head }), aborted);
                }

            case "send back a waiting card":
                return aborted => Post($"{projects}/cards/{WaitingCard}/send-back", comment, aborted);
            case "merge a feature":
                {
                    var head = (string)(await FeatureMerging.Story(jobs))["merge"]!["head_commit"]!;
                    return aborted => Post(FeatureMerging.MergePath(jobs.Project), JsonSerializer.Serialize(new { head_commit = head }), aborted);
                }

            case "send back a feature":
                return aborted => Post($"{projects}/features/{Ending.Parent}/send-back", comment, aborted);
            case "send back a landed card":
                Fixing.Fixed.Later(jobs);
                return aborted => Post($"{projects}/cards/{Ending.First}/send-back", comment, aborted);
            case "send back a decision":
                {
                    var card = (await FeatureMerging.Story(jobs))["cards"]!.AsArray().Single(each => (int)each!["number"]! == Ending.First)!;
                    var decision = Assert.Single(card["decisions"]!.AsArray())!;
                    var (run, position) = ((Guid)decision["run_id"]!, (int)decision["position"]!);
                    Fixing.Fixed.Later(jobs);
                    return aborted => Post($"{projects}/features/{Ending.Parent}/decisions/{run}/{position}/send-back", comment, aborted);
                }

            default:
                {
                    // Start on the lane not started, done on the owner's step, the rest on the card on
                    // its own, as the board offers them.
                    var number = action switch
                    {
                        "start" => 10,
                        "done" => 40,
                        _ => 20,
                    };
                    JsonNode body = action == "priority" ? new JsonObject { ["priority"] = "high" } : new JsonObject();
                    return aborted => Post($"{projects}/board/{number}/{action}", body.ToJsonString(), aborted);
                }
        }
    }
}