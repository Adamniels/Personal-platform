// A project's page, /devflow/projects/<id>, opened from its row on Projects, its board first: a
// header with the path, Projects / <project>, the name as the page title with the preset its saved
// settings match beside it, a line saying when it was read and counting its cards, and on the right
// the stat pills, counted from the board's columns, over Pause and Stop now; then the board, see board.tsx, or while the project is
// setting up its Setup panel in its place; and under it a wrapping row of two, the Workers card,
// and the card "When it runs", with its windows' switches and when it runs next, over the settings
// summary, whose "Edit settings" opens the project's settings page. The Workers card shows, under "Where its workers
// run", each of the user's machines with how many of the project's workers it should run and the
// memory each gets, which the machine program makes so; then each slot as its machine program
// last reported it, starting, building, running, waiting or failed, with what is wrong; then the
// workers that have said hello with a key of one of the project's slots, each saying when it needs
// building again, and why no work is handed out when none is. No key and no command is on the
// page: the machine program starts every worker. See "The pages", "Workers" and "Starting a
// worker" in devflow/README.md.
import {
	Badge,
	Button,
	Card,
	Dialog,
	EmptyState,
	Status,
	type StatusTone,
	TextField,
} from "@platform/ui";
import {
	type FormEvent,
	type ReactNode,
	useCallback,
	useEffect,
	useRef,
	useState,
} from "react";
import { describe } from "./actions";
import { navigate, plainClick } from "./address";
import type { GetAnswer } from "./api/client";
import type { components } from "./api/schema";
import {
	type Board,
	type BoardApi,
	BoardPanel,
	boardSummary,
	countOf,
} from "./board";
import { RaiseTheBudget } from "./budget";
import { EVERY_MS, type Machine } from "./machines";
import { DevflowHeader, projectSteps } from "./page-header";
import styles from "./project.module.css";
import type { Project } from "./projects";
import { type SchedulesApi, WhenItRunsCard } from "./schedules";
import { SECTIONS, settingsPath } from "./sections";
import {
	PRESET_FILLS,
	PRESET_NAMES,
	type ProjectSettings,
	RUNS_ON,
	requestOf,
	NOT_READ as SETTINGS_NOT_READ,
	type SettingsApi,
} from "./settings";
import {
	type ProjectSetup,
	type SetupApi,
	SetupPanel,
	type SetupProposal,
	settingUpLine,
	setupProgress,
	setupShows,
	setupUnderWay,
} from "./setup";
import type { ValuesApi } from "./values";
import { duration } from "./waiting";

export type WorkerList = GetAnswer<"/projects/{id}/workers">;
export type Worker = WorkerList["workers"][number];
export type Slot = WorkerList["slots"][number];
export type Placement = components["schemas"]["Placement"];
export type PlacementRequest = components["schemas"]["PlacementRequest"];

export const NO_WORKER = "No worker has said hello yet.";
export const NOT_READ = "The workers could not be read. Try again.";
export const NOT_COPIED_COMMAND =
	"The command could not be copied. Select it and copy it by hand.";
/** What the Workers card says while the project is placed on no machine,
 * as the setup step does. */
export const CHOOSE_WHERE = "Choose where its workers run.";
export const MEMORY_RANGE =
	"Memory per worker must be a whole number of GB from 1 to 16.";
/** Why a machine's count is refused, before anything is saved. */
export const workersRange = (machine: string) =>
	`Workers on ${machine} must be a whole number from 0 to 8.`;
export const PLACEMENTS_NOT_READ =
	"Where its workers run could not be read. Try again.";
/** How many of the project's workers a machine is to run, as saved. */
export const wantedLine = (workers: number) =>
	workers === 1 ? "1 worker wanted" : `${workers} workers wanted`;
const MOST_WORKERS = 8;
const MEMORY = { least: 1, most: 16 };
/** What a worker that needs building again says, by why. */
export const rebuildNotice = (
	project: string,
	rebuild: NonNullable<Worker["rebuild"]>,
) =>
	rebuild === "recipe"
		? `${project}'s recipe has changed: its machine rebuilds it`
		: "A new base image was released: its machine rebuilds it";
/** Where a slot is: its machine, and which of the project's slots there. */
const placeLine = (machine: string, kind: string, number: number) =>
	kind === "setup"
		? `On ${machine}, the setup worker`
		: kind === "trial"
			? `On ${machine}, the worker trying a recipe`
			: `On ${machine}, worker ${number}`;

/** Where a worker runs: its machine, and its slot there. */
export const slotLine = (worker: Worker) =>
	placeLine(worker.machine_name, worker.slot_kind, worker.slot_number);

/** How a slot stands on its machine, as its machine program last reported
 * it: the word and its tone. Amber is kept for what needs the owner, so a
 * start under way is running and a wait is idle. */
const SLOT_STATES: Record<string, { word: string; tone: StatusTone }> = {
	starting: { word: "Starting", tone: "running" },
	building: { word: "Building", tone: "running" },
	rebuilding: { word: "Rebuilding", tone: "running" },
	replacing: { word: "Running", tone: "running" },
	running: { word: "Running", tone: "running" },
	waiting: { word: "Waiting", tone: "idle" },
	failed: { word: "Failed", tone: "failed" },
};

