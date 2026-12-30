using Dapper;

using DevFlow.Link;

using PlatformData;

namespace DevFlow.Machines;

/// <summary>What a machine reports when it says hello, each already checked by the route.</summary>
/// <param name="DockerMemoryBytes">Docker's memory, its <c>MemTotal</c>; null when Docker is not
/// running and so cannot say.</param>
/// <param name="UpdateProblem">Why the program could not update itself; null when it did not say,
/// which clears what it said before.</param>
public sealed record MachineReport(string Name, string Os, string Arch, string ProgramVersion, string Docker, long? DockerMemoryBytes, string? UpdateProblem = null);

/// <summary>A machine as the user's list answers it.</summary>
/// <param name="Id">The machine's id.</param>
/// <param name="Name">Its name, as it last said.</param>
/// <param name="Os"><c>macos</c> or <c>linux</c>.</param>
/// <param name="Arch"><c>arm64</c> or <c>x64</c>.</param>
/// <param name="ProgramVersion">The machine program's version, null before its first hello.</param>
/// <param name="Docker"><c>running</c>, or why Docker is not, null before its first hello.</param>
/// <param name="DockerMemoryBytes">Docker's memory as the machine last said, null before its first
/// hello and while Docker was not running then.</param>
/// <param name="MemoryPlacedGb">The memory placed on the machine, in GB: over its wanted slots, each
/// project's memory per worker, setup slots included.</param>
/// <param name="KeepFreeGb">What it keeps free for other things than Dev flow's containers, in GB,
/// "Keep free for other things, GB" on the Machines page: 0 to 64, 2 unless set.</param>
/// <param name="Online">Whether it was seen less than <see cref="MachineStore.OnlineFor"/>
/// ago.</param>
/// <param name="LastSeenAt">When it enrolled or last said hello.</param>
/// <param name="UpdateProblem">Why its program could not update itself to Dev flow's release, as
/// its last hello said; null when it did not say.</param>
/// <param name="ProgramCurrent">Whether its program's version is Dev flow's release, null before its
/// first hello; set by the route, which knows the release.</param>
public sealed record Machine(Guid Id, string Name, string Os, string Arch, string? ProgramVersion, string? Docker, long? DockerMemoryBytes, int MemoryPlacedGb, int KeepFreeGb, bool Online, DateTimeOffset LastSeenAt, string? UpdateProblem, bool? ProgramCurrent);

/// <summary>
/// Each user's machines: a machine saying hello as its user, through the door, from the
/// <see cref="MachineCaller"/> its key led to, so a machine can only ever change itself; and the
/// user's list of them and removing one, through the door as the user, so another user's machine
/// is never seen or removed. See "Machines" in devflow/README.md.
/// </summary>
public sealed class MachineStore(UserDb database, TimeProvider time)
{
    /// <summary>How recently a machine was seen to be online. The program says hello every few
    /// seconds, so a minute is several missed in a row.</summary>
    public static readonly TimeSpan OnlineFor = TimeSpan.FromSeconds(60);

    /// <summary>The memory placed on machine <c>m</c>, in GB, as SQL with <c>@memory</c> the memory
    /// per worker of a project that never set it: the sum, over its wanted slots of every kind, of
    /// each one's project's memory per worker. A worker slot lent to a copy is not wanted, so it is
    /// not counted, and the copy's own slot is once it is wanted.</summary>
    public const string PlacedGbSql = """
        (SELECT coalesce(sum(coalesce(ps.worker_memory_gb, @memory)), 0)::int
         FROM worker_slots s LEFT JOIN project_settings ps ON ps.project_id = s.project_id
         WHERE s.machine_id = m.id AND s.wanted)
        """;

    /// <summary>What a machine keeps free for other things, in GB.</summary>
    public static readonly Projects.RunSettings.Range KeepFree = new(0, 64);

    /// <summary>Sets what the user's machine keeps free for other things than Dev flow's
    /// containers, already checked; false when they have no such machine, another user's
    /// included.</summary>
    public async Task<bool> SetKeepFree(Guid userId, Guid machineId, int gigabytes, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            "UPDATE machines SET keep_free_gb = @gigabytes WHERE id = @machineId",
            new { machineId, gigabytes },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken) > 0;

