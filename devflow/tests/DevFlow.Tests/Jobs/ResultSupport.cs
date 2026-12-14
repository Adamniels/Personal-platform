namespace DevFlow.Tests.Jobs;

/// <summary>What the tests of a job's result share: the project's one card handed to a worker.
/// See <see cref="ResultTests"/>.</summary>
internal static class Handing
{
    /// <summary>The project's one card handed to the first worker.</summary>
    internal static async Task<(Jobs Jobs, Guid Id, string Branch)> Handed()
    {
        var jobs = await Jobs.Start();
        var job = await jobs.Job();
        return (jobs, (Guid)job["job_id"]!, (string)job["branch"]!);
    }
}