/** What a slot its machine has not reported yet says. */
export const NOT_STARTED = "Not started";

/** What a slot no longer wanted says, whose worker its machine removes once
 * idle. */
export const NOT_WANTED = "No longer wanted: removed once its run ends";

/** What a slot whose worker is on an old recipe, base image or memory says
 * while that worker finishes the card it is on, before it is rebuilt. */
export const FINISHES_FIRST = "Finishes its card, then is rebuilt";

/** What a failed slot says once "Try again" was asked. */
export const RETRY_ASKED = "Its machine tries again at its next sync.";
export const RETRY_FAILED = "Try again could not be asked. Try once more.";
/** The list's held of a pause, the only holds before the daily budget. */
const PAUSED = ["all_paused", "paused"];

/** How often the board is read again while the page is open and visible. */
export const BOARD_EVERY_MS = 60_000;

/** The daily budget as the settings summary says it, in millions. */
export const budgetLine = (budget: number | null) =>
	budget === null ? "Off" : `${budget / 1_000_000} M tokens`;

/** Why no worker of the project is handed work, by the list's held. */
export const heldNotice = (held: string): string => {
	switch (held) {
		case "all_paused":
			return "No work is handed out: you paused everything. Continue everything on Running now";
		case "paused":
			return "No work is handed out: you paused it. Continue it at the top of this page";
		case "stopped":
			return "No work is handed out: something landed on a branch Dev flow watches, its default branch or a feature's, that Dev flow did not put there. Look at it under Waiting for you, and resume it there";
		case "unwatched":
			return "No work is handed out: Dev flow has not read its default branch in the last five minutes, and starts again once it has";
		case "claude_login_expired":
			return "No work is handed out: your Claude login is past its renewal. Give a new one on the Projects tab";
		default:
			return "No work is handed out until you give your Claude login on the Projects tab";
	}
};
/** After this long without a word from a worker, it shows as not seen
 * since then, as the slice settles. */
export const QUIET_MS = 10 * 60 * 1000;
/** After this long without a word, a worker is folded into "Old workers":
 * rebuilt and removed containers say hello no more, and are kept, not
 * deleted, since deleting one takes its runs with it. */
export const OLD_MS = 24 * 60 * 60 * 1000;

/** How the page reads and changes a project's workers, Dev flow's API in
 * the page and a test's own in a test. */
export type ProjectApi = SettingsApi &
	BoardApi &
	SetupApi &
	ValuesApi &
	SchedulesApi & {
		loadProjects: () => Promise<Project[]>;
		loadWorkers: (id: string) => Promise<WorkerList>;
		/** The user's machines, as the Machines tab lists them. */
		loadMachines: () => Promise<Machine[]>;
		/** Where the project's workers run, each machine placed with its
		 * count. */
		loadPlacements: (id: string) => Promise<Placement[]>;
		/** Replaces where the project's workers run with the whole list. */
		savePlacements: (
			id: string,
			placements: PlacementRequest[],
		) => Promise<Placement[]>;
		/** Sets the memory each of its workers is given, in GB, answering it
		 * as saved. */
		saveWorkerMemory: (id: string, gb: number) => Promise<number>;
		/** "Try again" on one of its slots, whose machine's next sync tries
		 * again what failed. */
		retrySlot: (id: string, slot: string) => Promise<void>;
		/** Pauses the project, or continues it. */
		pauseProject: (id: string, paused: boolean) => Promise<void>;
		/** Pauses the project and stops every run of it under way, answering
		 * how many were told to stop. */
		stopNow: (id: string) => Promise<number>;
	};

export type ProjectPageProps = ProjectApi & {
	id: string;
	/** The time, in milliseconds since the epoch, workers are judged by. */
	now: () => number;
};

const fullName = (project: Project) => `${project.owner}/${project.name}`;

/** The start of the header's line: how long ago the project was last read,
 * or that it has not been yet. */
const readLine = (project: Project, now: number): string =>
	project.last_read_at === null
		? "Not read yet."
		: `Read ${duration(Math.max(0, now - Date.parse(project.last_read_at)))} ago.`;

/** The stat pills, each a column of the board with its dot's tone. */
const PILLS: { column: string; label: string; tone: string }[] = [
	{ column: "in_progress", label: "In progress", tone: "running" },
	{ column: "needs_you", label: "Needs you", tone: "needs-you" },
	{ column: "done", label: "Done", tone: "done" },
];

/** The project's header, its board and the row under it, or a not found state when the
 * caller has no project by that id. Nothing before the projects answer. */
