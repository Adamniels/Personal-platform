// The "Needs you" tab: one list of what waits for the owner across his projects, read from
// GET /devflow/api/waiting, the stored picture Dev flow keeps, never from the code host. Grouped by
// kind, each item a card with what he needs to judge it. Every text in an item came from the code
// host and is shown as text. See "The pages" and "What waits" in devflow/README.md.
import { Button, EmptyState, Status } from "@platform/ui";
import { useQuery } from "@tanstack/react-query";
import {
	Fragment,
	type MouseEvent,
	type ReactNode,
	useId,
	useState,
} from "react";
import { type Acting, useActing } from "./acting";
import type { ActionsApi, LinkState } from "./actions";
import { navigate, plainClick, useSearch } from "./address";
import type { GetAnswer } from "./api/client";
import type { components } from "./api/schema";
import { BudgetReached, budgetTitle, usedOf } from "./budget";
import { asked, headingOf } from "./decision";
import { DecisionIssue } from "./decision-issue";
import { Inline } from "./format";
import { FeatureDecision, Step } from "./needs-you-item";
import { QuestionCard } from "./question-card";
import { RefusedCard } from "./refused-card";
import {
	setupFailedTitle,
	setupRunTitle,
	WaitingSetup,
	WaitingSetupRun,
} from "./setup";
import { StoppedProject, stoppedTitle } from "./stopped";
import { FailingProject, StoppedCard, StoppedFeature } from "./stopped-card";
import styles from "./waiting.module.css";
import { WaitingCard } from "./waiting-card";
import { WaitingFeature } from "./waiting-feature";

export type WaitingList = GetAnswer<"/waiting">;
export type OwnItem = WaitingList["own_items"][number];
/** A project stopped because something landed that Dev flow did not put
 * there, one kind of own item. */
export type StoppedProjectItem =
	components["schemas"]["OwnItemProjectStoppedItem"];
/** A project whose runs reached its daily budget, the other. */
export type BudgetReachedItem =
	components["schemas"]["OwnItemBudgetReachedItem"];
export type CardItem = WaitingList["cards"][number];
export type StoppedCardItem = WaitingList["stopped_cards"][number];
export type StoppedFeatureItem = WaitingList["stopped_features"][number];
export type RefusedCardItem = WaitingList["refused_cards"][number];
export type QuestionCardItem = WaitingList["question_cards"][number];
export type FailingProjectItem = WaitingList["failing_projects"][number];
export type FeatureDecisionItem = WaitingList["feature_decisions"][number];
export type StepItem = WaitingList["steps"][number];
export type LaterItem = WaitingList["later"][number];
type Decision = CardItem["decisions"][number];
type Freshness = WaitingList["projects"][number];

/** How the tab reads the list and asks for a project to be read again,
 * Dev flow's API in the page and a test's own in a test. */
export type WaitingApi = {
	loadWaiting: () => Promise<WaitingList>;
	refresh: (projectId: string) => Promise<void>;
};

export const WAITING = ["devflow", "waiting"] as const;

/** How often the list is read again while the tab is visible. */
const EVERY = 60_000;

/** The list, read as the page loads, every minute while the page is visible,
 * and when the window regains focus. */
export function useWaiting(load: WaitingApi["loadWaiting"]) {
	return useQuery({
		queryKey: WAITING,
		queryFn: load,
		refetchInterval: EVERY,
		refetchIntervalInBackground: false,
		refetchOnWindowFocus: true,
	});
}

/** The one word on the right of a row, what the owner does with it. */
export type Word = "Decide" | "Merge" | "Do" | "Answer" | "Stopped" | "Look";

/** One item that needs the owner, of any kind: its key in the address, its
 * row in the list, and its detail. */
