// "Running now": a card for each run under way of the owner's projects, oldest first, its card's
// title, under it the project and the feature, what is done to it in words and for how long; its
// log folded, its stream open only while it is open, and the worker, the model and the tokens
// under "Technical details" beside it; "Open the card" and "Stop now". Under the runs "Next up",
// the cards that come next, each with what it waits for, and last "Pause everything". The list
// comes from GET /devflow/api/running and then its stream, the log of each run from its own; every
// text a worker sent is shown as text, never as HTML. See "The pages" in devflow/README.md.
import {
	Button,
	Dialog,
	EmptyState,
	Status,
	Switch,
	Table,
	type TableColumn,
	useToast,
} from "@platform/ui";
import {
	type QueryClient,
	useQuery,
	useQueryClient,
} from "@tanstack/react-query";
import {
	type MouseEvent,
	type ReactNode,
	useEffect,
	useId,
	useLayoutEffect,
	useRef,
	useState,
} from "react";
import { describe } from "./actions";
import { navigate, plainClick } from "./address";
import type { GetAnswer } from "./api/client";
import { budgetPath, CHANGE_HOW_IT_RUNS, RAISE_THE_BUDGET } from "./budget";
import { PageLink } from "./detail";
import { AGAIN, CLOSED, dataOf, type EventStream } from "./events";
import { type LogLine, LogLines, logStyles } from "./run-log";
import { RUN_NOW, type RunNowApi, runningOutside } from "./run-now";
import styles from "./running.module.css";
import { schedulesPath } from "./schedules";
import { cardPath, featurePath, projectPath, SECTIONS } from "./sections";
import { amount } from "./tokens";
import { ours, TRY_WORDS, tryState } from "./try-it";

export type RunningList = GetAnswer<"/running">;
export type RunningRun = RunningList["runs"][number];

/** The owner's copy of a feature, a row of its own on Running now. */
export type RunningCopy = NonNullable<RunningList["copy"]>;

/** A card that comes next, as "Next up" lists it. */
export type NextCard = RunningList["next"][number];

/** How the tab reads the list, stops a run and opens a stream, Dev flow's
 * API in the page and a test's own in a test. */
export type RunningApi = {
	loadRunning: () => Promise<RunningList>;
	stopRun: (projectId: string, runId: string) => Promise<void>;
	/** "Run now anyway" on a card of the queue: its feature, or itself. */
	runNow: RunNowApi["runNow"];
	openEvents: (url: string) => EventStream;
	/** "Close it" on the copy's row: closes the owner's copy of a feature. */
	closeCopy: () => Promise<void>;
};

export const RUNNING = ["devflow", "running"] as const;

/** The list's stream. */
export const RUNNING_EVENTS = "/devflow/api/running/events";

/** A run's log's stream. */
export function logEvents(projectId: string, runId: string): string {
	return `/devflow/api/projects/${encodeURIComponent(projectId)}/runs/${encodeURIComponent(runId)}/log/events`;
}

/** The most lines a panel keeps, the last ones. */
export const MOST_LINES = 200;

/** How often the list is read while the tab is not open, for its count. */
const EVERY = 60_000;

/** The list, read as the page loads, every minute while the page is
 * visible, and when the window regains focus; while the tab is open, its
 * stream keeps it current. */
export function useRunning(load: RunningApi["loadRunning"]) {
	return useQuery({
		queryKey: RUNNING,
		queryFn: load,
		refetchInterval: EVERY,
		refetchIntervalInBackground: false,
		refetchOnWindowFocus: true,
	});
}

export type RunningProps = RunningApi & {
	list: RunningList | undefined;
	failed: boolean;
	/** The time, in milliseconds since the epoch, a run's time is counted
	 * to. */
	now: () => number;
	/** Whether everything is paused, undefined before the page knows. */
	paused?: boolean;
	/** Pauses everything, or continues it. */
	pauseAll?: (paused: boolean) => Promise<void>;
	/** Which logs are open, kept by the frame while the page is open. */
	logs: OpenLogs;
};

