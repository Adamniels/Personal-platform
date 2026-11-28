using DevFlow.Tests.Link;

using DevFlow.Tests.Reading;

using Microsoft.AspNetCore.Http;

namespace DevFlow.Tests.Workers;

/// <summary>
/// The project's one key and the commands to paste are gone: a worker's key is its slot's, made
/// by the machine program, and the program starts every worker. See "Workers" and "Starting a
/// worker" in devflow/README.md.
/// </summary>
public sealed class ProjectKeyGoneTests
{
    [Fact]
    public async Task TheProjectKeyRouteIsGone()
    {
        await using var routes = await Routes.Start();
        var project = await routes.Project(Workers.User);

        var made = await routes.App.Send("POST", $"/devflow/api/projects/{project}/worker-key", Contract.Token, ("Origin", Linking.Origin));
        Assert.Equal(StatusCodes.Status404NotFound, made.Response.StatusCode);

        var listed = (await Workers.List(routes, project)).AsObject();
        Assert.False(listed.ContainsKey("start_command"));
        Assert.False(listed.ContainsKey("key_made_at"));

        var setup = await routes.App.Get($"/devflow/api/projects/{project}/setup", Contract.Token);
        Assert.Equal(StatusCodes.Status200OK, setup.Response.StatusCode);
        Assert.False((await Workers.Json(setup)).AsObject().ContainsKey("setup_command"));
    }
}