export function ProjectPage({
	id,
	now,
	loadProjects,
	loadWorkers,
	loadMachines,
	loadPlacements,
	savePlacements,
	saveWorkerMemory,
	retrySlot,
	pauseProject,
	stopNow,
	loadSettings,
	saveSettings,
	loadBoard,
	actOnBoard,
	mergeCard,
	sendBackCard,
	loadSetup,
	checkAgain,
	mergeSetup,
	runSetupAgain,
	sendSetupBack,
	loadValues,
	giveValue,
	removeValue,
	loadSchedules,
	saveSchedules,
}: ProjectPageProps) {
	const [project, setProject] = useState<Project | null>();
	const [failed, setFailed] = useState(false);
	// The project's board, read by the page since its header counts it:
	// undefined before it answers, null when it could not be read.
	const [board, setBoard] = useState<Board | null>();
	// The project's setup, which decides whether its steps stand in place of
	// its board; null when it could not be read, and the board is shown.
	const [setup, setSetup] = useState<ProjectSetup | null>();
	const reloadSetup = useCallback(
		() =>
			loadSetup(id).then(
				(answer) => setSetup(answer),
				() => setSetup(null),
			),
		[id, loadSetup],
	);
	// The settings as saved, which the summary and the preset's badge show,
	// read each time the page opens, so a save on the settings page shows
	// here once back: undefined before they answer, null when they could not
	// be read.
	const [settings, setSettings] = useState<ProjectSettings | null>();
	const acceptProposal = useCallback(
		async (proposal: SetupProposal) => {
			const settings = await loadSettings(id);
			const saved = await saveSettings(
				id,
				requestOf({
					...settings,
					...PRESET_FILLS[proposal.preset],
					wait_paths: proposal.paths,
					// A proposed longest check is accepted with the preset; none
					// keeps the one saved.
					check_minutes: proposal.check_minutes ?? settings.check_minutes,
				}),
			);
			setSettings(saved);
			await reloadSetup();
		},
		[id, loadSettings, saveSettings, reloadSetup],
	);

	useEffect(() => {
		let current = true;
		loadProjects().then(
			(projects) => {
				if (current) setProject(projects.find((p) => p.id === id) ?? null);
			},
			() => {
				if (current) setFailed(true);
			},
		);
		return () => {
			current = false;
		};
	}, [id, loadProjects]);
	// Read again once the header paused, continued or stopped it, so its
	// badge and line say what Dev flow holds.
	const reloadProject = useCallback(
		() =>
			loadProjects().then((projects) =>
				setProject(projects.find((p) => p.id === id) ?? null),
			),
		[id, loadProjects],
	);

	useEffect(() => {
		let current = true;
		loadSettings(id).then(
			(answer) => {
				if (current) setSettings(answer);
			},
			() => {
				if (current) setSettings(null);
			},
		);
		return () => {
			current = false;
		};
	}, [id, loadSettings]);

	useEffect(() => {
		let current = true;
		loadSetup(id).then(
			(answer) => {
				if (current) setSetup(answer);
			},
			() => {
				if (current) setSetup(null);
			},
		);
		return () => {
			current = false;
		};
	}, [id, loadSetup]);

	// While a step is under way, the setup is read again every EVERY_MS, as
	// the Machines tab reads its list, so a check a worker takes, passes or
	// fails shows without a reload; once every step is done, or the page
	// closes, it is read no more. A read that fails keeps what is shown, and
	// none is made while the tab is hidden.
	const underWay =
		setup !== undefined && setup !== null && setupUnderWay(setup);
	useEffect(() => {
		if (!underWay) return;
		let current = true;
		const again = window.setInterval(() => {
			if (document.hidden) return;
			loadSetup(id).then(
				(answer) => {
					if (current) setSetup(answer);
				},
				() => {},
			);
		}, EVERY_MS);
		return () => {
			current = false;
			window.clearInterval(again);
		};
	}, [id, loadSetup, underWay]);

	// The board is read once the setup says it is shown, and never while the
	// project is setting up, when its steps stand in its place. It is read
	// again every BOARD_EVERY_MS while the tab is visible and when the window
	// regains focus, as Waiting for you is, so a card that moves shows without
	// a reload. Only a read before any answer says it failed: a later one that
	// fails keeps the board shown, as the Workers card does.
	const boardShown = setup !== undefined && setup?.state !== "setting_up";
	// Reads the board again, once an action on it is done; the read of the
	// effect below while the board is shown, nothing otherwise.
	const rereadBoard = useRef<() => Promise<unknown>>(() => Promise.resolve());
	useEffect(() => {
		if (!boardShown) return;
		let current = true;
		let answered = false;
		const read = () =>
			loadBoard(id).then(
				(answer) => {
					if (!current) return;
					answered = true;
					setBoard(answer);
				},
				() => {
					if (current && !answered) setBoard(null);
				},
			);
		read();
		rereadBoard.current = read;
		const again = window.setInterval(() => {
			if (!document.hidden) read();
		}, BOARD_EVERY_MS);
		const focused = () => {
			read();
		};
		window.addEventListener("focus", focused);
		return () => {
			current = false;
			rereadBoard.current = () => Promise.resolve();
			window.clearInterval(again);
			window.removeEventListener("focus", focused);
		};
	}, [id, loadBoard, boardShown]);

	if (failed) {
		return (
			<>
				<DevflowHeader path={projectSteps(id, undefined)} title="Project" />
				<p className={styles.error} role="alert">
					The project could not be read. Try again.
				</p>
			</>
		);
	}
	// The header comes first in every state, so its title, where the focus
	// goes when the page opens, stays the same element as the project loads.
	if (project === undefined) {
		return <DevflowHeader path={projectSteps(id, undefined)} title="Project" />;
	}
	if (project === null) {
		return (
			<>
				<DevflowHeader path={projectSteps(id, undefined)} title="Project" />
				<EmptyState
					title="There is no such project"
					detail="It may have been disconnected."
					action={
						<a
							className={styles.link}
							href="/devflow/projects"
							onClick={(event) => {
								if (plainClick(event)) {
									event.preventDefault();
									navigate("/devflow/projects");
								}
							}}
						>
							Go to Projects
						</a>
					}
				/>
			</>
		);
	}

	const counted = boardShown && board ? board : undefined;
	const preset = settings?.preset;
	// While it is setting up, the header says how far, and whether the next
	// step is the owner's.
	const progress =
		setup?.state === "setting_up" ? setupProgress(setup) : undefined;
	const setupShown = setup !== undefined && setup !== null && setupShows(setup);
	const counts =
		progress !== undefined
			? `${settingUpLine(progress)}.`
			: counted === undefined
				? null
				: boardSummary(counted);
	return (
		<>
			<DevflowHeader
				path={projectSteps(id, undefined)}
				title={project.name}
				status={
					progress === undefined &&
					preset === undefined &&
					project.paused_at === null ? undefined : (
						<>
							{progress === undefined ? null : (
								<Status tone={progress.mine ? "needs-you" : "running"}>
									Setting up
								</Status>
							)}
							{preset === undefined ? null : (
								<Badge>{PRESET_NAMES[preset]}</Badge>
							)}
							{project.paused_at === null ? null : <Badge>Paused</Badge>}
						</>
					)
				}
				lede={
					<>
						{readLine(project, now())}
						{counts === null ? null : ` ${counts}`}
						{project.paused_at === null ? null : (
							<span className={styles.pausedLine}>
								Paused <When at={project.paused_at} />. The run under way
								finishes; nothing new starts.
							</span>
						)}
					</>
				}
				actions={
					<div className={styles.end}>
						{counted === undefined ? null : (
							<ul className={styles.pills} aria-label="Cards by group">
								{PILLS.map(({ column, label, tone }) => (
									<li key={column} className={styles.pill}>
										<span
											className={styles.dot}
											data-tone={tone}
											aria-hidden="true"
										/>
										<span className={styles.pillLabel}>{label}</span>
										<span className={styles.pillValue}>
											{countOf(counted, column)}
										</span>
									</li>
								))}
							</ul>
						)}
						<PauseActions
							project={project}
							pauseProject={pauseProject}
							stopNow={stopNow}
							changed={reloadProject}
						/>
					</div>
				}
			/>
			{/* The setup and the board, then under them the Workers card beside
			    "When it runs" over the settings, a row that wraps on phone. */}
			<div className={styles.stack}>
				<div className={styles.main}>
					{/* While the project is setting up, its steps stand in place of
					    its board; a registered project whose newer version failed its
					    check shows them above its board. Nothing before the setup
					    answers. */}
					{setupShown ? (
						<SetupPanel
							id={id}
							setup={setup}
							now={now}
							checkAgain={checkAgain}
							mergeSetup={mergeSetup}
							runSetupAgain={runSetupAgain}
							sendSetupBack={sendSetupBack}
							acceptProposal={acceptProposal}
							reload={reloadSetup}
							values={{ loadValues, giveValue, removeValue }}
						/>
					) : null}
					{boardShown ? (
						<BoardPanel
							project={id}
							board={board}
							api={{ actOnBoard, mergeCard, sendBackCard }}
							reload={() => rereadBoard.current()}
						/>
					) : null}
				</div>
				<div className={styles.under}>
					<div className={styles.workersColumn}>
						{/* Read again once the project is paused or continued, since
					    its held says so. */}
						<WorkersPanel
							key={project.paused_at ?? "running"}
							id={id}
							project={project.name}
							now={now}
							loadWorkers={loadWorkers}
							retrySlot={retrySlot}
							where={
								<WhereItRuns
									id={id}
									memory={
										settings === undefined || settings === null
											? settings
											: settings.worker_memory_gb
									}
									loadMachines={loadMachines}
									loadPlacements={loadPlacements}
									savePlacements={savePlacements}
									saveWorkerMemory={saveWorkerMemory}
									placed={reloadSetup}
								/>
							}
						/>
					</div>
					<div className={styles.side}>
						<WhenItRunsCard
							id={id}
							className={styles.card}
							loadSchedules={loadSchedules}
							saveSchedules={saveSchedules}
						/>
						<SettingsSummary id={id} settings={settings} />
					</div>
				</div>
			</div>
		</>
	);
}