/** The tab: its stream open while it shows, the switch in its header, and a
 * panel per run. */
export function Running({
	list,
	failed,
	now,
	stopRun,
	runNow,
	openEvents,
	closeCopy,
	paused,
	pauseAll,
	logs,
}: RunningProps) {
	const queries = useQueryClient();
	useListStream(openEvents, queries);
	const at = useTicking(now);
	// Last on the page, under what comes next.
	const pause =
		paused === undefined || pauseAll === undefined ? null : (
			<PauseSwitch paused={paused} pauseAll={pauseAll} />
		);

	if (!list) {
		return (
			<div className={styles.running}>
				{failed ? (
					<EmptyState
						title="Running now could not be read"
						detail="Dev flow did not answer. The page asks again by itself."
					/>
				) : null}
				{pause}
			</div>
		);
	}

	return (
		<div className={styles.running}>
			{list.copy ? (
				<CopyRow
					copy={list.copy}
					closeCopy={closeCopy}
					closed={() => queries.invalidateQueries({ queryKey: RUNNING })}
				/>
			) : null}
			{list.runs.length === 0 ? (
				<EmptyState
					title="Nothing is running"
					detail="Your workers are waiting for work."
				/>
			) : (
				<ul className={styles.panels} aria-label="Runs under way">
					{list.runs.map((run) => (
						<li key={run.run_id} className={styles.item}>
							<RunPanel
								run={run}
								at={at}
								logOpen={logs.open.has(run.run_id)}
								showLog={(open) => logs.show(run.run_id, open)}
								stopRun={stopRun}
								openEvents={openEvents}
								stopped={() => queries.invalidateQueries({ queryKey: RUNNING })}
							/>
						</li>
					))}
				</ul>
			)}
			<NextUp
				cards={list.next}
				more={list.next_more}
				runNow={runNow}
				ran={() => queries.invalidateQueries({ queryKey: RUNNING })}
			/>
			{pause}
		</div>
	);
}

/** "Pause everything", last on the page: a switch that pauses every project
 * of the owner, or continues them, with its line of explanation. While it is
 * on, the strip under the page's heading says so on every page. */
function PauseSwitch({
	paused,
	pauseAll,
}: {
	paused: boolean;
	pauseAll: (paused: boolean) => Promise<void>;
}) {
	const toast = useToast();
	const [busy, setBusy] = useState(false);
	return (
		<div className={styles.pause}>
			<Switch
				className={styles.pauseAll}
				label="Pause everything"
				help="Nothing new starts in any project; runs under way finish."
				checked={paused}
				disabled={busy}
				onChange={async (event) => {
					const value = event.currentTarget.checked;
					setBusy(true);
					try {
						await pauseAll(value);
					} catch (error) {
						toast.error(
							`Could not ${value ? "pause" : "continue"} everything: ${describe(error)}`,
						);
					} finally {
						setBusy(false);
					}
				}}
			/>
		</div>
	);
}

/** "Next up": the cards that come next, in the order work starts, in a card
 * of its own under the panels. On a wide screen a table, its card, project,
 * state and why it is not running; on a phone a list, each row its card with
 * its project and state on a line under it and then its reason. */
export function NextUp({
	cards,
	more,
	runNow,
	ran,
}: {
	cards: NextCard[];
	more: number;
	runNow: RunNowApi["runNow"];
	/** Reads the list again once a card runs now. */
	ran: () => Promise<unknown>;
}) {
	const label = useId();
	const columns = nextColumns({ runNow, ran });
	return (
		<article className={styles.next} aria-labelledby={label}>
			<h2 id={label} className={styles.nextLabel}>
				Next up
				{cards.length === 0 ? null : (
					<>
						{" "}
						<span className={styles.count}>{cards.length + more}</span>
					</>
				)}
			</h2>
			{cards.length === 0 ? (
				<p className={styles.nothing}>Nothing waits to run.</p>
			) : (
				<>
					<Table
						label="Next up"
						columns={columns}
						rows={cards}
						rowKey={(card) => `${card.project_id}/${card.number}`}
						className={styles.nextTable}
					/>
					{more > 0 ? (
						<p className={styles.more}>{`and ${more} more`}</p>
					) : null}
				</>
			)}
		</article>
	);
}

