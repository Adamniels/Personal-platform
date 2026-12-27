// "Machines": the owner's machines that run the machine program, each "Online" or since when it was
// not heard, and how much of its memory workers use; its OS, architecture, program version and
// Docker's state under "Technical details", but a problem with any of them in view, a program
// older than Dev flow's release, why it could not update, why Docker is not running; and "Remove",
// which asks first. "Add a machine" makes a one-time code and shows the two commands
// that install the program with it, for any machine and for the machine the platform runs on. The
// list is GET /devflow/api/machines, read again every ten seconds while the tab is open, so a
// machine that enrols, or goes quiet, shows without a reload. See "The pages" and "Machines" in
// devflow/README.md.
import {
	Button,
	Card,
	Dialog,
	EmptyState,
	Status,
	TextField,
} from "@platform/ui";
import { useQuery, useQueryClient } from "@tanstack/react-query";
import { type FormEvent, useState } from "react";
import type { components } from "./api/schema";
import styles from "./machines.module.css";
import { Command } from "./project";
import { TechnicalFold } from "./technical-fold";

export type Machine = components["schemas"]["Machine"];
export type MachineEnrollment = components["schemas"]["MachineEnrollment"];

/** How the tab reads, adds and removes machines, Dev flow's API in the page
 * and a test's own in a test. */
export type MachinesApi = {
	loadMachines: () => Promise<Machine[]>;
	newEnrollment: () => Promise<MachineEnrollment>;
	removeMachine: (id: string) => Promise<void>;
	/** Saves what the machine keeps free for other things, in GB, and
	 * answers it as saved. */
	saveKeepFree: (id: string, gb: number) => Promise<number>;
};

export const MACHINES = ["devflow", "machines"] as const;

/** How often the list is read again while the tab is open, and a project's
 * setup while a step of it is under way. */
export const EVERY_MS = 10_000;

export const NO_MACHINE = "No machine yet";
export const NO_MACHINE_DETAIL =
	"Add a machine, and it shows here once the program on it has enrolled.";
export const NOT_READ = "The machines could not be read. Try again.";
export const NO_CODE = "No code was made. Try again.";
export const NOT_REMOVED = "The machine was not removed. Try again.";
export const KEEP_FREE = "Keep free for other things, GB";
export const KEEP_FREE_RANGE =
	"Keep free must be a whole number of GB from 0 to 64.";
export const KEEP_FREE_NOT_SAVED = "It was not saved. Try again.";
export const OLDER = "Its program is older than Dev flow's";
export const NO_HELLO = "Not said hello yet";
export const NOT_UPDATED = "Not updated";
export const RUN_ONE =
	"Run one of these in a terminal on the machine. Its code enrols one machine, once.";

const OS: Record<string, string> = { macos: "macOS", linux: "Linux" };

/** A gigabyte as a worker's memory counts it, and as Docker's is shown. */
const GIB = 1024 ** 3;
const GB = new Intl.NumberFormat("en-GB", { maximumFractionDigits: 1 });

const TIME = new Intl.DateTimeFormat("en-GB", { timeStyle: "short" });
const DATE_TIME = new Intl.DateTimeFormat("en-GB", {
	dateStyle: "medium",
	timeStyle: "short",
});

export type MachinesProps = MachinesApi & {
	/** Copies text to the clipboard, the browser's by default. */
	copy?: (text: string) => Promise<void>;
};

const clipboard = (text: string) => navigator.clipboard.writeText(text);