/** The header's actions for the whole project: "Pause", or once paused
 * "Continue", and "Stop now", which asks first, since it ends every run under
 * way at once. Each reads the project again once Dev flow answered. */
function PauseActions({
	project,
	pauseProject,
	stopNow,
	changed,
}: {
	project: Project;
	pauseProject: ProjectApi["pauseProject"];
	stopNow: ProjectApi["stopNow"];
	changed: () => Promise<void>;
}) {
	const [asking, setAsking] = useState(false);
	const [busy, setBusy] = useState(false);
	const [failed, setFailed] = useState<string | null>(null);
	const paused = project.paused_at !== null;

	async function act(what: string, change: () => Promise<unknown>) {
		setBusy(true);
		setFailed(null);
		try {
			await change();
			await changed();
		} catch (error) {
			setFailed(`Could not ${what}: ${describe(error)}`);
		} finally {
			setBusy(false);
		}
	}

	return (
		<div className={styles.actions}>
			<Button
				kind="secondary"
				disabled={busy}
				onClick={() =>
					act(paused ? "continue it" : "pause it", () =>
						pauseProject(project.id, !paused),
					)
				}
			>
				{paused ? "Continue" : "Pause"}
			</Button>
			<Button
				kind="ghost"
				className={styles.stopNow}
				disabled={busy}
				onClick={() => setAsking(true)}
			>
				Stop now
			</Button>
			{failed === null ? null : (
				<p className={styles.actionFailed} role="alert">
					{failed}
				</p>
			)}
			<Dialog
				open={asking}
				kind="destructive"
				title={`Stop ${fullName(project)} now?`}
				confirmLabel="Stop now"
				onConfirm={async () => {
					await act("stop it", () => stopNow(project.id));
					setAsking(false);
				}}
				onCancel={() => setAsking(false)}
			>
				This pauses the project and ends every run under way at once. Each run's
				work is kept on its branch.
			</Dialog>
		</div>
	);
}