/** What a row of "Next up" can do: run its card, or its card's feature, now
 * anyway, and read the list again after. */
type NextActs = { runNow: RunNowApi["runNow"]; ran: () => Promise<unknown> };

/** The columns of "Next up": the card, which alone shows on a phone and then
 * holds the rest under its title; its project and, in words, what it waits
 * for, priority 3, on a wide screen. */
const nextColumns = (acts: NextActs): TableColumn<NextCard>[] => [
	{
		key: "card",
		header: "Card",
		cell: (card) => (
			<div className={styles.cardCell}>
				<PageLink
					className={styles.cellTitle}
					href={cardPath(card.project_id, card.number)}
				>
					<span className={styles.number}>#{card.number}</span> {card.title}
				</PageLink>
				<div className={styles.phoneOnly}>
					<span className={styles.cardMeta}>{card.project_name}</span>
					<Reason card={card} acts={acts} />
				</div>
			</div>
		),
	},
	{
		key: "project",
		header: "Project",
		priority: 3,
		cell: (card) => card.project_name,
	},
	{
		key: "why",
		header: "What it waits for",
		priority: 3,
		cell: (card) => <Reason card={card} acts={acts} />,
	},
];

/** Where a card's reason is acted on, or null where it has no place: the
 * card it waits for, "Needs you", its project's page, the Projects
 * tab, whose Connections hold the Claude login, its project's schedules,
 * the card "When it runs" on its settings page, or its daily budget or what
 * it runs on, the card "Usage" there. */
export function reasonPath(card: NextCard): string | null {
	switch (card.link) {
		case "card":
			return card.link_card === null
				? null
				: cardPath(card.project_id, card.link_card);
		case "waiting_for_you":
			return sectionPath("waiting");
		case "project_page":
			return projectPath(card.project_id);
		case "settings":
			return sectionPath("projects");
		case "schedules":
			return schedulesPath(card.project_id);
		case "budget":
		case "runs_on":
			return budgetPath(card.project_id);
		default:
			return null;
	}
}

function sectionPath(key: string): string {
	const section = SECTIONS.find((each) => each.key === key);
	if (!section) throw new Error(`no section ${key}`);
	return section.path;
}

/** Why a card is not running yet, the rule's own sentence, linked to where it
 * is acted on; outside its schedule, the sentence said, "Run now anyway" for
 * its feature or itself, and "Edit schedules" the link, since the sentence is
 * when, not what to do; its daily budget reached, the sentence said and
 * "Raise the budget" the link, for the same reason; at the usage limit or the
 * daily cap on the API key, the sentence said and "Change how it runs" the
 * link; for a card that runs as
 * soon as a worker asks, so it says. */
function Reason({ card, acts }: { card: NextCard; acts: NextActs }) {
	if (card.reason === null)
		return <span className={styles.starts}>Next to start</span>;
	const href = reasonPath(card);
	if (card.link === "schedules" && href !== null)
		return (
			<span className={styles.reason}>
				{card.reason}{" "}
				{card.run_now ? <RunNowButton card={card} acts={acts} /> : null}{" "}
				<PageLink className={styles.reasonLink} href={href}>
					Edit schedules
				</PageLink>
			</span>
		);
	if (card.link === "runs_on" && href !== null)
		return (
			<span className={styles.reason}>
				{card.reason}{" "}
				<PageLink className={styles.reasonLink} href={href}>
					{CHANGE_HOW_IT_RUNS}
				</PageLink>
			</span>
		);
	if (card.link === "budget" && href !== null)
		return (
			<span className={styles.reason}>
				{card.reason}{" "}
				<PageLink className={styles.reasonLink} href={href}>
					{RAISE_THE_BUDGET}
				</PageLink>
			</span>
		);
	return href === null ? (
		<span className={styles.reason}>{card.reason}</span>
	) : (
		<PageLink className={styles.reasonLink} href={href}>
			{card.reason}
		</PageLink>
	);
}