type Entry = {
	/** Names exactly this item, one pattern per kind; see "The pages" in
	 * devflow/README.md. */
	key: string;
	title: string;
	/** What it is and where, the line under its title. */
	what: string;
	word: Word;
	/** Where its kind comes in the list, see ORDER. */
	rank: number;
	/** When it came to need the owner, which orders it within its kind,
	 * oldest first; null for one whose time the list does not give. */
	at: string | null;
	/** The item, rendered by the component its kind already has. */
	detail: (act: Act) => ReactNode;
};

/** What an item's actions need from the tab. */
type Act = {
	link: LinkState;
	api: ActionsApi;
	reload: () => Promise<unknown>;
	/** Merges and sends back, keeping what is under way by the list, since
	 * an item goes from it when its action succeeds. */
	acting: Acting<WaitingList>;
};

const plural = (count: number, word: string) =>
	`${count} ${word}${count === 1 ? "" : "s"}`;

/** The kinds in the order the list shows them: features and cards to merge,
 * questions, decisions, steps, stopped and refused, setup, then decisions of
 * cards on their own to look at. */
const ORDER = {
	merge: 0,
	questions: 1,
	decisions: 2,
	steps: 3,
	stopped: 4,
	setup: 5,
	look: 6,
} as const;

const time = (at: string | null) =>
	at === null ? Number.POSITIVE_INFINITY : Date.parse(at);

/** Every item of the list, one row each, in ORDER, oldest first within each
 * kind; items of the same time keep the order the list gives them. */