export function Machines({
	loadMachines,
	newEnrollment,
	removeMachine,
	saveKeepFree,
	copy = clipboard,
}: MachinesProps) {
	const queries = useQueryClient();
	const read = useQuery({
		queryKey: MACHINES,
		queryFn: loadMachines,
		refetchInterval: EVERY_MS,
		refetchOnWindowFocus: true,
	});
	const [enrollment, setEnrollment] = useState<MachineEnrollment | null>(null);
	const [adding, setAdding] = useState(false);
	const [failed, setFailed] = useState<string | null>(null);
	const [removing, setRemoving] = useState<Machine | null>(null);

	const add = async () => {
		setAdding(true);
		try {
			setEnrollment(await newEnrollment());
			setFailed(null);
		} catch {
			setFailed(NO_CODE);
		}
		setAdding(false);
	};

	const remove = async (machine: Machine) => {
		try {
			await removeMachine(machine.id);
			setFailed(null);
		} catch {
			setFailed(NOT_REMOVED);
		}
		setRemoving(null);
		await queries.invalidateQueries({ queryKey: MACHINES });
	};

	const machines = read.data;
	return (
		<section className={styles.machines} aria-label="Machines">
			<div className={styles.bar}>
				<Button kind="primary" disabled={adding} onClick={add}>
					Add a machine
				</Button>
			</div>
			{failed === null ? null : (
				<p className={styles.error} role="alert">
					{failed}
				</p>
			)}
			{read.isError ? (
				<p className={styles.error} role="alert">
					{NOT_READ}
				</p>
			) : machines === undefined ? null : machines.length === 0 ? (
				<EmptyState title={NO_MACHINE} detail={NO_MACHINE_DETAIL} />
			) : (
				<Card
					title="Machines"
					aside={<Online machines={machines} />}
					className={styles.card}
				>
					<ul className={styles.list} aria-label="Machines">
						{machines.map((machine) => (
							<MachineRow
								key={machine.id}
								machine={machine}
								remove={() => setRemoving(machine)}
								saveKeepFree={async (gb) => {
									const saved = await saveKeepFree(machine.id, gb);
									await queries.invalidateQueries({ queryKey: MACHINES });
									return saved;
								}}
							/>
						))}
					</ul>
				</Card>
			)}
			<Dialog
				open={enrollment !== null}
				title="Add a machine"
				onCancel={() => {
					setEnrollment(null);
					void queries.invalidateQueries({ queryKey: MACHINES });
				}}
			>
				{enrollment === null ? null : (
					<div className={styles.commands}>
						<p className={styles.line}>{RUN_ONE}</p>
						<Command
							label="On any machine"
							copyLabel="Copy the command"
							text={enrollment.command}
							copy={copy}
						/>
						<Command
							label="On the machine the platform runs on"
							copyLabel="Copy the local command"
							text={enrollment.local_command}
							copy={copy}
						/>
						<p className={styles.line}>
							The code expires at{" "}
							<time className={styles.mono} dateTime={enrollment.expires_at}>
								{TIME.format(new Date(enrollment.expires_at))}
							</time>
							.
						</p>
					</div>
				)}
			</Dialog>
			<Dialog
				open={removing !== null}
				kind="destructive"
				title={`Remove ${removing?.name ?? "the machine"}?`}
				confirmLabel="Remove"
				onConfirm={() => (removing ? remove(removing) : undefined)}
				onCancel={() => setRemoving(null)}
			>
				Its key stops working at once. The program on it reaches Dev flow again
				only once the machine is added again.
			</Dialog>
		</section>
	);
}

/** How many of the machines are online, as the card's caption. */
function Online({ machines }: { machines: Machine[] }) {
	const online = machines.filter((machine) => machine.online).length;
	return (
		<span className={styles.caption}>
			<span className={styles.mono}>{online}</span> of{" "}
			<span className={styles.mono}>{machines.length}</span> online
		</span>
	);
}

/** A machine as an inset row: its name and Remove; "Online", or since when
 * it was not heard; and how much of its memory workers use. What it runs, its
 * program's version and Docker's state are under "Technical details", but a
 * problem with any of them is in view: a program older than Dev flow's, one
 * that could not update and why, no Docker and why, more memory placed than
 * Docker has, or no hello yet. */