/** "Run now anyway" on a row outside its schedule: its feature for a card of
 * one, itself for a card on its own; then the list is read again. */
function RunNowButton({ card, acts }: { card: NextCard; acts: NextActs }) {
	const toast = useToast();
	const [pressed, setPressed] = useState(false);
	const [kind, number] =
		card.feature === null
			? (["cards", card.number] as const)
			: (["features", card.feature] as const);

	async function press() {
		setPressed(true);
		try {
			await acts.runNow(card.project_id, kind, number);
			toast.success(runningOutside(number));
		} catch (error) {
			toast.error(`Could not run #${number} now: ${describe(error)}`);
		} finally {
			setPressed(false);
		}
		await acts.ran();
	}

	return (
		<Button
			kind="secondary"
			className={styles.runNow}
			disabled={pressed}
			onClick={press}
		>
			{RUN_NOW}
		</Button>
	);
}

/** Keeps the list current from its stream while the tab shows: each running
 * event replaces it, and a read of it under way, which started before the
 * event, is cancelled so its older answer is never shown. A stream closed for good, a 401 among the reasons, has
 * the list read once through the client, which refreshes the session, and is
 * opened again a moment later. */
function useListStream(open: RunningApi["openEvents"], queries: QueryClient) {
	useEffect(() => {
		let stream: EventStream | null = null;
		let again: number | undefined;
		let gone = false;
		let writes = Promise.resolve();
		const connect = () => {
			const opened = open(RUNNING_EVENTS);
			stream = opened;
			opened.addEventListener("running", (event) => {
				const sent = dataOf<RunningList>(event);
				// A read under way is older than the event, so it is cancelled
				// and the list written once it has ended, each after the one
				// sent before it.
				writes = writes
					.then(() => queries.cancelQueries({ queryKey: RUNNING }))
					.then(() => {
						queries.setQueryData(RUNNING, sent);
					});
			});
			opened.addEventListener("error", () => {
				if (gone || opened.readyState !== CLOSED) return;
				void queries.invalidateQueries({ queryKey: RUNNING }).finally(() => {
					if (!gone) again = window.setTimeout(connect, AGAIN);
				});
			});
		};
		connect();
		return () => {
			gone = true;
			window.clearTimeout(again);
			stream?.close();
		};
	}, [open, queries]);
}

/** `now()`, read again each second, so a run's time ticks, here and on a
 * project's running check. */
export function useTicking(now: () => number): number {
	const [at, setAt] = useState(now);
	useEffect(() => {
		const tick = window.setInterval(() => setAt(now()), 1000);
		return () => window.clearInterval(tick);
	}, [now]);
	return at;
}

/** What a run is about: its card's or its feature's number and title, or
 * what a setup's run and a check are. */
export function subjectOf(run: RunningRun): string {
	const number = run.card_number ?? run.feature_number;
	if (number !== null)
		return run.title ? `#${number} ${run.title}` : `#${number}`;
	return run.kind === "check" ? "Checking the recipe" : "Setting up";
}

/** What is done to a run's card, in words: "Reading", "Building",
 * "Checking" once its check runs, "Reviewing", "Fixing" or "Joining
 * changes". A fix's round is under "Technical details". */
export function stateOf(run: RunningRun): string {
	if (run.state === "checking") return "Checking";
	switch (run.kind) {
		case "build":
		case "setup":
			return "Building";
		case "fix":
		case "feature_fix":
			return "Fixing";
		case "review":
		case "feature_review":
		case "setup_review":
			return "Reviewing";
		case "conflict":
			return "Joining changes";
		case "read":
			return "Reading";
		case "check":
			return "Checking";
		default:
			return "Running";
	}
}

