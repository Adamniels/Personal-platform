namespace DevFlow.Settings;

/// <summary>
/// The base image every worker runs on, <see cref="DevFlowSettings.WorkerImage"/>, as the one
/// setting a route, the dispatcher or the fake worker reads: a worker reporting another needs a
/// rebuild, and a machine's <c>sync</c> answers it. Registered on its own so nothing that needs the
/// image is handed the other settings, which hold secrets. See "Starting a worker" in
/// devflow/README.md.
/// </summary>
/// <param name="Name">The image's reference, <c>DEVFLOW_WORKER_IMAGE</c>.</param>
public sealed record WorkerImage(string Name);