export function entries(list: WaitingList): Entry[] {
	const all: Entry[] = [
		...list.cards.map(
			(card): Entry => ({
				key: `card/${card.project_id}/${card.number}`,
				title: card.title,
				what: `${card.project_name} · Pull request #${card.pull_request_number}${
					card.decisions.length > 0
						? `, ${plural(card.decisions.length, "decision")}`
						: ""
				}`,
				word: card.can_merge ? "Merge" : "Look",
				rank: ORDER.merge,
				at: card.changed_at,
				detail: (act) => (
					<WaitingCard
						card={card}
						primary
						link={act.link}
						api={act.api}
						acting={act.acting}
					/>
				),
			}),
		),
		...list.features.map(
			(feature): Entry => ({
				key: `feature/${feature.project_id}/${feature.number}`,
				title: feature.title,
				what: `${feature.project_name} · ${
					feature.state === "ready"
						? "Feature ready to merge"
						: (feature.reason ?? "Feature waits for you")
				}`,
				word: feature.merge === null ? "Look" : "Merge",
				rank: ORDER.merge,
				at: feature.changed_at,
				detail: (act) => (
					<WaitingFeature
						feature={feature}
						link={act.link}
						api={act.api}
						reload={act.reload}
						acting={act.acting}
					/>
				),
			}),
		),
		...list.question_cards.map(
			(card): Entry => ({
				key: `questions/${card.project_id}/${card.number}`,
				title: card.title,
				what: `${card.project_name} · ${plural(card.questions.length, "question")} before it starts`,
				word: "Answer",
				rank: ORDER.questions,
				at: card.read_at,
				detail: (act) => (
					<QuestionCard
						card={card}
						link={act.link}
						api={act.api}
						reload={act.reload}
						linkable={linkable}
					/>
				),
			}),
		),
		...list.feature_decisions.map(
			(decision): Entry => ({
				key: `decide/${decision.project_id}/${decision.run_id}/${decision.position}`,
				title: headingOf(decision),
				what: `Decision · ${decision.feature_title}`,
				word: "Decide",
				rank: ORDER.decisions,
				at: decision.at,
				detail: () => <FeatureDecision decision={decision} />,
			}),
		),
		...list.steps.map(
			(step): Entry => ({
				key: `step/${step.project_id}/${step.number}`,
				title: step.title,
				what: `Your step · ${step.project_name}`,
				word: "Do",
				rank: ORDER.steps,
				at: null,
				detail: () => <Step step={step} />,
			}),
		),
		...list.own_items
			.filter(
				(each): each is StoppedProjectItem => each.kind === "project_stopped",
			)
			.map(
				(stop): Entry => ({
					key: `stopped/${stop.project_id}`,
					title: stoppedTitle(stop.branch),
					what: `${stop.project_name} · Something landed on ${stop.branch}`,
					word: "Stopped",
					rank: ORDER.stopped,
					at: stop.stopped_at,
					detail: (act) => (
						<StoppedProject
							stop={stop}
							api={act.api}
							reload={act.reload}
							linkable={linkable}
						/>
					),
				}),
			),
		...list.failing_projects.map(
			(project): Entry => ({
				key: `failing/${project.project_id}`,
				title: project.message,
				what: `${project.project_name} · Cannot run its cards`,
				word: "Stopped",
				rank: ORDER.stopped,
				at: project.since,
				detail: () => <FailingProject project={project} />,
			}),
		),
		...list.own_items
			.filter(
				(each): each is BudgetReachedItem => each.kind === "budget_reached",
			)
			.map(
				(item): Entry => ({
					key: `budget/${item.project_id}`,
					title: budgetTitle(item),
					what: `${item.project_name} · ${usedOf(item)}`,
					// Nothing failed: it waits for midnight, or for him to raise it.
					word: "Look",
					rank: ORDER.stopped,
					at: null,
					detail: () => <BudgetReached item={item} />,
				}),
			),
		...list.stopped_cards.map(
			(card): Entry => ({
				key: `card/${card.project_id}/${card.number}`,
				title: card.title,
				what: `${card.project_name} · ${card.stopped_by_owner ? "Stopped by you" : `Card #${card.number} stopped`}`,
				word: "Stopped",
				rank: ORDER.stopped,
				at: card.stopped_at,
				detail: (act) => (
					<StoppedCard
						card={card}
						link={act.link}
						api={act.api}
						reload={act.reload}
						linkable={linkable}
						acting={act.acting}
					/>
				),
			}),
		),
		...list.stopped_features.map(
			(feature): Entry => ({
				key: `stopped-feature/${feature.project_id}/${feature.number}`,
				title: feature.title,
				what: `${feature.project_name} · Feature stopped by you`,
				word: "Stopped",
				rank: ORDER.stopped,
				at: feature.stopped_at,
				detail: (act) => (
					<StoppedFeature
						feature={feature}
						run={act.api.runFeatureAgain}
						reload={act.reload}
						linkable={linkable}
					/>
				),
			}),
		),
		...list.refused_cards.map(
			(card): Entry => ({
				key: `refused/${card.project_id}/${card.number}`,
				title: card.title,
				what: `${card.project_name} · Too thin to build`,
				word: "Look",
				rank: ORDER.stopped,
				at: card.refused_at,
				detail: () => <RefusedCard card={card} linkable={linkable} />,
			}),
		),
		...list.setup_runs.map(
			(project): Entry => ({
				key: `setup-run/${project.project_id}`,
				title: setupRunTitle(project),
				what: `${project.project_name} · ${project.state === "stopped" ? "Setup stopped" : "Setup waits for you"}`,
				word: project.state === "stopped" ? "Stopped" : "Look",
				rank: ORDER.setup,
				at: project.changed_at,
				detail: () => <WaitingSetupRun project={project} />,
			}),
		),
		...list.setup_projects.map(
			(project): Entry => ({
				key: `setup-check/${project.project_id}`,
				title: setupFailedTitle(project),
				what: `${project.project_name} · Setup check failed`,
				word: "Look",
				rank: ORDER.setup,
				at: project.checked_at,
				detail: () => <WaitingSetup project={project} />,
			}),
		),
		...list.decisions.map(
			(decision): Entry => ({
				key: `decision/${decision.id}`,
				title: headingOf(decision),
				what: `${decision.project_name} · Decision of #${decision.card_number}, merged in #${decision.pull_request_number}`,
				word: "Look",
				rank: ORDER.look,
				at: decision.opened_at,
				detail: () => <DecisionIssue decision={decision} />,
			}),
		),
	];
	return all
		.map((entry, index) => ({ entry, index }))
		.sort(
			(one, other) =>
				one.entry.rank - other.entry.rank ||
				time(one.entry.at) - time(other.entry.at) ||
				one.index - other.index,
		)
		.map(({ entry }) => entry);
}