/** How long, "14 min 5 s", from milliseconds. */
export function elapsed(ms: number): string {
	const total = Math.max(0, Math.floor(ms / 1000));
	const hours = Math.floor(total / 3600);
	const minutes = Math.floor((total % 3600) / 60);
	const seconds = total % 60;
	if (hours > 0) return `${hours} h ${minutes} min ${seconds} s`;
	if (minutes > 0) return `${minutes} min ${seconds} s`;
	return `${seconds} s`;
}

/** Which runs' logs are open, by run, remembered while the page is open, so
 * a log opened stays open when the owner comes back to Running now from
 * another page of Dev flow. The frame holds it, since it outlives the page. */
export type OpenLogs = {
	open: ReadonlySet<string>;
	show: (runId: string, open: boolean) => void;
};

export function useOpenLogs(): OpenLogs {
	const [open, setOpen] = useState<ReadonlySet<string>>(() => new Set());
	return {
		open,
		show: (runId, shown) =>
			setOpen((was) => {
				const next = new Set(was);
				if (shown) next.add(runId);
				else next.delete(runId);
				return next;
			}),
	};
}

type RunPanelProps = Pick<RunningApi, "stopRun" | "openEvents"> & {
	run: RunningRun;
	at: number;
	/** Whether its log is open, and how it is opened and closed. */
	logOpen: boolean;
	showLog: (open: boolean) => void;
	/** Called once a stop was asked for, so the list is read again. */
	stopped: () => unknown;
};

/** One run, as a card: its title, under it the project and the feature, what
 * is done to it and for how long. Then its log, folded, and "Technical
 * details" beside it, the worker, the model and the tokens; and the way to
 * its card and to stop it. The log's stream is open only while the log is. */