/** How the summary says whether pull requests wait, as the panel's select
 * names each choice. */
const WAITS: Record<string, string> = {
	never: "Never",
	sometimes: "Sometimes",
	always: "Always",
};

/** What a project runs on, in the words of its settings page's "Runs on",
 * with its daily cap on the API key when it may run on it. */
export const runsOnLine = (
	settings: Pick<ProjectSettings, "runs_on" | "api_daily_usd">,
) => {
	const label =
		RUNS_ON.find((each) => each.value === settings.runs_on)?.label ??
		settings.runs_on;
	return settings.api_daily_usd === null
		? label
		: `${label}, ${settings.api_daily_usd} USD a day on the key`;
};

/** The settings in the side column: the preset, questions before starting,
 * whether pull requests wait, the daily budget, what it runs on and the four
 * labels, as label and value rows, and "Edit settings", which opens the
 * project's settings page. */
function SettingsSummary({
	id,
	settings,
}: {
	id: string;
	settings: ProjectSettings | null | undefined;
}) {
	const rows: [string, string][] = settings
		? [
				["Preset", PRESET_NAMES[settings.preset]],
				["Questions before starting", settings.questions ? "On" : "Off"],
				[
					"Pull requests wait for you",
					WAITS[settings.waits_for_owner] ?? settings.waits_for_owner,
				],
				["Daily budget", budgetLine(settings.daily_token_budget)],
				["Runs on", runsOnLine(settings)],
				["Pick-up label", settings.pickup_label],
				["Hold label", settings.hold_label],
				["Attention label", settings.attention_label],
				["Review label", settings.review_label],
			]
		: [];
	return (
		<Card
			title="Settings"
			className={styles.card}
			footer={<EditSettings id={id} />}
		>
			{settings === null ? (
				<p className={styles.error} role="alert">
					{SETTINGS_NOT_READ}
				</p>
			) : settings === undefined ? null : (
				<dl className={styles.facts}>
					{rows.map(([label, value]) => (
						<div key={label} className={styles.fact}>
							<dt className={styles.factLabel}>{label}</dt>
							<dd className={styles.factValue}>{value}</dd>
						</div>
					))}
				</dl>
			)}
		</Card>
	);
}

/** "Edit settings": a link to the project's settings page, opened in place
 * on a plain click, drawn as a secondary button. The setup's settings step
 * shows it too. */
export function EditSettings({ id }: { id: string }) {
	const to = settingsPath(id);
	return (
		<a
			className={styles.editSettings}
			href={to}
			onClick={(event) => {
				if (plainClick(event)) {
					event.preventDefault();
					navigate(to);
				}
			}}
		>
			Edit settings
		</a>
	);
}

type WorkersPanelProps = Pick<
	ProjectPageProps,
	"id" | "now" | "loadWorkers" | "retrySlot"
> & {
	/** The repository's name, as the rebuild notice names the project. */
	project: string;
	/** "Where its workers run", above the workers that said hello. */
	where: ReactNode;
};

/** The Workers card: Running while a worker was seen in the last ten
 * minutes, else Idle; why no work is handed out, when none is; how many
 * workers are running, seen in the last ten minutes, in thin numerals, and
 * each worker as an inset with its machine and slot. The machine program starts every worker, so the card holds no
 * command. */