    /// <summary>The user's machines, by when each enrolled, each online when seen less than
    /// <see cref="OnlineFor"/> ago, with the memory placed on it: the sum, over its wanted slots,
    /// of each one's project's memory per worker, as <see cref="Sync"/> answers it.</summary>
    public async Task<IReadOnlyList<Machine>> List(Guid userId, CancellationToken cancellationToken)
    {
        var since = time.GetUtcNow() - OnlineFor;
        var rows = await database.InUserTransaction(userId, transaction => transaction.Connection!.QueryAsync<Row>(new CommandDefinition(
            $"""
            SELECT m.id AS Id, m.name AS Name, m.os AS Os, m.arch AS Arch, m.program_version AS ProgramVersion, m.docker AS Docker,
                m.docker_memory_bytes AS DockerMemoryBytes, {PlacedGbSql} AS MemoryPlacedGb, m.keep_free_gb AS KeepFreeGb,
                m.last_seen_at > @since AS Online, m.last_seen_at AS LastSeenAt,
                m.update_problem AS UpdateProblem
            FROM machines m ORDER BY m.first_seen_at, m.id
            """,
            new { since, memory = Projects.WorkerMemory.Default },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
        return [.. rows.Select(row => new Machine(row.Id, row.Name, row.Os, row.Arch, row.ProgramVersion, row.Docker, row.DockerMemoryBytes, row.MemoryPlacedGb, row.KeepFreeGb, row.Online, GitHubLink.Utc(row.LastSeenAt), row.UpdateProblem, ProgramCurrent: null))];
    }

    /// <summary>
    /// Removes the user's machine, and its key, its placements and its slots with it, so the key
    /// is refused from the next request; false when they have none by that id, another user's
    /// included. Each project that was placed on it has its slots brought up to date in the same
    /// transaction, so its setup slot moves to its next placed machine. The user's projects are
    /// taken first, as every change to a placement takes its project first, see
    /// <see cref="Placements.WorkerSlots.Lock"/>.
    /// </summary>
    public async Task<bool> Remove(Guid userId, Guid machineId, CancellationToken cancellationToken) =>
        await database.InUserTransaction(userId, async transaction =>
        {
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "SELECT id FROM projects ORDER BY id FOR NO KEY UPDATE",
                transaction: transaction,
                cancellationToken: cancellationToken));
            var placed = (await transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
                "SELECT project_id FROM worker_placements WHERE machine_id = @machineId",
                new { machineId },
                transaction,
                cancellationToken: cancellationToken))).ToList();

            // A copy on it ends first, so its project's slots are brought up to date too, and a
            // worker slot it borrowed elsewhere is wanted again.
            placed = [.. placed.Union(await Copies.CopyStore.MachineGone(transaction, machineId, Now(), cancellationToken))];
            if (await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    "DELETE FROM machines WHERE id = @machineId",
                    new { machineId },
                    transaction,
                    cancellationToken: cancellationToken)) == 0)
            {
                return false;
            }

            foreach (var project in placed)
            {
                await Placements.WorkerSlots.Sync(transaction, project, cancellationToken);
            }

            return true;
        }, cancellationToken);

    /// <summary>
    /// Records what the machine reports and now as when it was last seen. False when the machine
    /// is gone, which a key that was just found makes rare.
    /// </summary>
    public async Task<bool> Hello(MachineCaller caller, MachineReport report, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(report);
        var now = Now();
        return await database.InUserTransaction(caller.UserId, transaction => transaction.Connection!.ExecuteAsync(new CommandDefinition(
            """
            UPDATE machines SET name = @name, os = @os, arch = @arch, program_version = @programVersion, docker = @docker,
                docker_memory_bytes = @dockerMemoryBytes, update_problem = @updateProblem, last_seen_at = @now
            WHERE id = @machineId
            """,
            new { caller.MachineId, report.Name, report.Os, report.Arch, report.ProgramVersion, report.Docker, report.DockerMemoryBytes, report.UpdateProblem, now },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken) > 0;
    }

    /// <summary>
    /// The machine's sync, as its user, through the door: marks it seen now, deletes every slot of
    /// it that is not wanted and whose container is not in <paramref name="reported"/>, since
    /// nothing runs there any more, unless <paramref name="reported"/> is null, Docker could not
    /// list the containers, when nothing is known gone and nothing is deleted; stores how each slot
    /// in <paramref name="reports"/> stands, when it is the machine's; and answers every slot left on it, each with its project's name
    /// as containers are named, its memory, the recipe version a worker slot is built from, or for a
    /// trial slot the commit of the trial it is for, with that trial,
    /// whether a worker of it holds a run in progress, and whether the owner pressed "Try again"
    /// on it since the last sync, which it clears. Only the machine's own slots are read or
    /// deleted; a reported id of another machine's slot changes nothing. Null when the machine is
    /// gone, which a key that was just found makes rare. A worker slot lent to a copy is kept
    /// rather than deleted, and once no container of it is reported the copy's place is free and
    /// its project's slots are brought up to date after, so its try slot is wanted; a try slot is
    /// answered with its copy, not ended, and its commit as the recipe version it is built from. See "Workers" and "Trying a feature"
    /// in devflow/README.md.
    /// </summary>
    public async Task<IReadOnlyList<Protocol.MachineSlot>?> Sync(MachineCaller caller, IReadOnlyCollection<Guid>? reported, IReadOnlyList<Protocol.MachineSlotReport> reports, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        ArgumentNullException.ThrowIfNull(reports);
        var now = Now();
        var rows = await database.InUserTransaction<(List<SlotRow> Slots, HashSet<Guid> Retried, List<Guid> Freed)?>(caller.UserId, async transaction =>
        {
            // The projects of the machine's slots first, shared, by id: every change to what is
            // wanted holds its project's row before it changes a slot, ending a copy among them, so
            // this sync waits for one under way rather than taking the same slots in another order,
            // which Postgres ends as a deadlock, failing the sync. Syncs share them with each other.
            await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                "SELECT id FROM projects WHERE id IN (SELECT project_id FROM worker_slots WHERE machine_id = @machineId) ORDER BY id FOR SHARE",
                new { caller.MachineId },
                transaction,
                cancellationToken: cancellationToken));
            if (await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    "UPDATE machines SET last_seen_at = @now WHERE id = @machineId",
                    new { caller.MachineId, now },
                    transaction,
                    cancellationToken: cancellationToken)) == 0)
            {
                return null;
            }

            // Only the machine's own slots: an id of another's matches no row.
            if (reports.Count > 0)
            {
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    UPDATE worker_slots s SET state = r.state, problem = r.problem
                    FROM unnest(@ids, @states, @problems) AS r(id, state, problem)
                    WHERE s.id = r.id AND s.machine_id = @machineId
                    """,
                    new
                    {
                        caller.MachineId,
                        ids = reports.Select(report => report.SlotId!.Value).ToArray(),
                        states = reports.Select(report => report.State!).ToArray(),
                        problems = reports.Select(report => report.Problem).ToArray(),
                    },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            // The address of the node beside a copy, which its job waits for: kept once, so where the
            // copy is opened never moves under it. Only a try slot of the machine's own.
            var addressed = reports.Where(report => report.Address is not null).ToList();
            if (addressed.Count > 0)
            {
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    $"""
                    UPDATE copies c SET origin = r.address
                    FROM unnest(@ids, @addresses) AS r(id, address)
                    JOIN worker_slots s ON s.id = r.id AND s.machine_id = @machineId AND s.kind = '{Placements.WorkerSlots.Try}'
                    WHERE c.project_id = s.project_id AND c.machine_id = s.machine_id AND c.ended_at IS NULL AND c.origin IS NULL
                    """,
                    new
                    {
                        caller.MachineId,
                        ids = addressed.Select(report => report.SlotId!.Value).ToArray(),
                        addresses = addressed.Select(report => report.Address!).ToArray(),
                    },
                    transaction,
                    cancellationToken: cancellationToken));
            }

            // A slot wanted again meanwhile is not deleted: the delete reads each row as it is once
            // it may take it. A worker slot lent to a copy is kept, so its worker's state says so
            // and it is the same row when the copy gives it back; once its worker is gone, the
            // copy's place is free.
            var freed = new List<Guid>();
            if (reported is not null)
            {
                await transaction.Connection!.ExecuteAsync(new CommandDefinition(
                    """
                    DELETE FROM worker_slots s WHERE s.machine_id = @machineId AND NOT s.wanted AND NOT (s.id = ANY(@reported))
                      AND NOT EXISTS (SELECT 1 FROM copies c WHERE c.slot_id = s.id AND c.ended_at IS NULL)
                    """,
                    new { caller.MachineId, reported = reported.ToArray() },
                    transaction,
                    cancellationToken: cancellationToken));
                freed.AddRange(await Copies.CopyStore.PlacesFreed(transaction, caller.MachineId, reported, now, cancellationToken));
            }

            // "Try again", answered once: cleared first and answered for the rows it cleared,
            // so one pressed while this sync runs waits for the next rather than being lost.
            var retried = (await transaction.Connection!.QueryAsync<Guid>(new CommandDefinition(
                "UPDATE worker_slots SET retry = false WHERE machine_id = @machineId AND retry RETURNING id",
                new { caller.MachineId },
                transaction,
                cancellationToken: cancellationToken))).ToHashSet();

            var slots = (await transaction.Connection!.QueryAsync<SlotRow>(new CommandDefinition(
                $"""
                SELECT s.id AS Id, s.project_id AS ProjectId, p.name AS Repository, s.kind AS Kind, s.number AS Number, s.wanted AS Wanted,
                       coalesce(ps.worker_memory_gb, @memory) AS MemoryGb,
                       CASE WHEN s.kind = '{Placements.WorkerSlots.Worker}' THEN p.recipe_version
                            WHEN s.kind = '{Placements.WorkerSlots.Trial}' THEN trial.commit
                            WHEN s.kind = '{Placements.WorkerSlots.Try}' THEN cp.commit END AS RecipeVersion,
                       EXISTS (SELECT 1 FROM runs r JOIN workers w ON w.project_id = r.project_id AND w.id = r.worker_id
                               WHERE w.slot_id = s.id AND r.finished_at IS NULL) AS Busy,
                       CASE WHEN s.kind = '{Placements.WorkerSlots.Trial}' THEN trial.id END AS Trial,
                       CASE WHEN s.kind = '{Placements.WorkerSlots.Try}' THEN cp.id END AS Copy
                FROM worker_slots s
                JOIN projects p ON p.id = s.project_id
                LEFT JOIN project_settings ps ON ps.project_id = s.project_id
                LEFT JOIN LATERAL {Trials.TrialStore.CurrentSql("s.project_id")} trial ON true
                LEFT JOIN copies cp ON cp.project_id = s.project_id AND cp.machine_id = s.machine_id AND cp.ended_at IS NULL
                WHERE s.machine_id = @machineId
                ORDER BY p.name, s.project_id, s.kind, s.number
                """,
                new { caller.MachineId, memory = Projects.WorkerMemory.Default },
                transaction,
                cancellationToken: cancellationToken))).ToList();
            return (Slots: slots, Retried: retried, Freed: freed);
        }, cancellationToken);

        // A copy whose place was freed has its slot wanted now, each project in a transaction of its
        // own under its lock, taken first as every change to what is wanted takes it.
        foreach (var project in rows?.Freed.Distinct() ?? [])
        {
            await database.InUserTransaction(caller.UserId, async transaction =>
            {
                if (await Placements.WorkerSlots.Lock(transaction, project, cancellationToken))
                {
                    await Placements.WorkerSlots.Sync(transaction, project, cancellationToken);
                }

                return 0;
            }, cancellationToken);
        }

        return rows?.Slots.Select(row => new Protocol.MachineSlot(
            row.Id, row.ProjectId, Protocol.ContainerNames.Project(row.Repository), row.Kind, row.Number, row.Wanted, row.MemoryGb, row.RecipeVersion, row.Busy,
            rows.Value.Retried.Contains(row.Id), row.Trial, row.Copy)).ToList();
    }

    /// <summary>The project of the machine's worker slot <paramref name="slotId"/>, as its user,
    /// through the door; null for a slot that is not the machine's, or is its setup slot, which
    /// runs the base image and so has no recipe.</summary>
    public async Task<Guid?> WorkerSlotProject(MachineCaller caller, Guid slotId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(caller);
        return await database.InUserTransaction(caller.UserId, transaction => transaction.Connection!.QuerySingleOrDefaultAsync<Guid?>(new CommandDefinition(
            "SELECT project_id FROM worker_slots WHERE id = @slotId AND machine_id = @machineId AND kind = @kind",
            new { slotId, caller.MachineId, kind = Placements.WorkerSlots.Worker },
            transaction,
            cancellationToken: cancellationToken)), cancellationToken);
    }

    /// <summary>Now, to the microsecond Postgres keeps, so a time is stored as the page reads
    /// it.</summary>
    private DateTimeOffset Now()
    {
        var now = time.GetUtcNow();
        return now.AddTicks(-(now.Ticks % 10));
    }

    private sealed record SlotRow(Guid Id, Guid ProjectId, string Repository, string Kind, int Number, bool Wanted, int MemoryGb, string? RecipeVersion, bool Busy, Guid? Trial, Guid? Copy);

    private sealed record Row(Guid Id, string Name, string Os, string Arch, string? ProgramVersion, string? Docker, long? DockerMemoryBytes, int MemoryPlacedGb, int KeepFreeGb, bool Online, DateTime LastSeenAt, string? UpdateProblem);
}