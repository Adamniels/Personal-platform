// A project's page, opened from its row on Projects, in three parts, each a tab under the one
// header with its own address: the board at /devflow/projects/<id>, its workers at /workers and its
// settings at /settings. The header holds the path, Projects, the name as the page title with the
// preset its saved settings match beside it, a line saying when it was read and counting its
// cards, and on the right Pause and Stop now. What holds its work back, "No work" with why, stands
// above the tabs, since it matters on each. Board is the board, see board.tsx, or while the project
// is setting up its Setup panel in its place. Workers is the Workers card: under "Where its
// workers run", each of the user's machines with how many of the project's workers it should run
// and the memory each gets, which the machine program makes so; then each slot as its machine
// program last reported it; then the workers that have said hello with a key of one of the
// project's slots, each with its machine and whether it works, is free or is on hold, and why, its
// id, recipe and base image folded under "Technical details" with the old workers. Settings is
// the settings page, see settings.tsx; leaving it with changes not saved, by a tab, the path or
// the menu, asks first. No key and no command is on the page: the machine program starts every
// worker. See "A project's page", "Workers" and "Starting a worker" in devflow/README.md.
import {
	Badge,
	Button,
	Card,
	Dialog,
	EmptyState,
	Status,
	type StatusTone,
	Tab,
	TabPanel,
	Tabs,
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
import { describe, type LinkState } from "./actions";
import { NAV_GO_EVENT, navigate, plainClick } from "./address";
import type { GetAnswer } from "./api/client";
import type { components } from "./api/schema";
import { type Board, type BoardApi, BoardPanel, boardSummary } from "./board";
import { RaiseTheBudget } from "./budget";
import { EVERY_MS, type Machine } from "./machines";
import { DevflowHeader, projectSteps } from "./page-header";
import styles from "./project.module.css";
import type { Project } from "./projects";
import {
	PROJECT_TABS,
	type ProjectTab,
	projectTabPath,
	SECTIONS,
	settingsPath,
} from "./sections";
import {
	PRESET_FILLS,
	PRESET_NAMES,
	type ProjectSettings,
	requestOf,
	SettingsPage,
	type SettingsPageApi,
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
import { TechnicalFold } from "./technical-fold";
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
			: kind === "try"
				? `On ${machine}, your copy of a feature`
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

/** Why no worker of the project is handed work, by the list's held. */
export const heldNotice = (held: string): string => {
	switch (held) {
		case "all_paused":
			return "No work is handed out: you paused everything. Continue everything on Running now";
		case "paused":
			return "No work is handed out: you paused it. Continue it at the top of this page";
		case "stopped":
			return "No work is handed out: something landed on a branch Dev flow watches, its default branch or a feature's, that Dev flow did not put there. Look at it under Needs you, and resume it there";
		case "unwatched":
			return "No work is handed out: Dev flow has not read its default branch in the last five minutes, and starts again once it has";
		case "claude_login_expired":
			return "No work is handed out: your Claude login is past its renewal. Give a new one on the Projects page";
		default:
			return "No work is handed out until you give your Claude login on the Projects page";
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
export type ProjectApi = SettingsPageApi &
	BoardApi &
	SetupApi & {
		loadProjects: () => Promise<Project[]>;
		loadWorkers: (id: string) => Promise<WorkerList>;
		/** The user's machines, as the Machines page lists them. */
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
	/** The part of the page its address names. */
	tab: ProjectTab;
	/** Goes to Projects, once the project is disconnected from its
	 * settings. */
	disconnected: () => void;
	/** The time, in milliseconds since the epoch, workers are judged by. */
	now: () => number;
	/** The caller's GitHub link, which the board's Merge needs. */
	link?: LinkState;
};

const fullName = (project: Project) => `${project.owner}/${project.name}`;

/** The start of the header's line: how long ago the project was last read,
 * or that it has not been yet. */
const readLine = (project: Project, now: number): string =>
	project.last_read_at === null
		? "Not read yet."
		: `Read ${duration(Math.max(0, now - Date.parse(project.last_read_at)))} ago.`;

/** The project's header, what holds its work back, and its three tabs,
 * Board, Workers and Settings, each at its own address, the one `tab` names
 * shown; or a not found state when the caller has no project by that id.
 * The header is the same on all three. Nothing before the projects answer. */
export function ProjectPage({
	id,
	tab,
	now,
	link,
	disconnected,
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
	saveTimeZone,
	loadApiKey,
	disconnect,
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
	// The settings as saved, which the preset's badge and the memory per
	// worker show, read as the page opens and given again by the Settings tab
	// once it saves: undefined before they answer, null when they could not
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
	// the Machines page reads its list, so a check a worker takes, passes or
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
	// on every tab, since the header counts it, and again every BOARD_EVERY_MS
	// while the tab is visible and when the window regains focus, as Needs you
	// is, so a card that moves shows without a reload. Only a read before any
	// answer says it failed: a later one that fails keeps the board shown, as
	// the workers do.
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

	// The workers, read on every tab, since what holds the project's work
	// back stands above the tabs, and again once it is paused or continued.
	const workers = useWorkers(id, loadWorkers, project?.paused_at ?? null);

	// The changes on the Settings tab not saved yet, which the page asks
	// about before the owner leaves them by a tab, the path or the menu; the
	// address it would go to while it asks.
	const unsaved = useRef(0);
	const unsavedChanged = useCallback((count: number) => {
		unsaved.current = count;
	}, []);
	const [leaving, setLeaving] = useState<{
		path: string;
		count: number;
	} | null>(null);
	const asks = tab === "settings";
	/** Goes to an address of Dev flow, asking first while settings are not
	 * saved. */
	const go = (path: string) => {
		if (asks && unsaved.current > 0) {
			setLeaving({ path, count: unsaved.current });
			return;
		}
		navigate(path);
	};
	useLeaveGuard(asks, unsaved, setLeaving);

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
	const memory =
		settings === undefined || settings === null
			? settings
			: settings.worker_memory_gb;
	return (
		<>
			<DevflowHeader
				path={projectSteps(id, undefined)}
				title={project.name}
				onNavigate={go}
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
					<PauseActions
						project={project}
						pauseProject={pauseProject}
						stopNow={stopNow}
						changed={reloadProject}
					/>
				}
			/>
			{/* What holds its work back matters on every tab, so it stands
			    above them. */}
			<HoldsBack id={id} list={workers.list} />
			<Tabs
				label="Project"
				value={tab}
				onChange={(next) => go(projectTabPath(id, next as ProjectTab))}
				className={styles.tabs}
			>
				{PROJECT_TABS.map(({ key, label }) => (
					<Tab key={key} value={key}>
						{label}
					</Tab>
				))}
				{PROJECT_TABS.map(({ key }) => (
					<TabPanel key={key} value={key} className={styles.panel}>
						{key !== tab ? null : key === "board" ? (
							<div className={styles.stack}>
								{/* While the project is setting up, its steps stand in
								    place of its board; a registered project whose newer
								    version failed its check shows them above its board.
								    Nothing before the setup answers. */}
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
										link={link}
										stopped={workers.list?.held === "stopped"}
									/>
								) : null}
							</div>
						) : key === "workers" ? (
							<WorkersPanel
								id={id}
								project={project.name}
								now={now}
								list={workers.list}
								readFailed={workers.failed}
								retrySlot={retrySlot}
								where={
									<WhereItRuns
										id={id}
										memory={memory}
										loadMachines={loadMachines}
										loadPlacements={loadPlacements}
										savePlacements={savePlacements}
										saveWorkerMemory={saveWorkerMemory}
										placed={reloadSetup}
									/>
								}
							/>
						) : (
							<SettingsPage
								project={project}
								disconnected={disconnected}
								unsavedChanged={unsavedChanged}
								saved={setSettings}
								loadSettings={loadSettings}
								saveSettings={saveSettings}
								loadValues={loadValues}
								giveValue={giveValue}
								removeValue={removeValue}
								loadSchedules={loadSchedules}
								saveSchedules={saveSchedules}
								saveTimeZone={saveTimeZone}
								loadApiKey={loadApiKey}
								disconnect={disconnect}
							/>
						)}
					</TabPanel>
				))}
			</Tabs>
			<Dialog
				open={leaving !== null}
				kind="destructive"
				title={LEAVE_UNSAVED}
				confirmLabel="Leave"
				onConfirm={() => {
					const to = leaving?.path;
					setLeaving(null);
					unsaved.current = 0;
					if (to !== undefined) goAnywhere(to);
				}}
				onCancel={() => setLeaving(null)}
			>
				{leavingLine(leaving?.count ?? 0)}
			</Dialog>
		</>
	);
}

/** The question asked before unsaved settings are left. */
export const LEAVE_UNSAVED = "Leave without saving?";

/** What the question says is lost. */
export const leavingLine = (count: number) =>
	count === 1
		? "1 change to the settings is not saved, and is lost if you leave."
		: `${count} changes to the settings are not saved, and are lost if you leave.`;

/** Goes to a path: within the application when it is Dev flow's, else by
 * loading it. */
function goAnywhere(path: string) {
	if (/^\/devflow(?=$|[/?])/.test(path)) navigate(path);
	else window.location.assign(path);
}

/** While `asks`, asks before the menu leaves unsaved settings: its
 * "platform-nav-go" is taken, before the application's own handler takes it,
 * and the question asked; and the browser asks before the page is closed or
 * reloaded. */
function useLeaveGuard(
	asks: boolean,
	unsaved: { current: number },
	ask: (leaving: { path: string; count: number }) => void,
) {
	useEffect(() => {
		if (!asks) return;
		const menu = (event: Event) => {
			const path = (event as CustomEvent<{ path?: unknown } | null>).detail
				?.path;
			if (typeof path !== "string" || unsaved.current === 0) return;
			event.preventDefault();
			event.stopImmediatePropagation();
			ask({ path, count: unsaved.current });
		};
		const unload = (event: BeforeUnloadEvent) => {
			if (unsaved.current === 0) return;
			event.preventDefault();
		};
		window.addEventListener(NAV_GO_EVENT, menu, { capture: true });
		window.addEventListener("beforeunload", unload);
		return () => {
			window.removeEventListener(NAV_GO_EVENT, menu, { capture: true });
			window.removeEventListener("beforeunload", unload);
		};
	}, [asks, unsaved, ask]);
}

/** The project's workers, read as the page opens and again every EVERY_MS
 * while it is open, as the Machines page reads its list, so a slot's state
 * and a worker's hello show without a reload; none is made while the tab is
 * hidden, and none once the page closes. Read anew when `again` changes.
 * Only a read before any answer says it failed: a later one that fails
 * keeps the last list shown. */
function useWorkers(
	id: string,
	loadWorkers: ProjectApi["loadWorkers"],
	again: unknown,
): { list: WorkerList | undefined; failed: boolean } {
	const [list, setList] = useState<WorkerList>();
	const [failed, setFailed] = useState(false);
	// biome-ignore lint/correctness/useExhaustiveDependencies: `again` is what reads them anew.
	useEffect(() => {
		let current = true;
		let answered = false;
		const read = () =>
			loadWorkers(id).then(
				(answer) => {
					if (!current) return;
					answered = true;
					setList(answer);
					setFailed(false);
				},
				() => {
					if (current && !answered) setFailed(true);
				},
			);
		read();
		const timer = window.setInterval(() => {
			if (!document.hidden) read();
		}, EVERY_MS);
		return () => {
			current = false;
			window.clearInterval(timer);
		};
	}, [id, loadWorkers, again]);
	return { list, failed };
}

/** What holds the project's work back, above its tabs: "No work" with why,
 * the daily budget after a pause and before every other hold, as the one
 * rule has it; and "Cannot run" once its runs keep failing outside their
 * cards. Nothing while it hands out work. */
function HoldsBack({ id, list }: { id: string; list: WorkerList | undefined }) {
	if (list === undefined) return null;
	const budget = list.budget && !PAUSED.includes(list.held ?? "");
	if (!budget && !list.held && !list.cannot_run) return null;
	return (
		<section className={styles.holds} aria-label="What holds its work back">
			{budget && list.budget ? (
				<p className={styles.held}>
					<Status tone="needs-you">No work</Status>
					<span>{list.budget.sentence}</span>
					<RaiseTheBudget id={id} />
				</p>
			) : list.held ? (
				<p className={styles.held}>
					<Status tone="needs-you">No work</Status>
					<span>{heldNotice(list.held)}</span>
				</p>
			) : null}
			{/* Six runs in a row failed outside their cards: a broken machine, a
			    usage limit or the network, said rather than left silent. See
			    "Stops" in devflow/README.md. */}
			{list.cannot_run ? (
				<p className={styles.held} role="status">
					<Status tone="failed">Cannot run</Status>
					<span>{list.cannot_run}</span>
				</p>
			) : null}
		</section>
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

type WorkersPanelProps = Pick<ProjectPageProps, "id" | "now" | "retrySlot"> & {
	/** The repository's name, as the rebuild notice names the project. */
	project: string;
	/** The workers as the page last read them; undefined before they answer. */
	list: WorkerList | undefined;
	/** Whether the first read failed. */
	readFailed: boolean;
	/** "Where its workers run", above the workers that said hello. */
	where: ReactNode;
};

/** The Workers tab's card: Working while a worker works by its state,
 * `WorkerStates` as its row and Home read it, else Idle; while its jobs carry the API key, until when and what
 * it cost; where its workers run, the form for how many and their memory;
 * each slot; how many workers are online, in thin numerals; and each worker
 * as an inset with its machine, whether it works, is free or is on hold, and
 * why. Each worker's id, recipe and base image, and the workers not seen for
 * a day, are folded under "Technical details". The machine program starts
 * every worker, so the card holds no command. */
function WorkersPanel({
	id,
	project,
	now,
	list,
	readFailed,
	retrySlot,
	where,
}: WorkersPanelProps) {
	// Counted by each worker's state, the one rule its row and Home's Workers
	// card read, so the number and the rows never disagree: working, free or
	// on hold is online, a problem or an older worker of its slot is not.
	// Working alone is what the status beside the title calls Working.
	const at = now();
	const quietFor = (worker: Worker) => at - Date.parse(worker.last_seen_at);
	const working = list?.workers.some(
		(worker) => quietFor(worker) < OLD_MS && worker.doing?.state === "working",
	);
	const online =
		list?.workers.filter(
			(worker) =>
				quietFor(worker) < OLD_MS &&
				worker.doing != null &&
				worker.doing.state !== "problem",
		).length ?? 0;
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
				list === undefined ? undefined : working ? (
					<Status tone="running">Working</Status>
				) : (
					<Status tone="idle">Idle</Status>
				)
			}
		>
			<div className={styles.body}>
				{/* While its jobs carry the API key, alone or continuing on it at
				    the subscription's usage limit, until when and what the key
				    cost today, as the one rule reads it. */}
				{list?.on_the_key ? (
					<p className={styles.held} role="status">
						<span>{list.on_the_key.sentence}</span>
						<span className={styles.mono}>{list.on_the_key.spend}</span>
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
							<span className={styles.count}>{online}</span>
							<span className={styles.countCaption}>
								{online === 1 ? "worker online" : "workers online"}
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
						<TechnicalFold>
							{recent && recent.length > 0 ? (
								<ul
									className={styles.workers}
									aria-label="Each worker's details"
								>
									{recent.map((worker) => (
										<WorkerDetails key={worker.id} worker={worker} />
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
												details
											/>
										))}
									</ul>
								</details>
							) : null}
						</TechnicalFold>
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
 * machine, a link to the Machines page; placed nowhere, it says to choose. */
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

/** The Machines page, opened in place on a plain click. */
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
			Machines page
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

/** What holds a worker, by the reason Dev flow names, and how the hold ends
 * when it has no time of its own: the same words Home says. */
const HOLDS: Record<string, { what: string; ends: string | null }> = {
	all_paused: { what: "Everything is paused", ends: "Until you continue it" },
	paused: { what: "Paused", ends: "Until you continue it" },
	schedule: { what: "Outside its schedule", ends: "No schedule is on" },
	budget: { what: "Daily budget reached", ends: null },
	usage_limit: { what: "At Claude's usage limit", ends: null },
	api_cap: { what: "API key spend reached for today", ends: null },
	no_claude_login: { what: "No Claude login", ends: "Until you give one" },
	claude_login_expired: {
		what: "The Claude login has expired",
		ends: "Until you give a new one",
	},
	stopped: {
		what: "Something landed that Dev flow did not put there",
		ends: "Until you resume it",
	},
	unwatched: {
		what: "Its default branch has not been read lately",
		ends: "Starts by itself",
	},
	cannot_run: { what: "Dev flow cannot run its cards", ends: null },
	setup: { what: "It needs setting up", ends: "Until it is set up" },
	checking: { what: "Its recipe is being checked", ends: "Starts by itself" },
	rebuild: { what: "Being built again", ends: "Starts by itself" },
	starting: { what: "Starting", ends: "Starts by itself" },
};

/** What a working worker does to its card, by the name Dev flow sends. */
const DOINGS: Record<string, string> = {
	reading: "Reading",
	building: "Building",
	checking: "Checking",
	reviewing: "Reviewing",
	fixing: "Fixing",
	joining_changes: "Joining changes",
	trying: "Trying",
};

const WEEKDAYS = ["Sun", "Mon", "Tue", "Wed", "Thu", "Fri", "Sat"];

/** When a time that has passed was, from `now`, in the offset Dev flow
 * sent it in: "10:26" today, "yesterday 22:05", and a date before that, as
 * Home says it, so a worker quiet since an earlier day does not read as
 * quiet since today. */
export function sinceWhen(at: string, now: number): string {
	const said = wallClock(at, now);
	const clock = wallClock(at, now, false);
	if (said === `today ${clock}`) return clock;
	const offset = /([+-])(\d\d):(\d\d)$/.exec(at);
	const shift = offset
		? (offset[1] === "-" ? -1 : 1) *
			(Number(offset[2]) * 60 + Number(offset[3])) *
			60_000
		: 0;
	const day = (time: number) =>
		Math.floor((time + shift) / (24 * 60 * 60 * 1000));
	return day(now) - day(Date.parse(at)) === 1 ? `yesterday ${clock}` : said;
}

/** A time Dev flow sent in the user's zone's offset, as wall clock there:
 * "18:00", "today 18:00", "tomorrow 00:00", a weekday within the week, or a
 * date, from `now`, as Home says it. */
export function wallClock(at: string, now: number, withDay = true): string {
	const offset = /([+-])(\d\d):(\d\d)$/.exec(at);
	const shift = offset
		? (offset[1] === "-" ? -1 : 1) *
			(Number(offset[2]) * 60 + Number(offset[3])) *
			60_000
		: 0;
	const there = new Date(Date.parse(at) + shift);
	const today = new Date(now + shift);
	const clock = `${String(there.getUTCHours()).padStart(2, "0")}:${String(there.getUTCMinutes()).padStart(2, "0")}`;
	if (!withDay) return clock;
	const days = Math.round(
		(Date.UTC(there.getUTCFullYear(), there.getUTCMonth(), there.getUTCDate()) -
			Date.UTC(
				today.getUTCFullYear(),
				today.getUTCMonth(),
				today.getUTCDate(),
			)) /
			(24 * 60 * 60 * 1000),
	);
	const day =
		days === 0
			? "today"
			: days === 1
				? "tomorrow"
				: days > 1 && days < 7
					? WEEKDAYS[there.getUTCDay()]
					: `${there.getUTCDate()} ${new Intl.DateTimeFormat("en-GB", { month: "short", timeZone: "UTC" }).format(there)}`;
	return `${day} ${clock}`;
}

/** What a worker does, as its row says it: the word of its status, its
 * tone, and why, from the state Dev flow works out for Home too, so the two
 * never differ. Working in the running colours, free and on hold in the idle
 * ones, a problem in the failed ones; never amber, since a worker never needs
 * you. An older worker of the same slot, which has no state, is not seen. */
export function workerState(
	worker: Worker,
	project: string,
	now: number,
): { word: string; tone: StatusTone; why: string | null } {
	const doing = worker.doing;
	if (!doing) return { word: "Not seen", tone: "idle", why: null };
	switch (doing.state) {
		case "working": {
			const what = DOINGS[doing.doing ?? ""] ?? "Running";
			const title =
				doing.title ??
				(doing.doing === "checking"
					? "Checking the recipe"
					: "Setting the project up");
			return { word: "Working", tone: "running", why: `${what}: ${title}` };
		}
		case "free":
			return {
				word: "Free",
				tone: "idle",
				why: doing.title ? `${doing.title} waits for you` : "No cards to take",
			};
		case "problem":
			return {
				word: "Problem",
				tone: "failed",
				why:
					doing.reason === "not_started"
						? "It could not start"
						: doing.since
							? `Not heard from since ${sinceWhen(doing.since, now)}`
							: "Not heard from yet",
			};
		default: {
			// Its place lent to your copy of a feature, until the copy closes.
			if (doing.reason === "trying")
				return {
					word: "On hold",
					tone: "idle",
					why: [
						doing.title
							? `You are trying ${doing.title}`
							: "You are trying a feature",
						doing.until
							? `Closes by itself ${wallClock(doing.until, now)}`
							: "Until you close it",
					].join(". "),
				};
			// Built again, its machine says why: a new recipe or base image.
			if (doing.reason === "rebuild" && worker.rebuild)
				return {
					word: "On hold",
					tone: "idle",
					why: rebuildNotice(project, worker.rebuild),
				};
			const hold = HOLDS[doing.reason ?? ""];
			const until = doing.until
				? `${doing.reason === "cannot_run" ? "Tries again" : "Starts by itself"} ${wallClock(doing.until, now)}`
				: (hold?.ends ?? null);
			return {
				word: "On hold",
				tone: "idle",
				why: [hold?.what ?? "On hold", until].filter(Boolean).join(". "),
			};
		}
	}
}

/** A worker as an inset row: its machine and its slot there, whether it
 * works, is free or is on hold as a status label, why, and when it was last
 * seen, or, quiet for ten minutes, since when it has not been. With
 * `details`, as an old worker in "Technical details", its name, id, recipe
 * and base image too. */
function WorkerRow({
	worker,
	project,
	now,
	details = false,
}: {
	worker: Worker;
	project: string;
	now: number;
	details?: boolean;
}) {
	const seen = Date.parse(worker.last_seen_at);
	const quiet = now - seen >= QUIET_MS;
	const state = workerState(worker, project, now);
	return (
		<li className={styles.worker}>
			<span className={styles.slotLine}>
				<span className={styles.workerName}>{slotLine(worker)}</span>
				<Status tone={state.tone}>{state.word}</Status>
			</span>
			{state.why === null ? null : (
				<span className={styles.why}>{state.why}</span>
			)}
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
			{details ? <TechnicalLines worker={worker} /> : null}
		</li>
	);
}

/** A worker in "Technical details": where it runs, then its name, id,
 * recipe and base image. */
function WorkerDetails({ worker }: { worker: Worker }) {
	return (
		<li className={styles.worker}>
			<span className={styles.workerName}>{slotLine(worker)}</span>
			<TechnicalLines worker={worker} />
		</li>
	);
}

/** A worker's name, the container's hostname, its id, and the recipe and
 * base image it runs, in the mono font. */
function TechnicalLines({ worker }: { worker: Worker }) {
	return (
		<>
			<span className={styles.runs}>
				<span className={styles.mono}>{worker.name}</span>, id{" "}
				<span className={styles.mono}>{worker.id}</span>
			</span>
			<span className={styles.runs}>
				Recipe <span className={styles.mono}>{worker.recipe_version}</span> on{" "}
				<span className={styles.mono}>{worker.base_image}</span>
			</span>
		</>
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