function WorkersPanel({
	id,
	project,
	now,
	loadWorkers,
	retrySlot,
	where,
}: WorkersPanelProps) {
	const [list, setList] = useState<WorkerList>();
	const [readFailed, setReadFailed] = useState(false);

	// Read as the card opens and again every EVERY_MS while it is open, as
	// the Machines tab reads its list, so a slot's state and a worker's hello
	// show without a reload; none is made while the tab is hidden, and none
	// once the card closes. Only a read before any answer says it failed: a
	// later one that fails keeps the last list shown.
	useEffect(() => {
		let current = true;
		let answered = false;
		const read = () =>
			loadWorkers(id).then(
				(answer) => {
					if (!current) return;
					answered = true;
					setList(answer);
					setReadFailed(false);
				},
				() => {
					if (current && !answered) setReadFailed(true);
				},
			);
		read();
		const again = window.setInterval(() => {
			if (!document.hidden) read();
		}, EVERY_MS);
		return () => {
			current = false;
			window.clearInterval(again);
		};
	}, [id, loadWorkers]);

	// Counted by the same ten minutes "Not seen since" is, on each render's
	// clock, so the number and the rows never disagree.
	const at = now();
	const quietFor = (worker: Worker) => at - Date.parse(worker.last_seen_at);
	const running =
		list?.workers.filter((worker) => quietFor(worker) < QUIET_MS).length ?? 0;
	// Those seen in the last day stay listed, by when they first said hello,
	// as the route answers them; the rest are folded, newest first.
	const recent = list?.workers.filter((worker) => quietFor(worker) < OLD_MS);
	const old = (list?.workers ?? [])
		.filter((worker) => quietFor(worker) >= OLD_MS)
		.sort((a, b) => quietFor(a) - quietFor(b));
	return (
		<Card
			title="Workers"
			className={styles.card}
			aside={
				list === undefined ? undefined : running > 0 ? (
					<Status tone="running">Running</Status>
				) : (
					<Status tone="idle">Idle</Status>
				)
			}
		>
			<div className={styles.body}>
				{/* The daily budget holds the project after a pause and before
					    every other hold, as the one rule has it, so it is said in
					    their place. */}
				{list?.budget && !PAUSED.includes(list.held ?? "") ? (
					<p className={styles.held}>
						<Status tone="needs-you">No work</Status>
						<span>{list.budget.sentence}</span>
						<RaiseTheBudget id={id} />
					</p>
				) : list?.held ? (
					<p className={styles.held}>
						<Status tone="needs-you">No work</Status>
						<span>{heldNotice(list.held)}</span>
					</p>
				) : null}
				{/* While its jobs carry the API key, alone or continuing on it at
					    the subscription's usage limit, until when and what the key
					    cost today, as the one rule reads it. */}
				{list?.on_the_key ? (
					<p className={styles.held} role="status">
						<span>{list.on_the_key.sentence}</span>
						<span className={styles.mono}>{list.on_the_key.spend}</span>
					</p>
				) : null}
				{/* Six runs in a row failed outside their cards: a broken machine, a
					    usage limit or the network, said rather than left silent. See
					    "Stops" in devflow/README.md. */}
				{list?.cannot_run ? (
					<p className={styles.held} role="status">
						<Status tone="failed">Cannot run</Status>
						<span>{list.cannot_run}</span>
					</p>
				) : null}
				{where}
				{/* Each slot as its machine program last reported it, before
					    any worker has said hello from it, so a build, a wait or a
					    refused recipe is seen where it happens. */}
				{list && list.slots.length > 0 ? (
					<ul className={styles.workers} aria-label="Slots">
						{list.slots.map((slot) => (
							<SlotRow
								key={slot.id}
								slot={slot}
								retry={() => retrySlot(id, slot.id)}
							/>
						))}
					</ul>
				) : null}
				{readFailed ? (
					<p className={styles.error} role="alert">
						{NOT_READ}
					</p>
				) : list === undefined ? null : list.workers.length === 0 ? (
					<p className={styles.muted}>{NO_WORKER}</p>
				) : (
					<>
						<p className={styles.counted}>
							<span className={styles.count}>{running}</span>
							<span className={styles.countCaption}>
								{running === 1 ? "worker running" : "workers running"}
							</span>
						</p>
						{recent && recent.length > 0 ? (
							<ul className={styles.workers} aria-label="Workers">
								{recent.map((worker) => (
									<WorkerRow
										key={worker.id}
										worker={worker}
										project={project}
										now={at}
									/>
								))}
							</ul>
						) : null}
						{old.length > 0 ? (
							<details className={styles.old}>
								<summary className={styles.oldSummary}>
									Old workers ({old.length})
								</summary>
								<ul className={styles.workers} aria-label="Old workers">
									{old.map((worker) => (
										<WorkerRow
											key={worker.id}
											worker={worker}
											project={project}
											now={at}
										/>
									))}
								</ul>
							</details>
						) : null}
					</>
				)}
			</div>
		</Card>
	);
}

type WhereItRunsProps = Pick<
	ProjectApi,
	"loadMachines" | "loadPlacements" | "savePlacements" | "saveWorkerMemory"
> & {
	id: string;
	/** The memory per worker as the settings answered it: undefined before
	 * they do, null when they could not be read, and then it is not shown. */
	memory: number | null | undefined;
	/** Called once a save went through, since it decides what the setup step
	 * says. */
	placed: () => Promise<unknown>;
};

/** "Where its workers run": each of the user's machines, online or not, with
 * how many of the project's workers it should run, and how many it is wanted
 * to run as saved; the memory each worker gets; and Save, which replaces the
 * whole list, a machine at 0 left out, and the memory when it changed. With no
 * machine, a link to the Machines tab; placed nowhere, it says to choose. */