function RunPanel({
	run,
	at,
	logOpen,
	showLog,
	stopRun,
	openEvents,
	stopped,
}: RunPanelProps) {
	const id = useId();
	const logId = useId();
	const detailsId = useId();
	const toast = useToast();
	const [asking, setAsking] = useState(false);
	const [asked, setAsked] = useState(false);
	const [details, setDetails] = useState(false);
	const subject = subjectOf(run);
	const stopping = run.stopping || asked;
	const number = run.card_number ?? run.feature_number;
	const href =
		run.card_number !== null
			? cardPath(run.project_id, run.card_number)
			: run.feature_number !== null
				? featurePath(run.project_id, run.feature_number)
				: null;
	const where =
		run.feature_title === null
			? run.project_name
			: `${run.project_name} · ${run.feature_title}`;

	async function stop() {
		try {
			await stopRun(run.project_id, run.run_id);
			setAsked(true);
			setAsking(false);
			await stopped();
		} catch (error) {
			setAsking(false);
			toast.error(`Could not stop ${subject}: ${describe(error)}`);
		}
	}

	return (
		<article className={styles.panel} aria-labelledby={id}>
			<div className={styles.heading}>
				<h2 id={id} className={styles.title}>
					{number === null ? (
						subject
					) : (
						<>
							<span className={styles.number}>#{number}</span>
							{run.title ? ` ${run.title}` : null}
						</>
					)}
				</h2>
				<p className={styles.where}>{where}</p>
			</div>
			<p className={styles.doing}>
				<Status tone="running" className={styles.state}>
					{stopping ? "Stopping…" : stateOf(run)}
				</Status>
				<span className={styles.time}>
					for {elapsed(at - Date.parse(run.started_at))}
				</span>
			</p>
			<div className={styles.folds}>
				<Fold open={logOpen} controls={logId} onToggle={showLog}>
					{logOpen ? "Hide the log" : "Show the log"}
				</Fold>
				<Fold open={details} controls={detailsId} onToggle={setDetails}>
					Technical details
				</Fold>
			</div>
			{details ? (
				<dl id={detailsId} className={styles.details}>
					<div className={styles.fact}>
						<dt>Worker</dt>
						<dd>
							{run.worker_name}{" "}
							<span className={styles.quiet}>{run.worker_id}</span>
						</dd>
					</div>
					<div className={styles.fact}>
						<dt>Model</dt>
						<dd>{run.model ?? "None"}</dd>
					</div>
					{run.fix_round === null ? null : (
						<div className={styles.fact}>
							<dt>Fix round</dt>
							<dd>{run.fix_round}</dd>
						</div>
					)}
					<div className={styles.fact}>
						<dt>Tokens</dt>
						<dd>{amount(run.tokens)}</dd>
					</div>
					<div className={styles.fact}>
						<dt>Cache reads</dt>
						<dd>{amount(run.cache_reads)}</dd>
					</div>
				</dl>
			) : null}
			{logOpen ? (
				<RunLog
					key={run.run_id}
					id={logId}
					projectId={run.project_id}
					runId={run.run_id}
					label={`Log of ${number === null ? subject.toLowerCase() : `#${number}`}`}
					openEvents={openEvents}
				/>
			) : null}
			<div className={styles.actions}>
				{href === null ? null : (
					<a
						className={styles.open}
						href={href}
						onClick={(event: MouseEvent<HTMLAnchorElement>) => {
							if (plainClick(event)) {
								event.preventDefault();
								navigate(href);
							}
						}}
					>
						{run.card_number === null ? "Open the feature" : "Open the card"}
					</a>
				)}
				{stopping ? null : (
					<Button kind="secondary" onClick={() => setAsking(true)}>
						Stop now
					</Button>
				)}
			</div>
			<Dialog
				open={asking}
				title="Stop this run?"
				confirmLabel="Stop now"
				onConfirm={stop}
				onCancel={() => setAsking(false)}
			>
				What it did is kept on its branch, and it waits for you.
			</Dialog>
		</article>
	);
}

/** A fold of a panel: a button with a chevron that opens what it controls,
 * which is drawn under the folds only while it is open. */
function Fold({
	open,
	controls,
	onToggle,
	children,
}: {
	open: boolean;
	controls: string;
	onToggle: (open: boolean) => void;
	children: ReactNode;
}) {
	return (
		<button
			type="button"
			className={styles.fold}
			aria-expanded={open}
			aria-controls={open ? controls : undefined}
			onClick={() => onToggle(!open)}
		>
			<svg
				className={styles.chevron}
				data-open={open}
				viewBox="0 0 24 24"
				width="16"
				height="16"
				aria-hidden="true"
			>
				<path d="m9 18 6-6-6-6" />
			</svg>
			{children}
		</button>
	);
}

type RunLogProps = Pick<RunningApi, "openEvents"> & {
	id: string;
	projectId: string;
	runId: string;
	label: string;
};

/** The run's log, the last lines as they arrive, kept scrolled to the end
 * unless the owner has scrolled up, with "Jump to latest" then. A line the
 * panel already has, after the stream opened again, is shown once. */
function RunLog({ id, projectId, runId, label, openEvents }: RunLogProps) {
	const [lines, setLines] = useState<LogLine[]>([]);
	const [following, setFollowing] = useState(true);
	const scroller = useRef<HTMLDivElement>(null);

	useEffect(() => {
		let stream: EventStream | null = null;
		let again: number | undefined;
		let gone = false;
		let ended = false;
		const connect = () => {
			const opened = openEvents(logEvents(projectId, runId));
			stream = opened;
			opened.addEventListener("line", (event) => {
				const line = dataOf<LogLine>(event);
				setLines((kept) => {
					const last = kept[kept.length - 1];
					if (last && line.seq <= last.seq) return kept;
					return [...kept, line].slice(-MOST_LINES);
				});
			});
			opened.addEventListener("end", () => {
				ended = true;
				opened.close();
			});
			opened.addEventListener("error", () => {
				if (gone || ended || opened.readyState !== CLOSED) return;
				again = window.setTimeout(connect, AGAIN);
			});
		};
		connect();
		return () => {
			gone = true;
			window.clearTimeout(again);
			stream?.close();
		};
	}, [openEvents, projectId, runId]);

	// Kept at the end as lines arrive, unless the owner has scrolled up.
	// biome-ignore lint/correctness/useExhaustiveDependencies: runs for each new line.
	useLayoutEffect(() => {
		const box = scroller.current;
		if (box && following) box.scrollTop = box.scrollHeight;
	}, [lines, following]);

	return (
		<div id={id} className={logStyles.logFrame}>
			<div
				ref={scroller}
				className={logStyles.log}
				role="log"
				aria-label={label}
				// Scrollable, so reachable from the keyboard.
				// biome-ignore lint/a11y/noNoninteractiveTabindex: a region that scrolls must take focus.
				tabIndex={0}
				onScroll={(event) => {
					const box = event.currentTarget;
					setFollowing(box.scrollHeight - box.scrollTop - box.clientHeight < 8);
				}}
			>
				{lines.length === 0 ? (
					<p className={logStyles.empty}>No line yet.</p>
				) : (
					<LogLines lines={lines} />
				)}
			</div>
			{following ? null : (
				<Button
					kind="secondary"
					className={logStyles.jump}
					onClick={() => {
						const box = scroller.current;
						if (box) box.scrollTop = box.scrollHeight;
						setFollowing(true);
					}}
				>
					Jump to latest
				</Button>
			)}
		</div>
	);
}

/** The owner's copy of a feature, a row of its own above the runs and
 * counted in no busy worker: "You are trying <feature>", its project and
 * where it is in words, "Open <feature>" in a new tab once it is up at an
 * address of his Tailscale network, its feature's page, and "Close it". */
function CopyRow({
	copy,
	closeCopy,
	closed,
}: {
	copy: RunningCopy;
	closeCopy: () => Promise<void>;
	closed: () => Promise<unknown>;
}) {
	const id = useId();
	const toast = useToast();
	const [closing, setClosing] = useState(false);
	const { word, tone } =
		TRY_WORDS[tryState({ ...copy, waits_for_place: false })];
	const page = featurePath(copy.project_id, copy.feature);
	const address = copy.state === "up" ? copy.address : null;

	async function close() {
		setClosing(true);
		try {
			await closeCopy();
			toast.success(`Closed ${copy.feature_title}`);
			await closed();
		} catch (error) {
			toast.error(`Could not close ${copy.feature_title}: ${describe(error)}`);
		} finally {
			setClosing(false);
		}
	}

	return (
		<article className={styles.panel} aria-labelledby={id}>
			<div className={styles.heading}>
				<h2 id={id} className={styles.title}>
					You are trying {copy.feature_title}
				</h2>
				<p className={styles.where}>{copy.project}</p>
			</div>
			<p className={styles.doing}>
				<Status tone={tone} className={styles.state}>
					{copy.state === "waiting" ? "Waiting" : word}
				</Status>
			</p>
			<div className={styles.actions}>
				{address !== null && ours(address) ? (
					<a
						className={styles.open}
						href={address}
						target="_blank"
						rel="noreferrer"
					>
						Open {copy.feature_title}
					</a>
				) : null}
				<a
					className={styles.open}
					href={page}
					onClick={(event: MouseEvent<HTMLAnchorElement>) => {
						if (plainClick(event)) {
							event.preventDefault();
							navigate(page);
						}
					}}
				>
					Open the feature
				</a>
				<Button
					kind="secondary"
					busy={closing}
					busyLabel="Closing…"
					onClick={close}
				>
					Close it
				</Button>
			</div>
		</article>
	);
}