const fullName = (project: { owner: string; name: string }) =>
	`${project.owner}/${project.name}`;

export const NOT_READ = "What waits for you could not be read. Try again.";
export const RELINK =
	"Your GitHub link has expired. You can read, but not merge or comment.";
const PROJECTS = "/devflow/projects";

export type WaitingProps = {
	/** The answer, undefined before it arrives or when it cannot be read. */
	list: WaitingList | undefined;
	/** Whether reading it failed, with nothing read before. */
	failed: boolean;
	/** Asks for one project to be read now. */
	refresh: WaitingApi["refresh"];
	/** Reads the list again. */
	reload: () => Promise<unknown>;
	/** The time, in milliseconds since the epoch. */
	now: () => number;
	/** The caller's GitHub link, which merging and commenting need. */
	link: LinkState;
	/** Merges an item and sends one back. */
	actions: ActionsApi;
};

/** The page: the expired link at the top, the age of the picture with
 * Refresh, and the one list of what needs the owner, or the empty state that
 * says why there is nothing; then what comes later, apart and counted
 * nowhere. Nothing before the answer. */
export function Waiting({
	list,
	failed,
	refresh,
	reload,
	now,
	link,
	actions,
}: WaitingProps) {
	// What each merge and send back has under way, kept here, by the list,
	// and followed until a read of the list shows it; see src/acting.tsx.
	const acting = useActing(list, reload);
	if (list === undefined) {
		return failed ? (
			<p className={styles.error} role="alert">
				{NOT_READ}
			</p>
		) : null;
	}

	const waiting = entries(list);

	return (
		<div className={styles.list}>
			{list.needs_relink ? <Relink /> : null}
			{list.projects.length === 0 ? (
				<EmptyState
					title="Nothing needs you"
					detail="Connect a repository under Projects to see what needs you."
				/>
			) : (
				<>
					<Age
						projects={list.projects}
						now={now()}
						refresh={async () => {
							await Promise.allSettled(
								list.projects.map((project) => refresh(project.id)),
							);
							await reload();
						}}
					/>
					{waiting.length === 0 ? (
						<EmptyState
							title="Nothing needs you"
							detail="Your agents have nothing for you to decide."
						/>
					) : (
						<Inbox
							entries={waiting}
							act={{ link, api: actions, reload, acting }}
						/>
					)}
					<Later later={list.later} />
				</>
			)}
		</div>
	);
}

/** The owner's link has expired: what he can still do, and where to link it
 * again. */
function Relink() {
	const go = (event: MouseEvent<HTMLAnchorElement>) => {
		event.preventDefault();
		navigate(PROJECTS);
	};
	return (
		<p className={styles.attention}>
			{RELINK}{" "}
			<a className={styles.link} href={PROJECTS} onClick={go}>
				Go to Projects
			</a>
		</p>
	);
}

/** How old the picture is: a line for each project that is stale or
 * failing, in the attention style, or one muted line from the oldest read
 * when every project is fine; and Refresh beside it. */