function WhereItRuns({
	id,
	memory,
	loadMachines,
	loadPlacements,
	savePlacements,
	saveWorkerMemory,
	placed,
}: WhereItRunsProps) {
	// The machines and where it runs as saved: undefined before they answer,
	// null when they could not be read.
	const [machines, setMachines] = useState<Machine[] | null>();
	const [placements, setPlacements] = useState<Placement[] | null>();
	// The form: each machine's count and the memory, as typed.
	const [counts, setCounts] = useState<Record<string, string>>({});
	const [memoryText, setMemoryText] = useState<string>();
	const [savedMemory, setSavedMemory] = useState<number>();
	const [saving, setSaving] = useState(false);
	const [error, setError] = useState<string | null>(null);

	useEffect(() => {
		let current = true;
		Promise.all([loadMachines(), loadPlacements(id)]).then(
			([mine, where]) => {
				if (!current) return;
				setMachines(mine);
				setPlacements(where);
				setCounts(countsOf(mine, where));
			},
			() => {
				if (current) setMachines(null);
			},
		);
		return () => {
			current = false;
		};
	}, [id, loadMachines, loadPlacements]);

	// The memory as the settings answered it, until a save here changes it.
	const memoryNow = savedMemory ?? memory;
	useEffect(() => {
		if (typeof memoryNow === "number") setMemoryText(String(memoryNow));
	}, [memoryNow]);

	const save = async (event: FormEvent) => {
		event.preventDefault();
		if (!machines) return;
		const request: PlacementRequest[] = [];
		for (const machine of machines) {
			const workers = wholeIn(counts[machine.id] ?? "0", 0, MOST_WORKERS);
			if (workers === null) {
				setError(workersRange(machine.name));
				return;
			}
			if (workers > 0) request.push({ machine_id: machine.id, workers });
		}
		const gb =
			typeof memoryNow === "number"
				? wholeIn(memoryText ?? "", MEMORY.least, MEMORY.most)
				: undefined;
		if (gb === null) {
			setError(MEMORY_RANGE);
			return;
		}
		setSaving(true);
		try {
			const saved = await savePlacements(id, request);
			setPlacements(saved);
			setCounts(countsOf(machines, saved));
			if (gb !== undefined && gb !== memoryNow) {
				setSavedMemory(await saveWorkerMemory(id, gb));
			}
			setError(null);
			await placed();
		} catch (failure) {
			setError(`Could not save where its workers run: ${describe(failure)}`);
		}
		setSaving(false);
	};

	const placedAny = placements?.some((each) => each.workers > 0) ?? false;
	const wanted = (machine: string) =>
		placements?.find((each) => each.machine_id === machine)?.workers ?? 0;
	return (
		<section className={styles.where} aria-label="Where its workers run">
			<p className={styles.label}>Where its workers run</p>
			{machines === null ? (
				<p className={styles.error} role="alert">
					{PLACEMENTS_NOT_READ}
				</p>
			) : machines === undefined ? null : (
				<>
					{placedAny ? null : <p className={styles.muted}>{CHOOSE_WHERE}</p>}
					{machines.length === 0 ? (
						<p className={styles.line}>
							No machine yet. Add one on the <MachinesLink />.
						</p>
					) : (
						<form className={styles.placing} onSubmit={save} noValidate>
							<ul className={styles.machines} aria-label="Machines">
								{machines.map((machine) => (
									<li key={machine.id} className={styles.machine}>
										<span className={styles.machineHead}>
											<span className={styles.workerName}>{machine.name}</span>
											{machine.online ? (
												<Status tone="running">Online</Status>
											) : (
												<Status tone="idle">Offline</Status>
											)}
										</span>
										{wanted(machine.id) > 0 ? (
											<span className={styles.wanted}>
												{wantedLine(wanted(machine.id))}
											</span>
										) : null}
										<TextField
											label="Workers"
											aria-label={`Workers on ${machine.name}`}
											className={styles.number}
											type="number"
											inputMode="numeric"
											min={0}
											max={MOST_WORKERS}
											step={1}
											value={counts[machine.id] ?? "0"}
											onChange={(event) =>
												setCounts((before) => ({
													...before,
													[machine.id]: event.target.value,
												}))
											}
										/>
									</li>
								))}
							</ul>
							{memoryText === undefined ? null : (
								<TextField
									label="Memory per worker, GB"
									className={styles.number}
									type="number"
									inputMode="numeric"
									min={MEMORY.least}
									max={MEMORY.most}
									step={1}
									value={memoryText}
									onChange={(event) => setMemoryText(event.target.value)}
								/>
							)}
							{error === null ? null : (
								<p className={styles.error} role="alert">
									{error}
								</p>
							)}
							<div>
								<Button kind="secondary" type="submit" disabled={saving}>
									Save
								</Button>
							</div>
						</form>
					)}
				</>
			)}
		</section>
	);
}

/** Each machine's count as the form starts it: its placement's, or 0. */
const countsOf = (machines: Machine[], placements: Placement[]) =>
	Object.fromEntries(
		machines.map((machine) => [
			machine.id,
			String(
				placements.find((each) => each.machine_id === machine.id)?.workers ?? 0,
			),
		]),
	);

/** The text as a whole number from least to most, or null when it is not
 * one. */
const wholeIn = (text: string, least: number, most: number): number | null => {
	if (!/^\d+$/.test(text.trim())) return null;
	const value = Number(text.trim());
	return value >= least && value <= most ? value : null;
};