function MachineRow({
	machine,
	remove,
	saveKeepFree,
}: {
	machine: Machine;
	remove: () => void;
	saveKeepFree: (gb: number) => Promise<number>;
}) {
	const hello = machine.program_version !== null;
	return (
		<li className={styles.machine}>
			<div className={styles.head}>
				<span className={styles.name}>{machine.name}</span>
				<Button
					kind="ghost"
					onClick={remove}
					aria-label={`Remove ${machine.name}`}
				>
					Remove
				</Button>
			</div>
			<span className={styles.state}>
				{machine.online ? (
					<Status tone="running">Online</Status>
				) : (
					<span className={styles.quiet}>
						Not heard since{" "}
						<time className={styles.mono} dateTime={machine.last_seen_at}>
							{DATE_TIME.format(new Date(machine.last_seen_at))}
						</time>
					</span>
				)}
			</span>
			<Memory machine={machine} />
			<KeepFree machine={machine} save={saveKeepFree} />
			{hello ? null : <span className={styles.meta}>{NO_HELLO}</span>}
			{machine.program_current === false ? (
				<span className={styles.meta}>{OLDER}</span>
			) : null}
			{machine.update_problem === null ? null : (
				<span className={styles.problem}>
					<Status tone="needs-you">{NOT_UPDATED}</Status>
					<span>{machine.update_problem}</span>
				</span>
			)}
			{machine.docker === null || machine.docker === "running" ? null : (
				<span className={styles.docker}>
					<Status tone="needs-you">No Docker</Status>
					<span>{machine.docker}</span>
				</span>
			)}
			<TechnicalFold compact>
				<dl className={styles.facts}>
					<div className={styles.fact}>
						<dt>System</dt>
						<dd>
							{OS[machine.os] ?? machine.os} ·{" "}
							<span className={styles.mono}>{machine.arch}</span>
						</dd>
					</div>
					<div className={styles.fact}>
						<dt>Program</dt>
						<dd>
							{hello ? (
								<span className={styles.mono}>{machine.program_version}</span>
							) : (
								"None yet"
							)}
						</dd>
					</div>
					{machine.docker === null ? null : (
						<div className={styles.fact}>
							<dt>Docker</dt>
							<dd>
								{machine.docker === "running" ? "Running" : "Not running"}
								{machine.docker_memory_bytes === null ? null : (
									<>
										{" · "}
										<span className={styles.mono}>
											{GB.format(machine.docker_memory_bytes / GIB)}
										</span>{" "}
										GB
									</>
								)}
							</dd>
						</div>
					)}
				</dl>
			</TechnicalFold>
		</li>
	);
}

/** How much of the machine's memory workers use: "Workers use <placed> of
 * <Docker's> GB", in the danger colour and said in words when it is more
 * than Docker has; "Workers use <placed> GB" while Docker cannot say its
 * memory, and nothing then with none placed. */
function Memory({ machine }: { machine: Machine }) {
	const docker = machine.docker_memory_bytes;
	if (docker === null && machine.memory_placed_gb === 0) return null;
	const over = docker !== null && machine.memory_placed_gb * GIB > docker;
	return (
		<span
			className={over ? `${styles.meta} ${styles.over}` : styles.meta}
			data-over={over}
		>
			Workers use{" "}
			<span className={styles.mono}>{machine.memory_placed_gb}</span>
			{docker === null ? null : (
				<>
					{" "}
					of <span className={styles.mono}>{GB.format(docker / GIB)}</span>
				</>
			)}{" "}
			GB{over ? ", more than Docker has" : null}
		</span>
	);
}

/** "Keep free for other things, GB": what the machine keeps of Docker's
 * memory for other containers than Dev flow's, which a copy of a feature
 * never takes, 0 to 64 whole GB, saved on its own. */
function KeepFree({
	machine,
	save,
}: {
	machine: Machine;
	save: (gb: number) => Promise<number>;
}) {
	const [text, setText] = useState(String(machine.keep_free_gb));
	const [saving, setSaving] = useState(false);
	const [error, setError] = useState<string | null>(null);
	const submit = async (event: FormEvent) => {
		event.preventDefault();
		const gb = Number(text);
		if (text.trim() === "" || !Number.isInteger(gb) || gb < 0 || gb > 64) {
			setError(KEEP_FREE_RANGE);
			return;
		}
		setSaving(true);
		try {
			setText(String(await save(gb)));
			setError(null);
		} catch {
			setError(KEEP_FREE_NOT_SAVED);
		}
		setSaving(false);
	};
	return (
		<form className={styles.keepFree} onSubmit={submit}>
			<TextField
				label={KEEP_FREE}
				className={styles.number}
				type="number"
				inputMode="numeric"
				min={0}
				max={64}
				step={1}
				value={text}
				onChange={(event) => setText(event.target.value)}
			/>
			<Button
				kind="secondary"
				type="submit"
				disabled={saving || text === String(machine.keep_free_gb)}
			>
				Save
			</Button>
			{error === null ? null : (
				<p className={styles.error} role="alert">
					{error}
				</p>
			)}
		</form>
	);
}