function Age({
	projects,
	now,
	refresh,
}: {
	projects: Freshness[];
	now: number;
	refresh: () => Promise<void>;
}) {
	const [refreshing, setRefreshing] = useState(false);
	const lines = projects.flatMap((project) => [
		...(project.stale ? [staleLine(project, now)] : []),
		...(project.failing
			? [
					`${fullName(project)}: GitHub could not be read, showing what was last seen`,
				]
			: []),
	]);
	const oldest = Math.min(
		...projects.map((project) => Date.parse(project.last_success_at ?? "")),
	);

	return (
		<div className={styles.age}>
			{lines.length > 0 ? (
				<div className={`${styles.attention} ${styles.lines}`}>
					{lines.map((line) => (
						<p key={line} className={styles.line}>
							{line}
						</p>
					))}
				</div>
			) : Number.isNaN(oldest) ? null : (
				<p className={styles.updated}>Updated {duration(now - oldest)} ago</p>
			)}
			<Button
				disabled={refreshing}
				onClick={async () => {
					setRefreshing(true);
					try {
						await refresh();
					} finally {
						setRefreshing(false);
					}
				}}
			>
				Refresh
			</Button>
		</div>
	);
}

function staleLine(project: Freshness, now: number): string {
	if (project.last_success_at === null)
		return `${fullName(project)} has not been read yet`;
	const since = now - Date.parse(project.last_success_at);
	return `${fullName(project)} has not been updated for ${duration(since)}`;
}

const MINUTE = 60_000;
const HOUR = 60 * MINUTE;
const DAY = 24 * HOUR;

/** A length of time in words, to the largest whole unit: "less than a
 * minute", minutes below an hour, hours below two days, then days. */
export function duration(ms: number): string {
	const count = (n: number, unit: string) =>
		`${n} ${unit}${n === 1 ? "" : "s"}`;
	if (ms < MINUTE) return "less than a minute";
	if (ms < HOUR) return count(Math.floor(ms / MINUTE), "minute");
	if (ms < 2 * DAY) return count(Math.floor(ms / HOUR), "hour");
	return count(Math.floor(ms / DAY), "day");
}

/** The inbox: the list of every item that needs the owner, and the chosen one
 * in full beside it. The address names the chosen item, `?item=<key>`:
 * choosing one pushes its address, and Back and Forward bring the one before
 * back. An address that names no item shows the first. The detail is keyed by
 * the item, so what was typed in one is not carried to the next. */
function Inbox({ entries, act }: { entries: Entry[]; act: Act }) {
	const asked = new URLSearchParams(useSearch()).get("item");
	const chosen = entries.find((entry) => entry.key === asked) ?? entries[0];
	if (chosen === undefined) return null;
	return (
		// On a phone the inbox is two screens: the queue, and the item the
		// address names on a screen of its own.
		<div
			className={styles.inbox}
			data-open={chosen.key === asked ? "" : undefined}
		>
			<Queue
				entries={entries}
				chosen={chosen.key}
				choose={(key) => navigate(itemPath(key))}
			/>
			<div className={styles.detail}>
				<Back position={entries.indexOf(chosen) + 1} of={entries.length} />
				<Fragment key={chosen.key}>{chosen.detail(act)}</Fragment>
			</div>
		</div>
	);
}

/** The way back to the queue from an item's screen, and where the item is
 * in it; shown on a phone only. */
function Back({ position, of }: { position: number; of: number }) {
	return (
		<p className={styles.back}>
			<a
				className={styles.backLink}
				href={TAB}
				onClick={(event) => {
					if (plainClick(event)) {
						event.preventDefault();
						navigate(TAB);
					}
				}}
			>
				<svg
					aria-hidden="true"
					viewBox="0 0 24 24"
					width="20"
					height="20"
					fill="none"
					stroke="currentColor"
					strokeWidth="2"
					strokeLinecap="round"
					strokeLinejoin="round"
				>
					<path d="m15 18-6-6 6-6" />
				</svg>
				Needs you
			</a>{" "}
			<span className={styles.position}>
				{position} of {of}
			</span>
		</p>
	);
}

const TAB = "/devflow";

/** The address of an item: the tab's own, with the item's key, its slashes
 * kept so it reads as the pattern is written. */
export const itemPath = (key: string) =>
	`${TAB}?item=${encodeURIComponent(key).replaceAll("%2F", "/")}`;