/** The Machines tab, opened in place on a plain click. */
function MachinesLink() {
	const to =
		SECTIONS.find((section) => section.key === "machines")?.path ??
		"/devflow/machines";
	return (
		<a
			className={styles.inline}
			href={to}
			onClick={(event) => {
				if (plainClick(event)) {
					event.preventDefault();
					navigate(to);
				}
			}}
		>
			Machines tab
		</a>
	);
}

/** A command to paste, labelled, in the mono font on an inset, with a
 * button that copies it; a feature's page shows its branch's with it. */
export function Command({
	label,
	copyLabel,
	text,
	copy,
}: {
	label: string;
	copyLabel: string;
	text: string;
	copy: (text: string) => Promise<void>;
}) {
	const [copied, setCopied] = useState(false);
	const [failed, setFailed] = useState(false);

	const copyCommand = async () => {
		try {
			await copy(text);
			setCopied(true);
			setFailed(false);
		} catch {
			setFailed(true);
		}
	};

	return (
		<section className={styles.command} aria-label={label}>
			<p className={styles.commandLabel}>{label}</p>
			<pre className={styles.commandText}>
				<code>{text}</code>
			</pre>
			{failed ? (
				<p className={styles.error} role="alert">
					{NOT_COPIED_COMMAND}
				</p>
			) : null}
			<div>
				<Button kind="secondary" onClick={copyCommand}>
					{copied ? "Copied" : copyLabel}
				</Button>
			</div>
		</section>
	);
}

/** A slot as an inset row: where it is, how it stands as a status label,
 * what is wrong, as text, when something is, with "Try again" when it failed;
 * no longer wanted, that its worker goes once its run ends; and, waiting to be
 * replaced, that its worker finishes its card first. */
function SlotRow({ slot, retry }: { slot: Slot; retry: () => Promise<void> }) {
	const state = slot.state ? SLOT_STATES[slot.state] : undefined;
	// Asked once: the next sync answers it, and the card read again then shows
	// how the slot stands.
	const [asked, setAsked] = useState<"asking" | "asked" | "failed">();
	const tryAgain = () => {
		setAsked("asking");
		retry().then(
			() => setAsked("asked"),
			() => setAsked("failed"),
		);
	};
	return (
		<li className={styles.worker}>
			<span className={styles.slotLine}>
				<span className={styles.workerName}>
					{placeLine(slot.machine_name, slot.kind, slot.number)}
				</span>
				<Status tone={state?.tone ?? "idle"}>
					{state?.word ?? NOT_STARTED}
				</Status>
			</span>
			{slot.problem ? (
				<span className={styles.problem}>{slot.problem}</span>
			) : null}
			{slot.state === "replacing" ? (
				<span className={styles.runs}>{FINISHES_FIRST}</span>
			) : null}
			{slot.state === "failed" ? (
				asked === "asked" ? (
					<span className={styles.runs} role="status">
						{RETRY_ASKED}
					</span>
				) : (
					<span className={styles.retry}>
						<Button
							kind="secondary"
							onClick={tryAgain}
							disabled={asked === "asking"}
						>
							Try again
						</Button>
						{asked === "failed" ? (
							<span className={styles.error} role="alert">
								{RETRY_FAILED}
							</span>
						) : null}
					</span>
				)
			) : null}
			{slot.wanted ? null : <span className={styles.runs}>{NOT_WANTED}</span>}
		</li>
	);
}

/** A worker as an inset row: its name, its machine and slot, what it runs,
 * when it was last seen,
 * or, quiet for ten minutes, since when it has not been, and, when it needs
 * building again, why. */
function WorkerRow({
	worker,
	project,
	now,
}: {
	worker: Worker;
	project: string;
	now: number;
}) {
	const seen = Date.parse(worker.last_seen_at);
	const quiet = now - seen >= QUIET_MS;
	return (
		<li className={styles.worker}>
			<span className={styles.workerName}>{worker.name}</span>
			<span className={styles.runs}>{slotLine(worker)}</span>
			{worker.rebuild ? (
				<span className={styles.rebuild}>
					<Status tone="needs-you">Rebuild</Status>
					<span>{rebuildNotice(project, worker.rebuild)}</span>
				</span>
			) : null}
			<span className={styles.runs}>
				Recipe <span className={styles.mono}>{worker.recipe_version}</span> on{" "}
				<span className={styles.mono}>{worker.base_image}</span>
			</span>
			<span className={quiet ? styles.quiet : styles.seen}>
				{quiet ? (
					<>
						Not seen since <When at={worker.last_seen_at} />
					</>
				) : (
					<>
						Last seen{" "}
						<time className={styles.mono} dateTime={worker.last_seen_at}>
							{duration(Math.max(0, now - seen))} ago
						</time>
					</>
				)}
			</span>
		</li>
	);
}

const DATE_TIME = new Intl.DateTimeFormat("en-GB", {
	dateStyle: "medium",
	timeStyle: "short",
});

/** A moment, as the date and the time in the reader's own zone, in the
 * mono font. */
function When({ at }: { at: string }) {
	return (
		<time className={styles.mono} dateTime={at}>
			{DATE_TIME.format(new Date(at))}
		</time>
	);
}