/** The list: one row for every item, the title over what it is and where,
 * and its word on the right, Stopped in the danger colours and every other in
 * the needs you colours. No button: the view's one primary is in the
 * detail. */
function Queue({
	entries,
	chosen,
	choose,
}: {
	entries: Entry[];
	chosen: string;
	choose: (key: string) => void;
}) {
	return (
		<nav aria-label="The queue" className={styles.queue}>
			<ul className={styles.rows}>
				{entries.map((entry) => (
					<li key={entry.key}>
						<a
							className={styles.row}
							href={itemPath(entry.key)}
							aria-current={entry.key === chosen ? "true" : undefined}
							onClick={(event) => {
								if (plainClick(event)) {
									event.preventDefault();
									choose(entry.key);
								}
							}}
						>
							<span className={styles.what}>
								<span className={styles.title}>{entry.title}</span>{" "}
								<span className={styles.meta}>{entry.what}</span>
							</span>{" "}
							<Status
								className={styles.word}
								tone={entry.word === "Stopped" ? "failed" : "needs-you"}
							>
								{entry.word}
							</Status>
						</a>
					</li>
				))}
			</ul>
		</nav>
	);
}

/** What comes later: the owner's steps that cannot be done yet, each with
 * what it waits for, apart from the list and in no count. */
function Later({ later }: { later: LaterItem[] }) {
	const id = useId();
	if (later.length === 0) return null;
	return (
		<section aria-labelledby={id} className={styles.later}>
			<h2 id={id} className={styles.laterHeading}>
				Coming up for you
			</h2>
			<ul className={styles.rows}>
				{later.map((step) => (
					<li
						key={`${step.project_id}/${step.number}`}
						className={styles.laterRow}
					>
						<span className={styles.what}>
							<span className={styles.title}>{step.title}</span>{" "}
							<span className={styles.meta}>
								Your step · {step.project_name} · {step.waits}
							</span>
						</span>
					</li>
				))}
			</ul>
		</section>
	);
}

/** Whether the code host's address for an item may be a link: https only,
 * since the address is data, and a link to any other scheme could run
 * script in the page or open something that is not the code host. */
export function linkable(address: string): boolean {
	try {
		return new URL(address).protocol === "https:";
	} catch {
		return false;
	}
}

/** The decisions the agent marked for the owner, each headed by its question,
 * or by what was chosen without one, then what was chosen, what else was
 * possible and why, and a count of the others, which are on the
 * code host. */
export function Decisions({
	decisions,
	others,
}: {
	decisions: Decision[];
	others: number;
}) {
	const id = useId();
	return (
		<div className={styles.block}>
			<h3 id={id} className={styles.label}>
				The agent decided
			</h3>
			<ul aria-labelledby={id} className={styles.decisions}>
				{decisions.map((decision, index) => (
					// A decision has no id of its own, and the list is
					// replaced whole when it is read again.
					// biome-ignore lint/suspicious/noArrayIndexKey: see above
					<li key={index} className={styles.decision}>
						<p className={styles.chosen}>
							<Inline text={headingOf(decision)} />
						</p>
						{asked(decision) ? (
							<p className={styles.text}>
								<span className={styles.prefix}>Chosen</span>{" "}
								<Inline text={decision.chosen} />
							</p>
						) : null}
						{decision.alternative === null ? null : (
							<p className={styles.text}>
								<span className={styles.prefix}>Instead of</span>{" "}
								<Inline text={decision.alternative} />
							</p>
						)}
						{decision.why === null ? null : (
							<p className={styles.text}>
								<span className={styles.prefix}>Because</span>{" "}
								<Inline text={decision.why} />
							</p>
						)}
					</li>
				))}
			</ul>
			{others > 0 ? (
				<p className={styles.more}>and {others} more it did not need you for</p>
			) : null}
		</div>
	);
}
